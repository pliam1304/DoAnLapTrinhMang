using Nega.Common.Protocol;

namespace Nega.Server.TcpServer;

public enum RetryReservationOutcome
{
    Reserved,
    CoalescedPending,
    CachedFinal,
    MissingDescriptor,
    DeniedKind,
    DeniedHorizon,
    DeniedAttempts,
    CapacityFull,
    SessionUnavailable,
    ReservationLost
}

/// <summary>
/// Atomic pre-send retry primitive for T5 callers. It reserves one ledger registration and advances the
/// descriptor generation without touching a socket. The coordinator lock serializes retry requests; ledger
/// then descriptor locks keep the same order as the normal send lifecycle. Socket I/O must happen after the
/// method returns, and no rollback is promised once a caller starts writing the reserved frame.
/// </summary>
public sealed class RetryReservationCoordinator
{
    private readonly object _gate = new();
    private readonly PendingCommandLedger _ledger;
    private readonly RetryDescriptorRegistry _descriptors;
    private readonly TimeSpan _horizon;

    public RetryReservationCoordinator(
        PendingCommandLedger ledger,
        RetryDescriptorRegistry descriptors,
        TimeSpan? horizon = null)
    {
        _ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
        _descriptors = descriptors ?? throw new ArgumentNullException(nameof(descriptors));
        _horizon = horizon ?? RetryDescriptorRegistry.DefaultRetention;
        if (_horizon <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(horizon));
    }

    /// <summary>Test seam: runs after the final closed check and immediately before ledger insertion.</summary>
    internal Action<ClientSession>? BeforeRegisterOverride { get; set; }

    public RetryReservationOutcome TryReserve(
        ClientSession session,
        PacketEnvelope packet,
        PendingCommandSpec spec,
        RetryDescriptorSeed seed,
        out RetryDescriptor? descriptor,
        out PendingCommandRegistration? registration,
        out IReadOnlyList<PendingCommandResult> finalized)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(packet);
        ArgumentNullException.ThrowIfNull(spec);
        descriptor = null;
        registration = null;
        finalized = Array.Empty<PendingCommandResult>();

        if (session.ClientId is not { Length: > 0 } clientId)
        {
            return RetryReservationOutcome.SessionUnavailable;
        }

        using IDisposable? lifecycle = session.TryEnterRetryReservation();
        if (lifecycle is null)
        {
            return RetryReservationOutcome.SessionUnavailable;
        }

        lock (_gate)
        {
            // Keep the normal send order: ledger lock before descriptor lock.
            PendingRegistrationAvailability availability =
                _ledger.ClassifyRegistration(session, spec);
            if (availability == PendingRegistrationAvailability.PendingExists)
            {
                return RetryReservationOutcome.CoalescedPending;
            }

            if (availability == PendingRegistrationAvailability.CapacityFull)
            {
                return RetryReservationOutcome.CapacityFull;
            }

            descriptor = _descriptors.TryGet(clientId, spec.CommandId);
            if (descriptor is null)
            {
                return RetryReservationOutcome.MissingDescriptor;
            }

            RetryDecision decision = RetryDecisionPolicy.Decide(
                descriptor,
                pending: false,
                pendingCapacityFull: false,
                requestedFamily: seed.Family,
                requestedFingerprint: seed.Fingerprint,
                age: _descriptors.GetAge(descriptor),
                horizon: _horizon);
            if (decision.Outcome != RetryDecisionOutcome.Allowed)
            {
                return decision.Outcome switch
                {
                    RetryDecisionOutcome.CachedFinal => RetryReservationOutcome.CachedFinal,
                    RetryDecisionOutcome.DeniedKind => RetryReservationOutcome.DeniedKind,
                    RetryDecisionOutcome.DeniedHorizon => RetryReservationOutcome.DeniedHorizon,
                    RetryDecisionOutcome.DeniedAttempts => RetryReservationOutcome.DeniedAttempts,
                    _ => RetryReservationOutcome.ReservationLost
                };
            }

            if (spec.Attempt != descriptor.Attempt + 1)
            {
                return RetryReservationOutcome.DeniedAttempts;
            }

            // This is the reservation linearization check. Close flips the session lifecycle bit
            // without waiting, so a close observed here cannot leave a ledger entry behind.
            if (session.IsClosedForRetry)
            {
                return RetryReservationOutcome.SessionUnavailable;
            }

            BeforeRegisterOverride?.Invoke(session);

            // The seam represents the real close/cleanup schedule after the first check. Recheck at the
            // actual insert boundary so cleanup cannot be followed by a new orphan registration.
            if (session.IsClosedForRetry)
            {
                return RetryReservationOutcome.SessionUnavailable;
            }

            if (!_ledger.TryRegister(session, spec, out registration, out finalized))
            {
                return _ledger.ClassifyRegistration(session, spec) switch
                {
                    PendingRegistrationAvailability.PendingExists => RetryReservationOutcome.CoalescedPending,
                    PendingRegistrationAvailability.CapacityFull => RetryReservationOutcome.CapacityFull,
                    _ => RetryReservationOutcome.ReservationLost
                };
            }

            // A close/expiry may finalize the new registration between the ledger call and this replacement.
            if (!_descriptors.TryAdvance(descriptor, session, packet, spec, registration!))
            {
                _ledger.Remove(session, spec.CommandId);
                registration = null;
                return RetryReservationOutcome.ReservationLost;
            }

            descriptor = _descriptors.TryGet(clientId, spec.CommandId);
            return RetryReservationOutcome.Reserved;
        }
    }
}

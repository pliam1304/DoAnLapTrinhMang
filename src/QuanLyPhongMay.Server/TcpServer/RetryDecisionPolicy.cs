namespace QuanLyPhongMay.Server.TcpServer;

/// <summary>Outcomes of the explicit retry decision. This policy never writes a socket or consumes an attempt.</summary>
public enum RetryDecisionOutcome
{
    Allowed,
    CoalescedPending,
    CachedFinal,
    DeniedKind,
    DeniedHorizon,
    DeniedAttempts,
    MissingDescriptor
}

/// <summary>Capacity observation kept separate from the decision outcome.</summary>
public enum RetryCapacityState
{
    Available,
    PendingExists,
    Full
}

public readonly record struct RetryDecision(
    RetryDecisionOutcome Outcome,
    RetryCapacityState Capacity,
    int Attempt,
    PendingCommandResult? CachedResult = null);

/// <summary>
/// Pure P2d2/T4 policy. Reservation/advance is deliberately absent: a future caller must perform it
/// atomically with ledger registration, then create a new descriptor generation.
/// </summary>
public static class RetryDecisionPolicy
{
    public const int MaxAttempts = 3;

    public static RetryDecision Decide(
        RetryDescriptor? descriptor,
        bool pending,
        bool pendingCapacityFull,
        string requestedFamily,
        string? requestedFingerprint,
        TimeSpan age,
        TimeSpan horizon,
        int maxAttempts = MaxAttempts)
    {
        ArgumentNullException.ThrowIfNull(requestedFamily);
        if (horizon <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(horizon));
        if (maxAttempts < 1) throw new ArgumentOutOfRangeException(nameof(maxAttempts));

        RetryCapacityState capacity = pending
            ? RetryCapacityState.PendingExists
            : pendingCapacityFull ? RetryCapacityState.Full : RetryCapacityState.Available;

        if (descriptor is null)
            return new(RetryDecisionOutcome.MissingDescriptor, capacity, -1);

        if (!IsRetryableFamily(descriptor.Family) ||
            !string.Equals(descriptor.Family, requestedFamily, StringComparison.Ordinal) ||
            (requestedFingerprint is not null &&
             !string.Equals(descriptor.Fingerprint, requestedFingerprint, StringComparison.Ordinal)))
            return new(RetryDecisionOutcome.DeniedKind, capacity, descriptor.Attempt);

        if (pending)
            return new(RetryDecisionOutcome.CoalescedPending, capacity, descriptor.Attempt);

        if (descriptor.Terminal is { Kind: PendingCommandResultKind.Acknowledged or PendingCommandResultKind.AckFailed } final)
            return new(RetryDecisionOutcome.CachedFinal, capacity, descriptor.Attempt, final);

        if (age >= horizon)
            return new(RetryDecisionOutcome.DeniedHorizon, capacity, descriptor.Attempt);

        if (descriptor.Attempt >= maxAttempts - 1)
            return new(RetryDecisionOutcome.DeniedAttempts, capacity, descriptor.Attempt);

        return new(RetryDecisionOutcome.Allowed, capacity, descriptor.Attempt);
    }

    private static bool IsRetryableFamily(string family) =>
        family is "LOCK" or "UNLOCK" or "ALERT";
}

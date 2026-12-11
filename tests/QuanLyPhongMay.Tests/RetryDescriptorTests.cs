using System.Text;
using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Server.State;
using QuanLyPhongMay.Server.TcpServer;
using static QuanLyPhongMay.Tests.TcpTestHarness;

namespace QuanLyPhongMay.Tests;

/// <summary>
/// P2d2/T3: sổ descriptor retry. Mọi test đi qua **đường phát lệnh thật** (Server + Peer trên loopback)
/// để chứng minh descriptor được tạo đúng chỗ, đúng payload và đúng danh tính — không dựng descriptor tay
/// rồi kiểm lại chính nó. Chỉ phần "kết quả cũ sau evict/reinsert" mới gọi thẳng API registry vì production
/// hiện không tạo được hai lần đăng ký cùng (ClientId, CommandId) — chưa có endpoint retry (T5).
/// </summary>
public sealed class RetryDescriptorTests
{
    [Fact]
    public async Task RetryReservation_AdvancesGenerationAndCoalescesConcurrentRequest()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
        var (server, port) = await StartServerAsync(
            registry, telemetry,
            pendingTtl: TimeSpan.FromSeconds(30),
            ledgerClock: () => clock.UtcNow,
            expiryPollInterval: TimeSpan.FromHours(1));
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("reserve-01");
            await WaitUntilAsync(() => registry.GetById("reserve-01")?.IsTcpConnected == true, "handshake");

            ClientSession session = server.SessionForTest("reserve-01")!;
            Assert.Equal(1, await server.SendLockInputCommandAsync("reserve-01", true));
            LockInputPayload sent = (await peer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!
                .DeserializeJson<LockInputPayload>()!;
            string commandId = sent.CommandId;
            clock.Advance(TimeSpan.FromSeconds(31));
            PendingCommandResult expired = Assert.Single(server.LedgerForTest.ExpireDue());
            Assert.True(server.RetryDescriptorsForTest.TryAttachResult(expired));
            RetryDescriptor original = server.RetryDescriptorsForTest.TryGet("reserve-01", commandId!)!;
            Assert.Equal(PendingCommandResultKind.Expired, original.TerminalKind);

            var payload = new LockInputPayload { CommandId = commandId!, Attempt = 1, Locked = true };
            PacketEnvelope packet = PacketEnvelope.FromJson(PacketType.CmdLockInput, payload);
            Assert.Equal(1, packet.DeserializeJson<LockInputPayload>()!.Attempt);
            var spec = new PendingCommandSpec(commandId!, new[] { "LOCK" }, TimeSpan.FromSeconds(5), "LOCK", 1);
            var seed = new RetryDescriptorSeed(original.Family, original.Fingerprint, original.Actor);

            Task<(RetryReservationOutcome Outcome, RetryDescriptor? Descriptor, PendingCommandRegistration? Registration)>[] attempts =
                Enumerable.Range(0, 2)
                    .Select(_ => Task.Run(() =>
                    {
                        RetryReservationOutcome outcome = server.RetryReservationsForTest.TryReserve(
                            session, packet, spec, seed, out RetryDescriptor? descriptor,
                            out PendingCommandRegistration? registration,
                            out IReadOnlyList<PendingCommandResult> _finalized);
                        return (outcome, descriptor, registration);
                    }))
                    .ToArray();
            (RetryReservationOutcome Outcome, RetryDescriptor? Descriptor, PendingCommandRegistration? Registration)[] results =
                await Task.WhenAll(attempts);

            Assert.Contains(results, result => result.Outcome == RetryReservationOutcome.Reserved);
            Assert.Contains(results, result => result.Outcome == RetryReservationOutcome.CoalescedPending);
            (RetryReservationOutcome _, RetryDescriptor? advanced, PendingCommandRegistration? registration) =
                Assert.Single(results.Where(result => result.Outcome == RetryReservationOutcome.Reserved));
            Assert.NotNull(registration);
            Assert.NotNull(advanced);
            Assert.Equal(1, advanced!.Attempt);
            Assert.Null(advanced.Terminal);
            Assert.NotSame(original, advanced);
            Assert.Equal(original.FirstSentAtUtc, advanced.FirstSentAtUtc);
            Assert.Equal(packet.Payload, advanced.PayloadSnapshot);
            Assert.Equal(payload.Attempt,
                new PacketEnvelope(PacketType.CmdLockInput, advanced.PayloadSnapshot)
                    .DeserializeJson<LockInputPayload>()!.Attempt);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task RetryReservation_CloseDuringPolicyRecheck_DoesNotReserveClosedSession()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
        using var ageEntered = new ManualResetEventSlim();
        using var releaseAge = new ManualResetEventSlim();
        int blockPolicyAge = 0;
        var (server, port) = await StartServerAsync(
            registry,
            telemetry,
            pendingTtl: TimeSpan.FromSeconds(30),
            ledgerClock: () => clock.UtcNow,
            retryElapsed: () =>
            {
                if (Interlocked.Exchange(ref blockPolicyAge, 0) == 1)
                {
                    ageEntered.Set();
                    releaseAge.Wait();
                }

                return clock.Elapsed;
            },
            retryUtcNow: () => clock.UtcNow);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("reserve-close");
            await WaitUntilAsync(() => registry.GetById("reserve-close")?.IsTcpConnected == true, "handshake");

            ClientSession session = server.SessionForTest("reserve-close")!;
            Assert.Equal(1, await server.SendLockInputCommandAsync("reserve-close", true));
            LockInputPayload sent = (await peer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!
                .DeserializeJson<LockInputPayload>()!;
            clock.Advance(TimeSpan.FromSeconds(31));
            PendingCommandResult expired = Assert.Single(server.LedgerForTest.ExpireDue());
            Assert.True(server.RetryDescriptorsForTest.TryAttachResult(expired));
            RetryDescriptor original = server.RetryDescriptorsForTest.TryGet("reserve-close", sent.CommandId)!;

            var payload = new LockInputPayload { CommandId = sent.CommandId, Attempt = 1, Locked = true };
            PacketEnvelope packet = PacketEnvelope.FromJson(PacketType.CmdLockInput, payload);
            var spec = new PendingCommandSpec(sent.CommandId, new[] { "LOCK" }, TimeSpan.FromSeconds(5), "LOCK", 1);
            var seed = new RetryDescriptorSeed(original.Family, original.Fingerprint, original.Actor);
            Volatile.Write(ref blockPolicyAge, 1);
            Task<RetryReservationOutcome> reserve = Task.Run(() =>
            {
                RetryReservationOutcome outcome = server.RetryReservationsForTest.TryReserve(
                    session, packet, spec, seed, out _, out _, out _);
                return outcome;
            });

            Assert.True(ageEntered.Wait(TimeSpan.FromSeconds(5)), "reservation không tới policy age barrier");
            session.Close();
            releaseAge.Set();

            RetryReservationOutcome outcome = await reserve.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.NotEqual(RetryReservationOutcome.Reserved, outcome);
        }
        finally
        {
            releaseAge.Set();
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task RetryReservation_CloseDuringLedgerInsert_CleanupLeavesNoPendingOrphan()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
        var (server, port) = await StartServerAsync(
            registry,
            telemetry,
            pendingTtl: TimeSpan.FromSeconds(30),
            ledgerClock: () => clock.UtcNow,
            retryElapsed: () => clock.Elapsed,
            retryUtcNow: () => clock.UtcNow);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("reserve-insert");
            await WaitUntilAsync(() => registry.GetById("reserve-insert")?.IsTcpConnected == true, "handshake");

            ClientSession session = server.SessionForTest("reserve-insert")!;
            Assert.Equal(1, await server.SendLockInputCommandAsync("reserve-insert", true));
            LockInputPayload sent = (await peer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!
                .DeserializeJson<LockInputPayload>()!;
            clock.Advance(TimeSpan.FromSeconds(31));
            PendingCommandResult expired = Assert.Single(server.LedgerForTest.ExpireDue());
            Assert.True(server.RetryDescriptorsForTest.TryAttachResult(expired));
            RetryDescriptor original = server.RetryDescriptorsForTest.TryGet("reserve-insert", sent.CommandId)!;

            var packet = PacketEnvelope.FromJson(
                PacketType.CmdLockInput,
                new LockInputPayload { CommandId = sent.CommandId, Attempt = 1, Locked = true });
            var spec = new PendingCommandSpec(sent.CommandId, new[] { "LOCK" }, TimeSpan.FromSeconds(5), "LOCK", 1);
            var seed = new RetryDescriptorSeed(original.Family, original.Fingerprint, original.Actor);
            using var cleanupComplete = new ManualResetEventSlim();
            server.RetryReservationsForTest.BeforeRegisterOverride = closingSession =>
            {
                closingSession.Close();
                Assert.True(
                    SpinWait.SpinUntil(() => server.LedgerForTest.Count == 0, TimeSpan.FromSeconds(5)),
                    "Close cleanup chưa RemoveForSession xong");
                cleanupComplete.Set();
            };
            Task<RetryReservationOutcome> reserve = Task.Run(() =>
            {
                RetryReservationOutcome outcome = server.RetryReservationsForTest.TryReserve(
                    session, packet, spec, seed, out _, out _, out _);
                return outcome;
            });

            RetryReservationOutcome outcome = await reserve.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(cleanupComplete.IsSet, "Close cleanup barrier không chạy xong trước TryRegister");
            Assert.NotEqual(RetryReservationOutcome.Reserved, outcome);
            Assert.Equal(0, server.LedgerForTest.Count);
        }
        finally
        {
            server.RetryReservationsForTest.BeforeRegisterOverride = null;
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task RetryReservation_CloseAfterLedgerCheck_CleanupWaitsAndRemovesInsert()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
        var (server, port) = await StartServerAsync(
            registry, telemetry, pendingTtl: TimeSpan.FromSeconds(30),
            ledgerClock: () => clock.UtcNow, expiryPollInterval: TimeSpan.FromHours(1));
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("reserve-after-check");
            await WaitUntilAsync(() => registry.GetById("reserve-after-check")?.IsTcpConnected == true, "handshake");
            ClientSession session = server.SessionForTest("reserve-after-check")!;
            Assert.Equal(1, await server.SendLockInputCommandAsync("reserve-after-check", true));
            LockInputPayload sent = (await peer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!.DeserializeJson<LockInputPayload>()!;
            clock.Advance(TimeSpan.FromSeconds(31));
            PendingCommandResult expired = Assert.Single(server.LedgerForTest.ExpireDue());
            Assert.True(server.RetryDescriptorsForTest.TryAttachResult(expired));
            RetryDescriptor original = server.RetryDescriptorsForTest.TryGet(session.ClientId!, sent.CommandId)!;
            var packet = PacketEnvelope.FromJson(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = sent.CommandId, Attempt = 1, Locked = true });
            var spec = new PendingCommandSpec(sent.CommandId, new[] { "LOCK" }, TimeSpan.FromSeconds(5), "LOCK", 1);
            var seed = new RetryDescriptorSeed(original.Family, original.Fingerprint, original.Actor);
            server.LedgerForTest.BeforeInsertOverride = sessionToClose => sessionToClose.Close();

            RetryReservationOutcome outcome = server.RetryReservationsForTest.TryReserve(
                session, packet, spec, seed, out _, out _, out _);

            Assert.Contains(outcome, new[]
            {
                RetryReservationOutcome.Reserved,
                RetryReservationOutcome.ReservationLost
            });
            Assert.True(SpinWait.SpinUntil(() => server.LedgerForTest.Count == 0, TimeSpan.FromSeconds(5)));
        }
        finally
        {
            server.LedgerForTest.BeforeInsertOverride = null;
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task RetryReservation_CapacityFullDoesNotConsumeAttempt_WhilePendingStillCoalesces()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
        var (server, port) = await StartServerAsync(
            registry,
            telemetry,
            pendingCapacity: 1,
            pendingTtl: TimeSpan.FromSeconds(30),
            ledgerClock: () => clock.UtcNow,
            expiryPollInterval: TimeSpan.FromHours(1));
        try
        {
            await using Peer targetPeer = await Peer.ConnectAsync(port);
            await targetPeer.SendHandshakeAsync("reserve-cap-target");
            await WaitUntilAsync(() => registry.GetById("reserve-cap-target")?.IsTcpConnected == true, "target handshake");
            await using Peer fullPeer = await Peer.ConnectAsync(port);
            await fullPeer.SendHandshakeAsync("reserve-cap-full");
            await WaitUntilAsync(() => registry.GetById("reserve-cap-full")?.IsTcpConnected == true, "full handshake");

            ClientSession targetSession = server.SessionForTest("reserve-cap-target")!;
            Assert.Equal(1, await server.SendLockInputCommandAsync("reserve-cap-target", true));
            LockInputPayload first = (await targetPeer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!
                .DeserializeJson<LockInputPayload>()!;
            clock.Advance(TimeSpan.FromSeconds(31));
            PendingCommandResult expired = Assert.Single(server.LedgerForTest.ExpireDue());
            Assert.True(server.RetryDescriptorsForTest.TryAttachResult(expired));
            RetryDescriptor descriptor = server.RetryDescriptorsForTest.TryGet("reserve-cap-target", first.CommandId)!;

            Assert.Equal(1, await server.SendLockInputCommandAsync("reserve-cap-full", true));
            await fullPeer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout);
            Assert.Equal(1, server.LedgerForTest.Count);

            var packet = PacketEnvelope.FromJson(
                PacketType.CmdLockInput,
                new LockInputPayload { CommandId = first.CommandId, Attempt = 1, Locked = true });
            var spec = new PendingCommandSpec(first.CommandId, new[] { "LOCK" }, TimeSpan.FromSeconds(5), "LOCK", 1);
            var seed = new RetryDescriptorSeed(descriptor.Family, descriptor.Fingerprint, descriptor.Actor);
            RetryReservationOutcome outcome = server.RetryReservationsForTest.TryReserve(
                targetSession, packet, spec, seed, out RetryDescriptor? advanced, out _, out _);

            Assert.Equal(RetryReservationOutcome.CapacityFull, outcome);
            Assert.Null(advanced);
            Assert.Equal(0, descriptor.Attempt);
            Assert.Equal(1, server.LedgerForTest.Count);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public void RetryPolicy_DecidesMissingKindAndCapacityWithoutMutation()
    {
        RetryDecision missing = RetryDecisionPolicy.Decide(
            null, false, false, "LOCK", null, TimeSpan.Zero, TimeSpan.FromMinutes(10));

        Assert.Equal(RetryDecisionOutcome.MissingDescriptor, missing.Outcome);
        Assert.Equal(RetryCapacityState.Available, missing.Capacity);
    }

    [Fact]
    public async Task RetryPolicy_AllowedCoalescedAndHorizonUseOriginalAttempt()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("t4-policy");
            await WaitUntilAsync(() => registry.GetById("t4-policy")?.IsTcpConnected == true, "handshake");
            Assert.Equal(1, await server.SendLockInputCommandAsync("t4-policy", true, "t4"));
            LockInputPayload sent = (await peer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!
                .DeserializeJson<LockInputPayload>()!;
            RetryDescriptor descriptor = server.RetryDescriptorsForTest.TryGet("t4-policy", sent.CommandId)!;
            Assert.Equal(
                PendingRegistrationAvailability.PendingExists,
                server.LedgerForTest.ClassifyRegistration(
                    descriptor.Session,
                    new PendingCommandSpec(sent.CommandId, new[] { "LOCK" }, TimeSpan.FromSeconds(1), "LOCK")));

            RetryDecision allowed = RetryDecisionPolicy.Decide(
                descriptor, false, false, "LOCK", descriptor.Fingerprint,
                TimeSpan.FromMinutes(9), TimeSpan.FromMinutes(10));
            RetryDecision coalesced = RetryDecisionPolicy.Decide(
                descriptor, true, false, "LOCK", descriptor.Fingerprint,
                TimeSpan.Zero, TimeSpan.FromMinutes(10));
            RetryDecision horizon = RetryDecisionPolicy.Decide(
                descriptor, false, false, "LOCK", descriptor.Fingerprint,
                TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(10));
            RetryDecision deniedAttempts = RetryDecisionPolicy.Decide(
                descriptor, false, true, "LOCK", descriptor.Fingerprint,
                TimeSpan.Zero, TimeSpan.FromMinutes(10), maxAttempts: 1);

            Assert.Equal(RetryDecisionOutcome.Allowed, allowed.Outcome);
            Assert.Equal(RetryDecisionOutcome.CoalescedPending, coalesced.Outcome);
            Assert.Equal(RetryCapacityState.PendingExists, coalesced.Capacity);
            Assert.Equal(RetryDecisionOutcome.DeniedHorizon, horizon.Outcome);
            Assert.Equal(RetryDecisionOutcome.DeniedAttempts, deniedAttempts.Outcome);
            Assert.Equal(RetryCapacityState.Full, deniedAttempts.Capacity);
            Assert.Equal(0, descriptor.Attempt);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task RetryPolicy_CachesFinalAndDeniesKindAndAttempts()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("t4-final");
            await WaitUntilAsync(() => registry.GetById("t4-final")?.IsTcpConnected == true, "handshake");
            Assert.Equal(1, await server.SendLockInputCommandAsync("t4-final", true, "t4"));
            LockInputPayload sent = (await peer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!
                .DeserializeJson<LockInputPayload>()!;
            RetryDescriptor descriptor = server.RetryDescriptorsForTest.TryGet("t4-final", sent.CommandId)!;
            var final = new PendingCommandResult(
                sent.CommandId, descriptor.ClientId, PendingCommandResultKind.Acknowledged,
                "LOCK", "ok", Array.Empty<string>(), DateTimeOffset.UtcNow)
            { Registration = descriptor.Registration };
            Assert.True(server.RetryDescriptorsForTest.TryAttachResult(final));

            RetryDecision cached = RetryDecisionPolicy.Decide(
                descriptor, false, false, "LOCK", descriptor.Fingerprint,
                TimeSpan.Zero, TimeSpan.FromMinutes(10));
            RetryDecision deniedKind = RetryDecisionPolicy.Decide(
                descriptor, false, false, "SHUTDOWN", descriptor.Fingerprint,
                TimeSpan.Zero, TimeSpan.FromMinutes(10));
            RetryDecision deniedPayload = RetryDecisionPolicy.Decide(
                descriptor, false, false, "LOCK", "different-fingerprint",
                TimeSpan.Zero, TimeSpan.FromMinutes(10));

            Assert.Equal(RetryDecisionOutcome.CachedFinal, cached.Outcome);
            Assert.Same(final, cached.CachedResult);
            Assert.Equal(RetryDecisionOutcome.DeniedKind, deniedKind.Outcome);
            Assert.Equal(RetryDecisionOutcome.DeniedKind, deniedPayload.Outcome);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task LockSend_StoresDescriptorWithWirePayloadTargetAndActor()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("desc-01");
            await WaitUntilAsync(() => registry.GetById("desc-01")?.IsTcpConnected == true, "handshake");

            Assert.Equal(1, await server.SendLockInputCommandAsync("desc-01", true, "khoa-hoc", "gv-a"));
            PacketEnvelope packet = (await peer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!;
            LockInputPayload sent = packet.DeserializeJson<LockInputPayload>()!;

            RetryDescriptor descriptor = server.RetryDescriptorsForTest.TryGet("desc-01", sent.CommandId)!;
            Assert.NotNull(descriptor);
            Assert.Equal("desc-01", descriptor.ClientId);
            Assert.Equal(sent.CommandId, descriptor.CommandId);
            Assert.Equal(PacketType.CmdLockInput, descriptor.PacketType);
            Assert.Equal("LOCK", descriptor.Family);
            Assert.Equal("gv-a", descriptor.Actor);
            Assert.Equal(0, descriptor.Attempt);
            Assert.Null(descriptor.Terminal);
            Assert.False(string.IsNullOrEmpty(descriptor.Fingerprint));

            // Snapshot phải là đúng byte đã ghi lên wire, không phải payload dựng lại.
            Assert.Equal(packet.Payload, descriptor.PayloadSnapshot);
            Assert.Contains("khoa-hoc", Encoding.UTF8.GetString(descriptor.PayloadSnapshot));

            // Descriptor trỏ đúng phiên đã nhận lệnh (T4 cần biết retry đi tới đâu).
            Assert.Same(server.SessionForTest("desc-01"), descriptor.Session);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task AlertBroadcast_StoresOneDescriptorPerClientWithSameCommandId()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer first = await Peer.ConnectAsync(port);
            await using Peer second = await Peer.ConnectAsync(port);
            await first.SendHandshakeAsync("bc-01");
            await second.SendHandshakeAsync("bc-02");
            await WaitUntilAsync(
                () => registry.GetById("bc-01")?.IsTcpConnected == true &&
                      registry.GetById("bc-02")?.IsTcpConnected == true,
                "handshake hai máy");

            (string alertId, int sent) = await server.SendEmergencyAlertCommandAsync("ALL", "T", "M", "urgent", "gv-b");
            Assert.Equal(2, sent);

            RetryDescriptor one = server.RetryDescriptorsForTest.TryGet("bc-01", alertId)!;
            RetryDescriptor two = server.RetryDescriptorsForTest.TryGet("bc-02", alertId)!;
            Assert.NotNull(one);
            Assert.NotNull(two);

            // Broadcast không được trộn hai máy vào một descriptor.
            Assert.Equal(alertId, one.CommandId);
            Assert.Equal(alertId, two.CommandId);
            Assert.Equal("bc-01", one.ClientId);
            Assert.Equal("bc-02", two.ClientId);
            Assert.Equal("ALERT", one.Family);
            Assert.Equal("ALERT", two.Family);
            Assert.Equal(2, server.RetryDescriptorsForTest.Count);
            Assert.NotSame(one.Session, two.Session);

            // Mỗi descriptor giữ bản sao payload riêng: không chia sẻ buffer với envelope hay với máy khác.
            Assert.NotSame(one.Payload, two.Payload);
            Assert.Equal(one.PayloadSnapshot, two.PayloadSnapshot);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task WriteFailure_KeepsDescriptorWithWriteFailedTerminal()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("wf-desc");
            await WaitUntilAsync(() => registry.GetById("wf-desc")?.IsTcpConnected == true, "handshake");

            string? commandId = null;
            server.SessionForTest("wf-desc")!.WriteOverride = (envelope, _) =>
            {
                commandId = envelope.DeserializeJson<LockInputPayload>()?.CommandId;
                throw new IOException("ghi lỗi");
            };

            Assert.Equal(
                0,
                await WithTimeoutAsync(
                    server.SendLockInputCommandAsync("wf-desc", true),
                    "đợt gửi không kết thúc sau lỗi ghi"));
            Assert.False(string.IsNullOrEmpty(commandId));

            // Lệnh đã đăng ký pending rồi mới ghi hỏng: descriptor phải tồn tại (WriteFailed được phép retry)
            // và mang đúng kết quả cuối của attempt đó.
            RetryDescriptor descriptor = server.RetryDescriptorsForTest.TryGet("wf-desc", commandId!)!;
            Assert.NotNull(descriptor);
            Assert.Equal(PendingCommandResultKind.WriteFailed, descriptor.TerminalKind);
            Assert.Equal(0, descriptor.Terminal!.Attempt);
            Assert.Equal(0, server.LedgerForTest.Count);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task ExpiredWriteFailure_DoesNotFinalizeNewRetryAttempt()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
        var writeEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? commandId = null;
        var (server, port) = await StartServerAsync(
            registry,
            telemetry,
            pendingTtl: TimeSpan.FromSeconds(30),
            ledgerClock: () => clock.UtcNow,
            expiryPollInterval: TimeSpan.FromHours(1));
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("wf-generation");
            await WaitUntilAsync(() => registry.GetById("wf-generation")?.IsTcpConnected == true, "handshake");

            ClientSession session = server.SessionForTest("wf-generation")!;
            session.WriteOverride = async (envelope, _) =>
            {
                LockInputPayload? payload = envelope.DeserializeJson<LockInputPayload>();
                if (payload?.Attempt == 0)
                {
                    commandId = payload.CommandId;
                    writeEntered.TrySetResult();
                    await releaseWrite.Task;
                    throw new IOException("ghi lỗi attempt cũ");
                }
            };

            Task<int> initialSend = server.SendLockInputCommandAsync("wf-generation", true);
            await writeEntered.Task.WaitAsync(WaitTimeout);
            Assert.NotNull(commandId);

            clock.Advance(TimeSpan.FromSeconds(31));
            PendingCommandResult expired = Assert.Single(server.LedgerForTest.ExpireDue());
            Assert.True(server.RetryDescriptorsForTest.TryAttachResult(expired));

            Task<TcpControlServer.RetrySendResult> retrySend = server.RetryCommandAsync(
                "wf-generation", commandId!, "host");
            await WaitUntilAsync(() => server.LedgerForTest.Count == 1, "retry registration");
            releaseWrite.TrySetResult();

            await initialSend.WaitAsync(WaitTimeout);
            TcpControlServer.RetrySendResult retry = await retrySend.WaitAsync(WaitTimeout);
            Assert.True(retry.Sent);
            Assert.Equal(1, retry.Attempt);
            await WaitUntilAsync(
                () => server.RetryDescriptorsForTest.TryGet("wf-generation", commandId!)?.Terminal is not null,
                "retry generation terminal");

            // The old write can close the session, but its callback/finally must not consume attempt 1.
            RetryDescriptor descriptor = server.RetryDescriptorsForTest.TryGet("wf-generation", commandId!)!;
            Assert.Equal(PendingCommandResultKind.SessionLost, descriptor.TerminalKind);
        }
        finally
        {
            releaseWrite.TrySetResult();
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Capacity_EvictsOldestDescriptorWithoutTouchingPendingLedger()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
        var (server, port) = await StartServerAsync(
            registry, telemetry,
            retryCapacity: 2,
            retryElapsed: () => clock.Elapsed,
            retryUtcNow: () => clock.UtcNow);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("cap-01");
            await WaitUntilAsync(() => registry.GetById("cap-01")?.IsTcpConnected == true, "handshake");

            string first = await SendLockAndReadIdAsync(server, peer, "cap-01");
            clock.Advance(TimeSpan.FromSeconds(1));
            string second = await SendLockAndReadIdAsync(server, peer, "cap-01");
            clock.Advance(TimeSpan.FromSeconds(1));
            string third = await SendLockAndReadIdAsync(server, peer, "cap-01");

            Assert.Equal(2, server.RetryDescriptorsForTest.Count);
            Assert.Null(server.RetryDescriptorsForTest.TryGet("cap-01", first));
            Assert.NotNull(server.RetryDescriptorsForTest.TryGet("cap-01", second));
            Assert.NotNull(server.RetryDescriptorsForTest.TryGet("cap-01", third));

            // Đẩy descriptor không được đụng sổ pending: ba lệnh vẫn đang chờ ACK như cũ.
            Assert.Equal(3, server.LedgerForTest.Count);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task Retention_ExpiresExactlyAtBoundaryFromFirstSend()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
        var (server, port) = await StartServerAsync(
            registry, telemetry,
            retryElapsed: () => clock.Elapsed,
            retryUtcNow: () => clock.UtcNow);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("age-01");
            await WaitUntilAsync(() => registry.GetById("age-01")?.IsTcpConnected == true, "handshake");
            string id = await SendLockAndReadIdAsync(server, peer, "age-01");

            clock.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
            Assert.Equal(1, server.RetryDescriptorsForTest.Count);
            Assert.NotNull(server.RetryDescriptorsForTest.TryGet("age-01", id));

            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(0, server.RetryDescriptorsForTest.Count);
            Assert.Null(server.RetryDescriptorsForTest.TryGet("age-01", id));
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task Reading_DoesNotExtendDescriptorAge()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
        var (server, port) = await StartServerAsync(
            registry, telemetry,
            retryElapsed: () => clock.Elapsed,
            retryUtcNow: () => clock.UtcNow);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("read-01");
            await WaitUntilAsync(() => registry.GetById("read-01")?.IsTcpConnected == true, "handshake");
            string id = await SendLockAndReadIdAsync(server, peer, "read-01");

            clock.Advance(TimeSpan.FromMinutes(5));
            Assert.NotNull(server.RetryDescriptorsForTest.TryGet("read-01", id));

            // Đọc ở giữa cửa sổ không được gia hạn: mốc vẫn tính từ lần phát đầu.
            clock.Advance(TimeSpan.FromMinutes(5));
            Assert.Null(server.RetryDescriptorsForTest.TryGet("read-01", id));
        }
        finally { await StopServerAsync(server); }
    }

    /// <summary>
    /// R1 (WB-10R): TTL chỉ theo đồng hồ đơn điệu. UTC nhảy lùi/tiến — NTP chỉnh giờ — không được làm
    /// descriptor sống lâu hơn hay chết sớm; mốc UTC chỉ là audit.
    /// </summary>
    [Fact]
    public async Task UtcJump_DoesNotChangeRetention()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
        var (server, port) = await StartServerAsync(
            registry, telemetry,
            retryElapsed: () => clock.Elapsed,
            retryUtcNow: () => clock.UtcNow);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("utc-01");
            await WaitUntilAsync(() => registry.GetById("utc-01")?.IsTcpConnected == true, "handshake");
            string id = await SendLockAndReadIdAsync(server, peer, "utc-01");

            RetryDescriptor descriptor = server.RetryDescriptorsForTest.TryGet("utc-01", id)!;
            Assert.Equal(clock.UtcNow, descriptor.FirstSentAtUtc);

            clock.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));

            // UTC lùi 1 giờ: nếu TTL tính bằng UTC thì descriptor sẽ sống quá 10 phút.
            clock.JumpUtc(TimeSpan.FromHours(-1));
            Assert.Equal(1, server.RetryDescriptorsForTest.Count);
            Assert.NotNull(server.RetryDescriptorsForTest.TryGet("utc-01", id));

            // UTC tiến 2 ngày: nếu TTL tính bằng UTC thì descriptor chết ngay.
            clock.JumpUtc(TimeSpan.FromDays(2));
            Assert.Equal(1, server.RetryDescriptorsForTest.Count);
            Assert.NotNull(server.RetryDescriptorsForTest.TryGet("utc-01", id));

            // Đúng 10:00 theo đồng hồ đơn điệu mới hết hạn.
            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(0, server.RetryDescriptorsForTest.Count);
            Assert.Null(server.RetryDescriptorsForTest.TryGet("utc-01", id));
        }
        finally { await StopServerAsync(server); }
    }

    /// <summary>
    /// R1 (WB-10R): "cũ nhất" phải theo thứ tự đơn điệu, không theo UTC. Ở đây UTC bị đảo thứ tự so với
    /// thứ tự phát thật, nên eviction theo UTC sẽ đẩy nhầm máy gửi sau.
    /// </summary>
    [Fact]
    public async Task Eviction_OrdersByMonotonicElapsedNotUtc()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
        var (server, port) = await StartServerAsync(
            registry, telemetry,
            retryCapacity: 2,
            retryElapsed: () => clock.Elapsed,
            retryUtcNow: () => clock.UtcNow);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("mono-01");
            await WaitUntilAsync(() => registry.GetById("mono-01")?.IsTcpConnected == true, "handshake");

            string first = await SendLockAndReadIdAsync(server, peer, "mono-01");
            RetryDescriptor firstDescriptor = server.RetryDescriptorsForTest.TryGet("mono-01", first)!;

            // UTC lùi 1 giờ trước lần phát thứ hai: mốc audit của lần sau nhỏ hơn lần trước.
            clock.JumpUtc(TimeSpan.FromHours(-1));
            clock.Advance(TimeSpan.FromSeconds(1));
            string second = await SendLockAndReadIdAsync(server, peer, "mono-01");
            RetryDescriptor secondDescriptor = server.RetryDescriptorsForTest.TryGet("mono-01", second)!;

            clock.Advance(TimeSpan.FromSeconds(1));
            string third = await SendLockAndReadIdAsync(server, peer, "mono-01");

            Assert.True(
                firstDescriptor.FirstSentAtUtc > secondDescriptor.FirstSentAtUtc,
                "fixture phải đảo thứ tự UTC để phân biệt với thứ tự đơn điệu");

            Assert.Null(server.RetryDescriptorsForTest.TryGet("mono-01", first));
            Assert.NotNull(server.RetryDescriptorsForTest.TryGet("mono-01", second));
            Assert.NotNull(server.RetryDescriptorsForTest.TryGet("mono-01", third));
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task PayloadSnapshot_ReturnsIndependentCopy()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("copy-01");
            await WaitUntilAsync(() => registry.GetById("copy-01")?.IsTcpConnected == true, "handshake");
            string id = await SendLockAndReadIdAsync(server, peer, "copy-01");

            RetryDescriptor descriptor = server.RetryDescriptorsForTest.TryGet("copy-01", id)!;
            byte[] firstRead = descriptor.PayloadSnapshot;
            byte[] secondRead = descriptor.PayloadSnapshot;
            Assert.NotSame(firstRead, secondRead);

            byte original = secondRead[0];
            firstRead[0] ^= 0xFF;
            Assert.Equal(original, descriptor.PayloadSnapshot[0]);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task ShutdownCommands_DoNotCreateDescriptors()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("sd-01");
            await WaitUntilAsync(() => registry.GetById("sd-01")?.IsTcpConnected == true, "handshake");

            Assert.Equal(1, await server.SendShutdownCommandAsync("sd-01", "shutdown", 5, true, "het ca", "gv-c"));
            Assert.Equal(0, server.RetryDescriptorsForTest.Count);

            Assert.Equal(1, await server.SendShutdownCommandAsync("sd-01", "cancel", 0, true, "huy", "gv-c"));
            Assert.Equal(0, server.RetryDescriptorsForTest.Count);

            // Đối chứng: lệnh được phép retry thì vẫn tạo descriptor trên cùng server.
            await SendLockAndReadIdAsync(server, peer, "sd-01");
            Assert.Equal(1, server.RetryDescriptorsForTest.Count);
        }
        finally { await StopServerAsync(server); }
    }

    /// <summary>
    /// Kết quả chỉ ghép theo <see cref="PendingCommandRegistration"/> của entry nguồn: kết quả dựng tay
    /// không có registration thì không ghép, và terminal chỉ ghi một lần.
    /// </summary>
    [Fact]
    public async Task Result_AttachesOnceByRegistrationOnly()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("link-01");
            await WaitUntilAsync(() => registry.GetById("link-01")?.IsTcpConnected == true, "handshake");

            string id = await SendLockAndReadIdAsync(server, peer, "link-01");
            await peer.SendAckAsync(id, "LOCK", "link-01", detail: "da khoa");
            await WaitUntilAsync(
                () => server.RetryDescriptorsForTest.TryGet("link-01", id)?.TerminalKind is not null,
                "kết quả ACK chưa được ghép vào descriptor");

            RetryDescriptor descriptor = server.RetryDescriptorsForTest.TryGet("link-01", id)!;
            Assert.Equal(PendingCommandResultKind.Acknowledged, descriptor.TerminalKind);
            Assert.Equal(0, descriptor.Terminal!.Attempt);
            Assert.Equal("da khoa", descriptor.Terminal.Detail);

            // Kết quả thứ hai cho cùng registration bị từ chối: terminal ghi một lần.
            var second = new PendingCommandResult(
                id, "link-01", PendingCommandResultKind.AckFailed, "LOCK", "khac",
                Array.Empty<string>(), DateTimeOffset.UtcNow)
            {
                Registration = descriptor.Registration
            };
            Assert.False(server.RetryDescriptorsForTest.TryAttachResult(second));
            Assert.Equal("da khoa", descriptor.Terminal!.Detail);

            // Kết quả không do sổ sinh ra (không có registration) không được ghép — không suy danh tính
            // từ caller đang log.
            var orphan = new PendingCommandResult(
                id, "link-01", PendingCommandResultKind.Expired, null, null,
                Array.Empty<string>(), DateTimeOffset.UtcNow);
            Assert.False(server.RetryDescriptorsForTest.TryAttachResult(orphan));
            Assert.Equal(PendingCommandResultKind.Acknowledged, descriptor.TerminalKind);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task Expiry_AttachesExpiredResultByRegistration()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry, pendingTtl: TimeSpan.FromMilliseconds(150));
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("exp-01");
            await WaitUntilAsync(() => registry.GetById("exp-01")?.IsTcpConnected == true, "handshake");
            string id = await SendLockAndReadIdAsync(server, peer, "exp-01");

            // Vòng hết hạn chạy theo đồng hồ, không còn giữ phiên: vẫn phải ghép đúng theo registration.
            await WaitUntilAsync(
                () => server.RetryDescriptorsForTest.TryGet("exp-01", id)?.TerminalKind == PendingCommandResultKind.Expired,
                "kết quả Expired chưa được ghép vào descriptor");
        }
        finally { await StopServerAsync(server); }
    }

    /// <summary>
    /// R2 (WB-10R): `TryAccept` dọn entry hết hạn **toàn cục**, nên danh sách `finalized` mà phiên A ghi
    /// log có thể chứa kết quả của máy B. Kết quả phải mang danh tính từ entry nguồn — nếu suy từ phiên
    /// đang log (A) thì descriptor của B mất `Expired` vĩnh viễn vì ledger đã gỡ entry.
    /// </summary>
    [Fact]
    public async Task AckAtOtherClient_ExpiresPendingDescriptorOfOtherClient()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
        var (server, port) = await StartServerAsync(
            registry, telemetry,
            pendingTtl: TimeSpan.FromSeconds(30),
            ledgerClock: () => clock.UtcNow,
            expiryPollInterval: TimeSpan.FromHours(1));
        try
        {
            await using Peer peerB = await Peer.ConnectAsync(port);
            await using Peer peerA = await Peer.ConnectAsync(port);
            await peerB.SendHandshakeAsync("r2-b");
            await peerA.SendHandshakeAsync("r2-a");
            await WaitUntilAsync(
                () => registry.GetById("r2-b")?.IsTcpConnected == true &&
                      registry.GetById("r2-a")?.IsTcpConnected == true,
                "handshake hai máy");

            // B phát trước; A phát sau 20 s nên chỉ B quá hạn khi ACK của A tới.
            string idB = await SendLockAndReadIdAsync(server, peerB, "r2-b");
            clock.Advance(TimeSpan.FromSeconds(20));
            string idA = await SendLockAndReadIdAsync(server, peerA, "r2-a");
            clock.Advance(TimeSpan.FromSeconds(11));

            await peerA.SendAckAsync(idA, "LOCK", "r2-a", detail: "a xong");

            await WaitUntilAsync(
                () => server.RetryDescriptorsForTest.TryGet("r2-a", idA)?.TerminalKind is not null,
                "ACK của A chưa được ghép vào descriptor của A");

            RetryDescriptor descriptorB = server.RetryDescriptorsForTest.TryGet("r2-b", idB)!;
            Assert.Equal(PendingCommandResultKind.Expired, descriptorB.TerminalKind);
            Assert.Equal("r2-b", descriptorB.Terminal!.ClientId);
            Assert.Equal(PendingCommandResultKind.Acknowledged,
                server.RetryDescriptorsForTest.TryGet("r2-a", idA)!.TerminalKind);
        }
        finally { await StopServerAsync(server); }
    }

    /// <summary>
    /// R2 (WB-10R): kết quả cũ của generation trước không được ghép vào descriptor mới dù cùng
    /// (ClientId, CommandId, attempt). Production chưa tạo được hai lần đăng ký cùng ID (chưa có retry),
    /// nên trạng thái này dựng qua API registry với registration thật từ ledger.
    /// </summary>
    [Fact]
    public async Task StaleResult_AfterEvictAndReinsert_DoesNotAttach()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry, retryCapacity: 1);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("stale-01");
            await WaitUntilAsync(() => registry.GetById("stale-01")?.IsTcpConnected == true, "handshake");

            string id = await SendLockAndReadIdAsync(server, peer, "stale-01");
            Assert.NotNull(server.RetryDescriptorsForTest.TryGet("stale-01", id));

            // Trần 1: lệnh khác đẩy descriptor của ID này ra khỏi sổ.
            await SendLockAndReadIdAsync(server, peer, "stale-01");
            Assert.Null(server.RetryDescriptorsForTest.TryGet("stale-01", id));

            // Kết thúc entry cũ (WriteFailed) để có thể đăng ký lại đúng ID; kết quả là của generation 1.
            ClientSession session = server.SessionForTest("stale-01")!;
            PendingCommandResult stale = server.LedgerForTest.Remove(session, id)!;
            Assert.Equal(PendingCommandResultKind.WriteFailed, stale.Kind);
            Assert.Equal(0, stale.Attempt);

            // Generation 2: cùng ClientId/CommandId/attempt nhưng registration khác.
            var payload = new LockInputPayload
            {
                CommandId = id,
                Locked = true,
                Message = "lan hai",
                FailSafeUnlockSeconds = ProtocolConstants.FailSafeAutoUnlockSeconds
            };
            var spec = new PendingCommandSpec(id, new[] { "LOCK" }, TimeSpan.FromSeconds(30));
            var packet = PacketEnvelope.FromJson(PacketType.CmdLockInput, payload);
            Assert.True(server.LedgerForTest.TryRegister(
                session, spec, out PendingCommandRegistration? registration, out _));
            RetryDescriptor current = server.RetryDescriptorsForTest.TryAdd(
                session, packet, spec, new RetryDescriptorSeed("LOCK", "fp", "gv"), registration!)!;
            Assert.NotNull(current);
            Assert.Null(current.Terminal);

            // Kết quả của generation 1 không được ghép vào descriptor của generation 2.
            Assert.False(server.RetryDescriptorsForTest.TryAttachResult(stale));
            Assert.Null(current.Terminal);
        }
        finally { await StopServerAsync(server); }
    }

    /// <summary>
    /// R3 (WB-10R): entry có thể kết thúc **giữa** `TryRegister` và `TryAdd` (close/expiry/write-fail của
    /// luồng khác). Descriptor tạo sau phải đọc được terminal từ registration thay vì treo "đang chờ" mãi.
    /// Seam chạy đúng cửa sổ đó — không dùng sleep để chờ race.
    /// </summary>
    [Fact]
    public async Task FinalizeBetweenRegisterAndDescriptor_DoesNotLoseTerminal()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("r3-01");
            await WaitUntilAsync(() => registry.GetById("r3-01")?.IsTcpConnected == true, "handshake");

            string? finalizedId = null;
            server.AfterRegisterOverride = (session, spec) =>
            {
                // Đúng việc close/write-fail làm với entry: gỡ entry và ghi kết quả cuối.
                PendingCommandResult? result = server.LedgerForTest.Remove(session, spec.CommandId);
                Assert.NotNull(result);
                Assert.Equal(PendingCommandResultKind.WriteFailed, result!.Kind);
                finalizedId = result.CommandId;
            };

            Assert.Equal(1, await server.SendLockInputCommandAsync("r3-01", true));
            Assert.NotNull(finalizedId);

            RetryDescriptor descriptor = server.RetryDescriptorsForTest.TryGet("r3-01", finalizedId!)!;
            Assert.NotNull(descriptor);
            Assert.Equal(PendingCommandResultKind.WriteFailed, descriptor.TerminalKind);
            Assert.Equal(0, server.LedgerForTest.Count);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task Stop_ClearsDescriptors_AndNewInstanceDoesNotInherit()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        TcpControlServer? second = null;
        bool stopped = false;
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("stop-01");
            await WaitUntilAsync(() => registry.GetById("stop-01")?.IsTcpConnected == true, "handshake");
            string id = await SendLockAndReadIdAsync(server, peer, "stop-01");
            ClientSession session = server.SessionForTest("stop-01")!;
            PendingCommandRegistration registration =
                server.RetryDescriptorsForTest.TryGet("stop-01", id)!.Registration;
            Assert.Equal(1, server.RetryDescriptorsForTest.Count);

            await StopServerAsync(server);
            stopped = true;

            Assert.Equal(0, server.RetryDescriptorsForTest.Count);
            Assert.Null(server.RetryDescriptorsForTest.TryGet("stop-01", id));

            // Sổ đã đóng một chiều: callback/lần phát còn chạy không tạo lại descriptor.
            var packet = PacketEnvelope.FromJson(PacketType.CmdLockInput, new LockInputPayload { CommandId = id });
            var spec = new PendingCommandSpec(id, new[] { "LOCK" }, TimeSpan.FromMinutes(1));
            Assert.Null(server.RetryDescriptorsForTest.TryAdd(
                session, packet, spec, new RetryDescriptorSeed("LOCK", "fp", "gv"), registration));
            Assert.Equal(0, server.RetryDescriptorsForTest.Count);

            // Instance mới không thừa hưởng descriptor của instance trước.
            (second, _) = await StartServerAsync(new WorkstationRegistry(), new TelemetryService());
            Assert.Equal(0, second.RetryDescriptorsForTest.Count);
            Assert.Null(second.RetryDescriptorsForTest.TryGet("stop-01", id));
        }
        finally
        {
            if (!stopped)
            {
                await StopServerAsync(server);
            }

            if (second is not null)
            {
                await StopServerAsync(second);
            }
        }
    }

    private static async Task<string> SendLockAndReadIdAsync(TcpControlServer server, Peer peer, string clientId)
    {
        Assert.Equal(1, await server.SendLockInputCommandAsync(clientId, true));
        return await peer.ReadCommandIdAsync(PacketType.CmdLockInput, WaitTimeout);
    }

    /// <summary>
    /// Hai đồng hồ tách rời: <see cref="Elapsed"/> là đồng hồ đơn điệu cho TTL/eviction,
    /// <see cref="UtcNow"/> chỉ là mốc audit và có thể nhảy riêng để chứng minh TTL không phụ thuộc UTC.
    /// </summary>
    private sealed class ManualClock
    {
        private long _elapsedTicks;
        private long _utcTicks;

        public ManualClock(DateTimeOffset start) => _utcTicks = start.UtcTicks;

        public TimeSpan Elapsed => TimeSpan.FromTicks(Interlocked.Read(ref _elapsedTicks));

        public DateTimeOffset UtcNow => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

        public void Advance(TimeSpan delta)
        {
            Interlocked.Add(ref _elapsedTicks, delta.Ticks);
            Interlocked.Add(ref _utcTicks, delta.Ticks);
        }

        /// <summary>Chỉnh riêng UTC như NTP — không đụng đồng hồ đơn điệu.</summary>
        public void JumpUtc(TimeSpan delta) => Interlocked.Add(ref _utcTicks, delta.Ticks);
    }
}

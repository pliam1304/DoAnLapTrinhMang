using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Server.State;
using QuanLyPhongMay.Server.TcpServer;
using static QuanLyPhongMay.Tests.TcpTestHarness;

namespace QuanLyPhongMay.Tests;

/// <summary>Independent SUB-05R review: descriptor Stop/Clear ordering and rollback cleanup.</summary>
public sealed class RetryReservationSub05RReviewTests
{
    [Fact]
    public async Task ClearBeforeAdvance_ReturnsReservationLostAndRemovesPending()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ReviewClock(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
        var (server, port) = await StartServerAsync(
            registry,
            telemetry,
            pendingTtl: TimeSpan.FromSeconds(30),
            ledgerClock: () => clock.UtcNow,
            expiryPollInterval: TimeSpan.FromHours(1));
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("stop-before-advance");
            await WaitUntilAsync(
                () => registry.GetById("stop-before-advance")?.IsTcpConnected == true,
                "handshake");

            ClientSession session = server.SessionForTest("stop-before-advance")!;
            Assert.Equal(1, await server.SendLockInputCommandAsync("stop-before-advance", true));
            LockInputPayload sent = (await peer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!
                .DeserializeJson<LockInputPayload>()!;
            clock.Advance(TimeSpan.FromSeconds(31));
            PendingCommandResult expired = Assert.Single(server.LedgerForTest.ExpireDue());
            Assert.True(server.RetryDescriptorsForTest.TryAttachResult(expired));
            RetryDescriptor original = server.RetryDescriptorsForTest.TryGet(session.ClientId!, sent.CommandId)!;

            PacketEnvelope packet = PacketEnvelope.FromJson(
                PacketType.CmdLockInput,
                new LockInputPayload { CommandId = sent.CommandId, Attempt = 1, Locked = true });
            var spec = new PendingCommandSpec(sent.CommandId, new[] { "LOCK" }, TimeSpan.FromSeconds(5), "LOCK", 1);
            var seed = new RetryDescriptorSeed(original.Family, original.Fingerprint, original.Actor);
            server.LedgerForTest.BeforeInsertOverride = _ => server.RetryDescriptorsForTest.Clear();

            RetryReservationOutcome outcome = server.RetryReservationsForTest.TryReserve(
                session, packet, spec, seed, out RetryDescriptor? advanced,
                out PendingCommandRegistration? registration, out _);

            Assert.Equal(RetryReservationOutcome.ReservationLost, outcome);
            Assert.Null(registration);
            Assert.Equal(0, server.LedgerForTest.Count);
            Assert.Equal(0, server.RetryDescriptorsForTest.Count);
            Assert.NotNull(advanced); // out parameter retains the expected descriptor on failed advance.
        }
        finally
        {
            server.LedgerForTest.BeforeInsertOverride = null;
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task ClearAfterAdvanceThenCloseLeavesNoDescriptorOrPending()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ReviewClock(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
        var (server, port) = await StartServerAsync(
            registry,
            telemetry,
            pendingTtl: TimeSpan.FromSeconds(30),
            ledgerClock: () => clock.UtcNow,
            expiryPollInterval: TimeSpan.FromHours(1));
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("stop-after-advance");
            await WaitUntilAsync(
                () => registry.GetById("stop-after-advance")?.IsTcpConnected == true,
                "handshake");

            ClientSession session = server.SessionForTest("stop-after-advance")!;
            Assert.Equal(1, await server.SendLockInputCommandAsync("stop-after-advance", true));
            LockInputPayload sent = (await peer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!
                .DeserializeJson<LockInputPayload>()!;
            clock.Advance(TimeSpan.FromSeconds(31));
            PendingCommandResult expired = Assert.Single(server.LedgerForTest.ExpireDue());
            Assert.True(server.RetryDescriptorsForTest.TryAttachResult(expired));
            RetryDescriptor original = server.RetryDescriptorsForTest.TryGet(session.ClientId!, sent.CommandId)!;

            PacketEnvelope packet = PacketEnvelope.FromJson(
                PacketType.CmdLockInput,
                new LockInputPayload { CommandId = sent.CommandId, Attempt = 1, Locked = true });
            var spec = new PendingCommandSpec(sent.CommandId, new[] { "LOCK" }, TimeSpan.FromSeconds(5), "LOCK", 1);
            var seed = new RetryDescriptorSeed(original.Family, original.Fingerprint, original.Actor);
            RetryReservationOutcome outcome = server.RetryReservationsForTest.TryReserve(
                session, packet, spec, seed, out RetryDescriptor? advanced, out _, out _);

            Assert.Equal(RetryReservationOutcome.Reserved, outcome);
            Assert.NotNull(advanced);
            Assert.Equal(1, server.LedgerForTest.Count);
            Assert.Equal(1, server.RetryDescriptorsForTest.Count);

            server.RetryDescriptorsForTest.Clear();
            session.Close();
            Assert.True(SpinWait.SpinUntil(() => server.LedgerForTest.Count == 0, WaitTimeout));
            Assert.Equal(0, server.RetryDescriptorsForTest.Count);
        }
        finally { await StopServerAsync(server); }
    }

    private sealed class ReviewClock
    {
        private long _elapsedTicks;
        private long _utcTicks;

        public ReviewClock(DateTimeOffset start) => _utcTicks = start.UtcTicks;

        public TimeSpan Elapsed => TimeSpan.FromTicks(Interlocked.Read(ref _elapsedTicks));
        public DateTimeOffset UtcNow => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

        public void Advance(TimeSpan delta)
        {
            Interlocked.Add(ref _elapsedTicks, delta.Ticks);
            Interlocked.Add(ref _utcTicks, delta.Ticks);
        }
    }
}

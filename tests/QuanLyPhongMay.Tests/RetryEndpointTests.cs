using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Server.State;
using QuanLyPhongMay.Server.TcpServer;
using static QuanLyPhongMay.Tests.TcpTestHarness;

namespace QuanLyPhongMay.Tests;

public sealed class RetryEndpointTests
{
    [Fact]
    public async Task RetryCommand_ReconstructsPayloadWithNextAttemptAndWritesOnce()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        DateTimeOffset clock = new(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);
        var (server, port) = await StartServerAsync(
            registry, telemetry, pendingTtl: TimeSpan.FromSeconds(30),
            ledgerClock: () => clock, expiryPollInterval: TimeSpan.FromHours(1));
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("retry-endpoint");
            await WaitUntilAsync(() => registry.GetById("retry-endpoint")?.IsTcpConnected == true, "handshake");

            Assert.Equal(1, await server.SendLockInputCommandAsync("retry-endpoint", true, actorUsername: "host"));
            LockInputPayload first = (await peer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!
                .DeserializeJson<LockInputPayload>()!;
            clock = clock.AddSeconds(31);
            PendingCommandResult expired = Assert.Single(server.LedgerForTest.ExpireDue());
            Assert.True(server.RetryDescriptorsForTest.TryAttachResult(expired));

            TcpControlServer.RetrySendResult result = await server.RetryCommandAsync(
                "retry-endpoint", first.CommandId, "host");
            Assert.True(result.Sent);
            Assert.Equal(RetryReservationOutcome.Reserved, result.Outcome);
            Assert.Equal(1, result.Attempt);

            LockInputPayload retry = (await peer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!
                .DeserializeJson<LockInputPayload>()!;
            Assert.Equal(first.CommandId, retry.CommandId);
            Assert.Equal(1, retry.Attempt);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task RetryCommand_DoesNotCreateDescriptorForShutdownOrAcceptPayload()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            TcpControlServer.RetrySendResult result = await server.RetryCommandAsync(
                "missing-client", "caller-supplied", "host");
            Assert.Equal(RetryReservationOutcome.SessionUnavailable, result.Outcome);
        }
        finally { await StopServerAsync(server); }
    }

    [Fact]
    public async Task RetryCommand_CachedFinalReportsCurrentAttemptWithoutCreatingAnother()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("retry-cached");
            await WaitUntilAsync(() => registry.GetById("retry-cached")?.IsTcpConnected == true, "handshake");

            Assert.Equal(1, await server.SendLockInputCommandAsync("retry-cached", true, actorUsername: "host"));
            LockInputPayload first = (await peer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!
                .DeserializeJson<LockInputPayload>()!;
            await peer.SendAckAsync(first.CommandId, "LOCK", "retry-cached", attempt: first.Attempt);
            await WaitUntilAsync(
                () => server.RetryDescriptorsForTest.TryGet("retry-cached", first.CommandId)?.Terminal is not null,
                "cached ACK");

            TcpControlServer.RetrySendResult result = await server.RetryCommandAsync(
                "retry-cached", first.CommandId, "host");

            Assert.Equal(RetryReservationOutcome.CachedFinal, result.Outcome);
            Assert.False(result.Sent);
            Assert.Equal(first.Attempt, result.Attempt);
            Assert.NotNull(result.CachedResult);
            Assert.Equal(0, server.LedgerForTest.Count);
        }
        finally { await StopServerAsync(server); }
    }
}

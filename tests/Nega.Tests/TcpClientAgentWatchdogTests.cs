using Nega.Agent.TcpClient;
using Nega.Common.Models;
using Nega.Common.Protocol;
using static Nega.Tests.TcpTestHarness;

namespace Nega.Tests;

/// <summary>
/// OC-05 / P2c3: watchdog liveness Agent + fail-safe unlock độc lập reconnect.
/// Agent thật + fake framed server loopback + simulated capture/effects.
/// </summary>
public sealed class TcpClientAgentWatchdogTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(6);

    [Fact]
    public async Task ServerAcceptsFramesButSilentInbound_AbortSessionAndFailSafeUnlocks()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 300, failSafeUnlockSeconds: 1);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer first = await server.AcceptAsync(Wait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-watchdog");
            await first.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-silent", Locked = true, FailSafeUnlockSeconds = 1 }, Wait);
            await ReadUntilAsync(first, p => IsAck(p, "lock-silent", "LOCK"), "ACK LOCK", Wait);
            Assert.True(agent.ControlExecutor.IsLocked);

            // Server tiếp tục đọc frame (TCP healthy) nhưng không gửi inbound hợp lệ nào.
            // Không assert frame ở đây để tránh race với watchdog abort.

            // Watchdog phải abort session im (để reconnect) và fail-safe phải mở khóa dù reconnect diễn ra.
            ServerPeer second = await server.AcceptAsync(TimeSpan.FromSeconds(3), "reconnect sau silent inbound");
            await ReadHandshakeAndInitialFrameAsync(second, "agent-watchdog");

            await WaitUntilAsync(() => !agent.ControlExecutor.IsLocked, "fail-safe unlock sau silent inbound", TimeSpan.FromSeconds(3));
            Assert.True(agent.ConnectionAttemptsForTest >= 2);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task HealthyPingTraffic_KeepsSessionAliveAndDoesNotUnlock()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 400, failSafeUnlockSeconds: 2);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-healthy", Locked = true, FailSafeUnlockSeconds = 2 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "lock-healthy", "LOCK"), "ACK LOCK", Wait);

            // Gửi PING hợp lệ định kỳ: phải gia hạn liveness, không abort session, không unlock.
            for (int i = 0; i < 6; i++)
            {
                await peer.SendJsonAsync(PacketType.PingPong, new PingPongPayload { IsPong = false, SentAtUnixMs = 100 + i }, Wait);
                await ReadUntilAsync(peer, p => p.Type == PacketType.PingPong && p.DeserializeJson<PingPongPayload>()?.IsPong == true,
                    "PONG", Wait);
                await Task.Delay(200);
            }

            Assert.True(agent.ControlExecutor.IsLocked);
            Assert.Equal(1, agent.ConnectionAttemptsForTest);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task MalformedOrIncompleteInbound_DoesNotExtendLiveness()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 300, failSafeUnlockSeconds: 1);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer first = await server.AcceptAsync(Wait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-watchdog");
            await first.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-bad", Locked = true, FailSafeUnlockSeconds = 1 }, Wait);
            await ReadUntilAsync(first, p => IsAck(p, "lock-bad", "LOCK"), "ACK LOCK", Wait);

            // Payload JSON sai cho command hợp lệ type: không được gia hạn liveness.
            await PacketFramer.WriteFrameAsync(first.Stream, PacketType.CmdStreamConfig, new byte[] { 0xFF, 0x00, 0x01 }, CancellationToken.None);
            // Frame header hợp lệ nhưng payload chưa gửi đủ (incomplete) - không gia hạn.
            byte[] partial = new byte[] { ProtocolConstants.MagicHigh, ProtocolConstants.MagicLow, (byte)PacketType.PingPong, 0, 0, 0, 20, 1, 2, 3 };
            await first.Stream.WriteAsync(partial, CancellationToken.None);
            await first.Stream.FlushAsync(CancellationToken.None);

            await WaitUntilAsync(() => !agent.ControlExecutor.IsLocked, "fail-safe unlock dù có inbound lỗi/dở", TimeSpan.FromSeconds(3));
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task DisconnectThenReconnectWithoutValidInbound_StillFailSafeUnlocks()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 5000, failSafeUnlockSeconds: 1);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer first = await server.AcceptAsync(Wait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-watchdog");
            await first.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-reconn", Locked = true, FailSafeUnlockSeconds = 1 }, Wait);
            await ReadUntilAsync(first, p => IsAck(p, "lock-reconn", "LOCK"), "ACK LOCK", Wait);

            // Ngắt kết nối: reconnect sẽ xảy ra nhưng server mới không gửi inbound hợp lệ.
            first.Close();
            ServerPeer second = await server.AcceptAsync(Wait, "reconnect");
            await ReadHandshakeAndInitialFrameAsync(second, "agent-watchdog");
            // Không gửi PING/command nào trên phiên mới.

            await WaitUntilAsync(() => !agent.ControlExecutor.IsLocked, "fail-safe không bị reset bởi reconnect/connect", TimeSpan.FromSeconds(3));
            Assert.True(agent.ConnectionAttemptsForTest >= 2);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task RepeatedSilentReconnects_DoNotDelayFailSafeUnlock()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        // fail-safe 4s, liveness 800ms: watchdog sẽ abort các phiên im, reconnect xảy ra (delay 1.5s),
        // nhưng fail-safe phải bắn theo mốc inbound cuối cùng (LOCK), không bị reset bởi connect.
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 800, failSafeUnlockSeconds: 4);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer first = await server.AcceptAsync(Wait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-watchdog");
            await first.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-repeat", Locked = true, FailSafeUnlockSeconds = 4 }, Wait);
            await ReadUntilAsync(first, p => IsAck(p, "lock-repeat", "LOCK"), "ACK LOCK", Wait);

            // Chấp nhận các reconnect do watchdog abort (server im). Không gửi inbound hợp lệ.
            ServerPeer second = await server.AcceptAsync(TimeSpan.FromSeconds(4), "reconnect 2");
            await ReadHandshakeAndInitialFrameAsync(second, "agent-watchdog");
            ServerPeer third = await server.AcceptAsync(TimeSpan.FromSeconds(4), "reconnect 3");
            await ReadHandshakeAndInitialFrameAsync(third, "agent-watchdog");

            await WaitUntilAsync(() => !agent.ControlExecutor.IsLocked, "fail-safe không bị reconnect rỗng trì hoãn", TimeSpan.FromSeconds(5));
            // Nếu reset-on-connect xảy ra, deadline bị đẩy mỗi lần connect (~2.3s/lần) và sẽ vượt 5s.
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task RecoveryBeforeFailSafeDeadline_KeepsLock()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 5000, failSafeUnlockSeconds: 2);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-recover", Locked = true, FailSafeUnlockSeconds = 2 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "lock-recover", "LOCK"), "ACK LOCK", Wait);

            await Task.Delay(800); // im lặng một lúc nhưng chưa quá 2s
            await peer.SendJsonAsync(PacketType.PingPong, new PingPongPayload { IsPong = false, SentAtUnixMs = 999 }, Wait);
            await ReadUntilAsync(peer, p => p.Type == PacketType.PingPong && p.DeserializeJson<PingPongPayload>()?.IsPong == true, "PONG", Wait);

            await Task.Delay(500);
            Assert.True(agent.ControlExecutor.IsLocked);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task Stop_WhileLocked_UnlocksAndCleansTasks()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 5000, failSafeUnlockSeconds: 30);

        Task run = agent.RunAsync(stop.Token);
        ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
        await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");
        await peer.SendJsonAsync(PacketType.CmdLockInput,
            new LockInputPayload { CommandId = "lock-stop", Locked = true, FailSafeUnlockSeconds = 30 }, Wait);
        await ReadUntilAsync(peer, p => IsAck(p, "lock-stop", "LOCK"), "ACK LOCK", Wait);
        Assert.True(agent.ControlExecutor.IsLocked);

        stop.Cancel();
        await run.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.False(agent.ControlExecutor.IsLocked);
        Assert.False(agent.CaptureLoopRunningForTest);
        Assert.False(agent.WatchdogLoopRunningForTest);
        Assert.False(agent.HasActiveConnectionForTest);
        Assert.Equal(0, agent.LiveSessionTaskCountForTest);
    }

    [Fact]
    public async Task OldSessionPingAfterReconnect_DoesNotExtendNewSessionLiveness()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 300, failSafeUnlockSeconds: 5);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer first = await server.AcceptAsync(Wait, "kết nối đầu");
            await ReadHandshakeAndInitialFrameAsync(first, "agent-watchdog");
            await first.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-old", Locked = true, FailSafeUnlockSeconds = 5 }, Wait);
            await ReadUntilAsync(first, p => IsAck(p, "lock-old", "LOCK"), "ACK LOCK", Wait);

            // Buộc reconnect bằng cách đóng server side.
            first.Close();
            ServerPeer second = await server.AcceptAsync(Wait, "reconnect");
            await ReadHandshakeAndInitialFrameAsync(second, "agent-watchdog");

            // Gửi PING vào socket cũ (đã đóng) không được ảnh hưởng; phiên mới im lặng phải bị watchdog abort.
            try { await first.SendJsonAsync(PacketType.PingPong, new PingPongPayload { IsPong = false, SentAtUnixMs = 1 }, TimeSpan.FromMilliseconds(200)); } catch { }

            // Phiên mới im inbound: watchdog phải abort nó (tạo reconnect lần 3) dù "ping cũ" đã cố gửi.
            ServerPeer third = await server.AcceptAsync(TimeSpan.FromSeconds(3), "reconnect do phiên mới im inbound");
            await ReadHandshakeAndInitialFrameAsync(third, "agent-watchdog");
            Assert.True(agent.ConnectionAttemptsForTest >= 3);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task AfterFailSafeUnlock_OldDuplicateLockDoesNotRelock_NewLockIdDoes()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        // Liveness timeout lớn hơn fail-safe để phiên còn sống cho bước gửi lệnh sau unlock.
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 5000, failSafeUnlockSeconds: 1);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-1", Locked = true, FailSafeUnlockSeconds = 1 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "lock-1", "LOCK"), "ACK LOCK", Wait);

            await WaitUntilAsync(() => !agent.ControlExecutor.IsLocked, "fail-safe unlock", TimeSpan.FromSeconds(3));

            // Duplicate LOCK cũ (cùng commandId) không được khóa lại.
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-1", Locked = true, FailSafeUnlockSeconds = 30 }, Wait);
            await Task.Delay(300);
            Assert.False(agent.ControlExecutor.IsLocked);

            // LOCK mới với ID mới được áp dụng.
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-2", Locked = true, FailSafeUnlockSeconds = 30 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "lock-2", "LOCK"), "ACK LOCK mới", Wait);
            Assert.True(agent.ControlExecutor.IsLocked);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    [Fact]
    public async Task InvalidFailSafeSeconds_IsClamped_NotUnbounded()
    {
        await using var server = new FakeServer();
        using var stop = new CancellationTokenSource();
        var agent = CreateAgent(server.Port, inboundLivenessTimeoutMs: 300, failSafeUnlockSeconds: 30);

        Task run = agent.RunAsync(stop.Token);
        try
        {
            ServerPeer peer = await server.AcceptAsync(Wait, "kết nối");
            await ReadHandshakeAndInitialFrameAsync(peer, "agent-watchdog");
            // yêu cầu 999999s phải bị clamp về max (300), không khóa vô hạn.
            await peer.SendJsonAsync(PacketType.CmdLockInput,
                new LockInputPayload { CommandId = "lock-clamp", Locked = true, FailSafeUnlockSeconds = 999999 }, Wait);
            await ReadUntilAsync(peer, p => IsAck(p, "lock-clamp", "LOCK"), "ACK LOCK", Wait);
            Assert.Equal(ProtocolConstants.MaxFailSafeAutoUnlockSeconds, agent.EffectiveFailSafeUnlockSecondsForTest);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    private static TcpClientAgent CreateAgent(int port, int inboundLivenessTimeoutMs = ProtocolConstants.TcpInboundLivenessTimeoutMs, int failSafeUnlockSeconds = ProtocolConstants.FailSafeAutoUnlockSeconds)
    {
        var agent = new TcpClientAgent("agent-watchdog", "PC-WATCHDOG", "Windows 11", "127.0.0.1", true, 0,
            sendTimeoutMs: 2000, inboundLivenessTimeoutMs: inboundLivenessTimeoutMs);
        // Áp policy fail-safe mặc định qua field ban đầu; test sẽ gửi lệnh LOCK để set.
        // Set baseline bằng reflection-free path: gửi command trong test.
        agent.UpdateDiscoveredServer("127.0.0.1", port);
        return agent;
    }

    private static bool IsAck(PacketEnvelope p, string commandId, string commandType)
    {
        if (p.Type != PacketType.Ack) return false;
        AckResponsePayload? ack = p.DeserializeJson<AckResponsePayload>();
        return string.Equals(ack?.CommandId, commandId, StringComparison.Ordinal)
            && string.Equals(ack?.CommandType, commandType, StringComparison.Ordinal);
    }

    // ---- local helpers copied minimal from lifecycle tests ----
    private static async Task ReadHandshakeAndInitialFrameAsync(ServerPeer peer, string expectedClientId)
    {
        PacketEnvelope handshakePacket = await ReadUntilAsync(peer, p => p.Type == PacketType.Handshake, "HANDSHAKE", Wait);
        HandshakePayload handshake = handshakePacket.DeserializeJson<HandshakePayload>()!;
        Assert.Equal(expectedClientId, handshake.ClientId);
        await ReadUntilAsync(peer, p => p.Type == PacketType.ScreenFrame, "frame JPEG đầu", Wait);
    }

    private static async Task<PacketEnvelope> ReadUntilAsync(ServerPeer peer, Func<PacketEnvelope, bool> match, string because, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            while (true)
            {
                PacketEnvelope? packet = await peer.ReadAsync(cts.Token);
                if (packet is null) throw new IOException($"EOF trước khi nhận {because}");
                if (match(packet)) return packet;
            }
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"Hết giờ chờ {because}");
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string because, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        while (!condition())
        {
            if (cts.IsCancellationRequested) throw new TimeoutException($"Hết giờ chờ {because}");
            await Task.Delay(30, cts.Token);
        }
    }

    private static async Task StopAgentAsync(TcpClientAgent agent, CancellationTokenSource stop, Task run)
    {
        stop.Cancel();
        await run.WaitAsync(Wait);
        Assert.False(agent.CaptureLoopRunningForTest);
        Assert.False(agent.WatchdogLoopRunningForTest);
        Assert.False(agent.HasActiveConnectionForTest);
        Assert.Equal(0, agent.LiveSessionTaskCountForTest);
    }

    private sealed class FakeServer : IAsyncDisposable
    {
        private readonly System.Net.Sockets.TcpListener _listener;
        private readonly System.Threading.Channels.Channel<ServerPeer> _accepted = System.Threading.Channels.Channel.CreateUnbounded<ServerPeer>();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _acceptLoop;
        public FakeServer()
        {
            _listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((System.Net.IPEndPoint)_listener.LocalEndpoint).Port;
            _acceptLoop = Task.Run(AcceptLoopAsync);
        }
        public int Port { get; }
        public async Task<ServerPeer> AcceptAsync(TimeSpan timeout, string because)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            cts.CancelAfter(timeout);
            try { return await _accepted.Reader.ReadAsync(cts.Token); }
            catch (OperationCanceledException) { throw new TimeoutException($"Hết giờ chờ {because}"); }
        }
        private async Task AcceptLoopAsync()
        {
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    var client = await _listener.AcceptTcpClientAsync(_cts.Token);
                    client.NoDelay = true;
                    var peer = new ServerPeer(client);
                    await _accepted.Writer.WriteAsync(peer, _cts.Token);
                }
            }
            catch { }
        }
        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            _listener.Stop();
            try { await _acceptLoop.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
            _cts.Dispose();
        }
    }

    private sealed class ServerPeer : IDisposable
    {
        private readonly System.Net.Sockets.TcpClient _client;
        public ServerPeer(System.Net.Sockets.TcpClient client) { _client = client; Stream = client.GetStream(); }
        public System.Net.Sockets.NetworkStream Stream { get; }
        public Task<PacketEnvelope?> ReadAsync(CancellationToken ct) => PacketFramer.ReadPacketAsync(Stream, ct);
        public async Task SendJsonAsync<T>(PacketType type, T payload, TimeSpan timeout)
        {
            using var cts = new CancellationTokenSource(timeout);
            await PacketFramer.WriteFrameAsync(Stream, type, PacketEnvelope.FromJson(type, payload).Payload, cts.Token);
        }
        public void Close() { try { _client.Close(); } catch { } }
        public void Dispose() => Close();
    }
}

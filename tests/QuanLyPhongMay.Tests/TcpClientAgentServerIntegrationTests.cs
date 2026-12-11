using System.Net;
using System.Net.Sockets;
using QuanLyPhongMay.Agent.TcpClient;
using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Server.State;
using QuanLyPhongMay.Server.TcpServer;
using Xunit;

namespace QuanLyPhongMay.Tests;

/// <summary>
/// OC-05R2 integration: <b>Agent thật</b> (TcpClientAgent, capture mô phỏng) nói chuyện với
/// <b>TcpControlServer thật</b> trên loopback — không fake server, không tự bịa PONG ở phía test.
///
/// Mục đích khác với regression: các case này chứng minh <i>đường ghép nối</i> (connect → grace →
/// heartbeat → lệnh/ACK → mất kết nối → phục hồi) hoạt động, chứ không nhắm bắt một mutation cụ thể.
/// Mọi bằng chứng là tín hiệu quan sát được (đếm lần kết nối, đếm PONG thật, LastAckDetail, trạng thái
/// khóa) và đều có hạn tường minh — không "sleep rồi kiểm IsConnected".
/// </summary>
public sealed class TcpClientAgentServerIntegrationTests
{
    private const string ClientId = "agent-integration";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(30)]
    public async Task AgentCohort_ConnectsAndReturnsPerClientLockAckOnLoopback(int agentCount)
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await TcpTestHarness.StartServerAsync(
            registry, telemetry, maxConnections: agentCount + 2, pingIntervalMs: 2_000, pongTimeoutMs: 5_000);
        using var stop = new CancellationTokenSource();
        var agents = Enumerable.Range(1, agentCount).Select(index =>
        {
            var agent = new TcpClientAgent(
                $"load-{index:D2}", $"PC-{index:D2}", "simulated", "127.0.0.1",
                isSimulated: true, themeSeed: index, sendTimeoutMs: 5_000, inboundLivenessTimeoutMs: 10_000);
            agent.UpdateDiscoveredServer("127.0.0.1", port);
            return agent;
        }).ToArray();
        Task[] runs = agents.Select(agent => agent.RunAsync(stop.Token)).ToArray();
        try
        {
            await TcpTestHarness.WaitUntilAsync(
                () => Enumerable.Range(1, agentCount).All(index => registry.GetById($"load-{index:D2}")?.IsTcpConnected == true),
                $"{agentCount} Agent chưa đăng ký cùng lúc", Wait);

            int accepted = 0;
            for (int index = 1; index <= agentCount; index++)
            {
                accepted += await server.SendLockInputCommandAsync($"load-{index:D2}", locked: true);
            }
            Assert.Equal(agentCount, accepted);
            await TcpTestHarness.WaitUntilAsync(
                () => agents.All(agent => agent.ControlExecutor.IsLocked),
                $"Chưa áp lệnh LOCK ở {agentCount} Agent", Wait);
            await TcpTestHarness.WaitUntilAsync(
                () => server.GetRecentCommandResults(50).Count(result => result.Kind == PendingCommandResultKind.Acknowledged) >= agentCount,
                $"Server chưa nhận đủ {agentCount} ACK", Wait);
            Assert.All(Enumerable.Range(1, agentCount), index =>
                Assert.Contains(server.GetRecentCommandResults(50), result =>
                    result.ClientId == $"load-{index:D2}" && result.Kind == PendingCommandResultKind.Acknowledged));
        }
        finally
        {
            stop.Cancel();
            foreach (Task run in runs)
            {
                await run.WaitAsync(Wait);
            }
            await TcpTestHarness.StopServerAsync(server);
        }
    }

    /// <summary>
    /// Phiên khỏe sống qua nhiều heartbeat. Quan hệ tham số phải đúng chiều: liveness của Agent
    /// (2.5 s) phải RỘNG HƠN chu kỳ PING của Server (400 ms) — nếu liveness ngắn hơn chu kỳ PING thì
    /// watchdog abort phiên khỏe một cách hợp lý (đó là hành vi đúng, không phải lỗi). Grace phiên mới
    /// là 5 s, nên PING đầu tới trễ (400 ms) vẫn nằm gọn trong grace.
    /// </summary>
    [Fact]
    public async Task HealthySession_SurvivesMultipleHeartbeats()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await TcpTestHarness.StartServerAsync(
            registry,
            telemetry,
            maxConnections: 4,
            pingIntervalMs: 400,
            pongTimeoutMs: 2_000);

        TcpClientAgent agent = CreateAgent(port, inboundLivenessTimeoutMs: 2_500, sendTimeoutMs: 2_000);
        using var stop = new CancellationTokenSource();
        Task run = agent.RunAsync(stop.Token);
        try
        {
            await TcpTestHarness.WaitUntilAsync(
                () => registry.GetById(ClientId)?.IsTcpConnected == true, "Agent chưa đăng ký với Server", Wait);
            int attemptsAfterConnect = agent.ConnectionAttemptsForTest;

            // Chờ 3 PONG thật của Agent (do PING thật của Server kích hoạt).
            await TcpTestHarness.WaitUntilAsync(
                () => agent.PongCountForTest >= 3, "Agent chưa trả đủ 3 PONG cho PING thật", Wait);

            // Không reconnect lần nào: phiên đầu vẫn là phiên đang phục vụ.
            Assert.Equal(attemptsAfterConnect, agent.ConnectionAttemptsForTest);
            Assert.True(agent.IsConnected);
            Assert.True(registry.GetById(ClientId)?.IsTcpConnected);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
            await TcpTestHarness.StopServerAsync(server);
        }
    }

    /// <summary>
    /// LOCK/UNLOCK qua Server thật: Agent thật áp trạng thái và trả ACK thật; sau khi Server đóng phiên,
    /// Agent tự reconnect và nhận lệnh mới thành công trên phiên mới.
    /// </summary>
    [Fact]
    public async Task LockAckRoundTrip_OverRealServer_ThenReconnectAndServeAgain()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await TcpTestHarness.StartServerAsync(
            registry,
            telemetry,
            maxConnections: 4,
            pingIntervalMs: 1_000,
            pongTimeoutMs: 2_000);

        TcpClientAgent agent = CreateAgent(port, inboundLivenessTimeoutMs: 5_000, sendTimeoutMs: 2_000);
        using var stop = new CancellationTokenSource();
        Task run = agent.RunAsync(stop.Token);
        try
        {
            await TcpTestHarness.WaitUntilAsync(
                () => registry.GetById(ClientId)?.IsTcpConnected == true, "Agent chưa đăng ký", Wait);

            // LOCK thật: Agent áp trạng thái và Server nhận ACK thật.
            Assert.Equal(1, await server.SendLockInputCommandAsync(ClientId, locked: true));
            await TcpTestHarness.WaitUntilAsync(() => agent.ControlExecutor.IsLocked, "Agent chưa khóa", Wait);
            await TcpTestHarness.WaitUntilAsync(
                () => registry.GetById(ClientId)?.LastAckDetail.Contains("Đã khóa", StringComparison.Ordinal) == true,
                "Server chưa nhận ACK LOCK từ Agent", Wait);

            // UNLOCK thật: chiều ngược lại, ACK mang loại UNLOCK.
            Assert.Equal(1, await server.SendLockInputCommandAsync(ClientId, locked: false));
            await TcpTestHarness.WaitUntilAsync(() => !agent.ControlExecutor.IsLocked, "Agent chưa mở khóa", Wait);
            await TcpTestHarness.WaitUntilAsync(
                () => registry.GetById(ClientId)?.LastAckDetail.Contains("Đã mở khóa", StringComparison.Ordinal) == true,
                "Server chưa nhận ACK UNLOCK từ Agent", Wait);

            int before = agent.ConnectionAttemptsForTest;

            // Server đóng socket của phiên: Agent phải tự reconnect (không dựa vào sleep).
            server.SessionForTest(ClientId)?.Close();
            await TcpTestHarness.WaitUntilAsync(
                () => agent.ConnectionAttemptsForTest > before, "Agent không reconnect sau khi Server đóng phiên", Wait);
            await TcpTestHarness.WaitUntilAsync(
                () => registry.GetById(ClientId)?.IsTcpConnected == true, "Agent chưa đăng ký lại", Wait);

            // Phiên MỚI: lệnh mới vẫn chạy, ACK vẫn về.
            Assert.Equal(1, await server.SendLockInputCommandAsync(ClientId, locked: true));
            await TcpTestHarness.WaitUntilAsync(() => agent.ControlExecutor.IsLocked, "Agent không khóa trên phiên mới", Wait);
            await TcpTestHarness.WaitUntilAsync(
                () => registry.GetById(ClientId)?.LastAckDetail.Contains("Đã khóa", StringComparison.Ordinal) == true,
                "Server không nhận ACK trên phiên mới", Wait);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
            await TcpTestHarness.StopServerAsync(server);
        }
    }

    [Fact]
    public async Task RetryDuplicateAfterFailSafe_UsesAgentSnapshotAndUpdatesRegistry()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer firstServer, int port) = await TcpTestHarness.StartServerAsync(
            registry, telemetry, maxConnections: 4, pingIntervalMs: 1_000, pongTimeoutMs: 2_000);
        TcpClientAgent agent = CreateAgent(port, inboundLivenessTimeoutMs: 5_000, sendTimeoutMs: 2_000);
        using var stop = new CancellationTokenSource();
        Task run = agent.RunAsync(stop.Token);
        TcpControlServer? secondServer = null;
        try
        {
            await TcpTestHarness.WaitUntilAsync(
                () => registry.GetById(ClientId)?.IsTcpConnected == true, "Agent chưa đăng ký", Wait);

            const string commandId = "integration-retry-snapshot";
            ClientSession firstSession = firstServer.SessionForTest(ClientId)!;
            var firstPayload = new LockInputPayload
            {
                CommandId = commandId, Attempt = 0, Locked = true, FailSafeUnlockSeconds = 1
            };
            Assert.True(firstServer.LedgerForTest.TryRegister(
                firstSession,
                new PendingCommandSpec(commandId, new[] { "LOCK" }, TimeSpan.FromSeconds(5), "LOCK", 0)));
            Assert.True(await firstSession.SendPacketAsync(PacketEnvelope.FromJson(PacketType.CmdLockInput, firstPayload)));
            await TcpTestHarness.WaitUntilAsync(() => agent.ControlExecutor.IsLocked, "Agent chưa khóa", Wait);
            await TcpTestHarness.WaitUntilAsync(
                () => registry.GetById(ClientId)?.IsLocked == true, "Registry chưa nhận LOCK", Wait);

            await TcpTestHarness.StopServerAsync(firstServer);
            await TcpTestHarness.WaitUntilAsync(
                () => !agent.ControlExecutor.IsLocked, "Agent chưa fail-safe unlock", TimeSpan.FromSeconds(5));
            Assert.False(agent.ControlExecutor.IsLocked);
            Assert.True(
                registry.GetById(ClientId)!.IsLocked,
                "Registry phải còn stale locked trước khi retry cung cấp snapshot false");

            (secondServer, int restartedPort) = await TcpTestHarness.StartServerAsync(
                registry, telemetry, maxConnections: 4, pingIntervalMs: 1_000, pongTimeoutMs: 2_000, port: port);
            Assert.Equal(port, restartedPort);
            await TcpTestHarness.WaitUntilAsync(
                () => registry.GetById(ClientId)?.IsTcpConnected == true && secondServer.SessionForTest(ClientId) is not null,
                "Agent chưa reconnect", Wait);

            ClientSession secondSession = secondServer.SessionForTest(ClientId)!;
            var retryPayload = new LockInputPayload
            {
                CommandId = commandId, Attempt = 1, Locked = true, FailSafeUnlockSeconds = 1
            };
            Assert.True(secondServer.LedgerForTest.TryRegister(
                secondSession,
                new PendingCommandSpec(commandId, new[] { "LOCK" }, TimeSpan.FromSeconds(5), "LOCK", 1)));
            Assert.True(await secondSession.SendPacketAsync(PacketEnvelope.FromJson(PacketType.CmdLockInput, retryPayload)));

            await TcpTestHarness.WaitUntilAsync(
                () => secondServer.GetRecentCommandResults().Any(r => r.CommandId == commandId),
                "Server chưa nhận ACK retry", Wait);
            Assert.False(agent.ControlExecutor.IsLocked);
            Assert.False(registry.GetById(ClientId)!.IsLocked);
            Assert.Equal(
                PendingCommandResultKind.AckFailed,
                Assert.Single(secondServer.GetRecentCommandResults().Where(r => r.CommandId == commandId)).Kind);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
            if (secondServer is not null)
            {
                await TcpTestHarness.StopServerAsync(secondServer);
            }
            else
            {
                await TcpTestHarness.StopServerAsync(firstServer);
            }
        }
    }

    /// <summary>
    /// Server thật dừng hẳn rồi trở lại trên cùng cổng. Agent phải đi qua backoff, kết nối lại, nhận
    /// PING thật (PONG tăng) và thực thi lệnh LOCK mới có ACK thật — không chỉ "connect được".
    /// </summary>
    [Fact]
    public async Task ServerRestart_AgentRecoversAndServesHeartbeatAndCommand()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer firstServer, int port) = await TcpTestHarness.StartServerAsync(
            registry,
            telemetry,
            maxConnections: 4,
            pingIntervalMs: 400,
            pongTimeoutMs: 2_000);

        TcpClientAgent agent = CreateAgent(port, inboundLivenessTimeoutMs: 2_500, sendTimeoutMs: 2_000);
        using var stop = new CancellationTokenSource();
        Task run = agent.RunAsync(stop.Token);
        bool firstServerStopped = false;
        TcpControlServer? secondServer = null;
        try
        {
            await TcpTestHarness.WaitUntilAsync(
                () => registry.GetById(ClientId)?.IsTcpConnected == true, "Agent chưa đăng ký ban đầu", Wait);

            await TcpTestHarness.StopServerAsync(firstServer);
            firstServerStopped = true;
            int attemptsAfterStop = agent.ConnectionAttemptsForTest;
            await TcpTestHarness.WaitUntilAsync(
                () => agent.ConnectionAttemptsForTest > attemptsAfterStop,
                "Agent không thử lại sau khi Server dừng",
                TimeSpan.FromSeconds(10));

            (secondServer, int restartedPort) = await TcpTestHarness.StartServerAsync(
                registry,
                telemetry,
                maxConnections: 4,
                pingIntervalMs: 400,
                pongTimeoutMs: 2_000,
                port: port);
            Assert.Equal(port, restartedPort);

            int pongsBefore = agent.PongCountForTest;
            await TcpTestHarness.WaitUntilAsync(
                () => registry.GetById(ClientId)?.IsTcpConnected == true,
                "Agent chưa phục hồi sau khi Server trở lại",
                Wait);
            await TcpTestHarness.WaitUntilAsync(
                () => agent.PongCountForTest > pongsBefore,
                "Agent không trao đổi heartbeat sau khi phục hồi",
                Wait);

            Assert.Equal(1, await secondServer.SendLockInputCommandAsync(ClientId, locked: true));
            await TcpTestHarness.WaitUntilAsync(
                () => agent.ControlExecutor.IsLocked,
                "Agent không nhận lệnh LOCK sau khi phục hồi",
                Wait);
            await TcpTestHarness.WaitUntilAsync(
                () => registry.GetById(ClientId)?.LastAckDetail.Contains("Đã khóa", StringComparison.Ordinal) == true,
                "Server không nhận ACK LOCK sau khi phục hồi",
                Wait);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
            if (secondServer is not null)
            {
                await TcpTestHarness.StopServerAsync(secondServer);
            }

            if (!firstServerStopped)
            {
                await TcpTestHarness.StopServerAsync(firstServer);
            }
        }
    }

    /// <summary>
    /// Reconnect im lặng: phiên mới không có inbound nào, nhưng fail-safe vẫn unlock đúng hạn tính từ
    /// inbound cuối của <b>toàn Agent</b> — reconnect không được reset đồng hồ đó.
    /// Transport là loopback thật của Agent; đầu bên kia là listener im (không handshake, không PING).
    /// </summary>
    [Fact]
    public async Task SilentReconnect_StillUnlocksAtFailSafeDeadline()
    {
        using var listener = new SilentListener();
        TcpClientAgent agent = CreateAgent(listener.Port, inboundLivenessTimeoutMs: 800, sendTimeoutMs: 2_000);
        using var stop = new CancellationTokenSource();
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        Task run = agent.RunAsync(stop.Token);
        try
        {
            SocketSession first = await listener.AcceptAsync(Wait, "kết nối đầu");
            await SocketSession.ReadHandshakeAndInitialFrameAsync(first, ClientId, Wait);
            await first.SendJsonAsync(PacketType.CmdLockInput, new LockInputPayload
            {
                CommandId = "integration-silent-lock",
                Locked = true,
                FailSafeUnlockSeconds = 2
            }, Wait);
            await first.ReadUntilAckAsync("integration-silent-lock", "LOCK", Wait);
            Assert.True(agent.ControlExecutor.IsLocked);

            // Phiên im -> watchdog abort (~0.9 s) -> Agent reconnect vào listener im này.
            SocketSession second = await listener.AcceptAsync(TimeSpan.FromSeconds(8), "reconnect sau phiên im");
            await SocketSession.ReadHandshakeAndInitialFrameAsync(second, ClientId, Wait);

            // Fail-safe 2 s tính từ inbound cuối của toàn Agent (LOCK ở ~0.1 s); reconnect không reset.
            await TcpTestHarness.WaitUntilAsync(
                () => !agent.ControlExecutor.IsLocked, "fail-safe không unlock xuyên reconnect", TimeSpan.FromSeconds(6));
            Assert.InRange(stopwatch.Elapsed.TotalSeconds, 1.8, 4.0);
            Assert.True(agent.ConnectionAttemptsForTest >= 2, "Kịch bản phải có reconnect thật.");
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
        }
    }

    private static TcpClientAgent CreateAgent(int port, int inboundLivenessTimeoutMs, int sendTimeoutMs)
    {
        var agent = new TcpClientAgent(
            ClientId, "PC-INTEGRATION", "Windows 11", "127.0.0.1", isSimulated: true, themeSeed: 0,
            sendTimeoutMs: sendTimeoutMs, inboundLivenessTimeoutMs: inboundLivenessTimeoutMs);
        agent.UpdateDiscoveredServer("127.0.0.1", port);
        return agent;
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

    /// <summary>Listener loopback không handshake, không PING — dùng cho kịch bản "Server im".</summary>
    private sealed class SilentListener : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        public SilentListener()
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        }

        public int Port { get; }

        public async Task<SocketSession> AcceptAsync(TimeSpan timeout, string because)
        {
            using var cts = new CancellationTokenSource(timeout);
            try
            {
                TcpClient client = await _listener.AcceptTcpClientAsync(cts.Token);
                client.NoDelay = true;
                return new SocketSession(client);
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException($"Hết giờ chờ {because}");
            }
        }

        public void Dispose()
        {
            try { _listener.Stop(); } catch { }
        }
    }

    private sealed class SocketSession : IDisposable
    {
        private readonly TcpClient _client;

        public SocketSession(TcpClient client)
        {
            _client = client;
            Stream = client.GetStream();
        }

        public NetworkStream Stream { get; }

        public static async Task ReadHandshakeAndInitialFrameAsync(SocketSession session, string clientId, TimeSpan timeout)
        {
            using var cts = new CancellationTokenSource(timeout);
            HandshakePayload? handshake = null;
            bool sawFrame = false;
            try
            {
                while (!sawFrame)
                {
                    PacketEnvelope? packet = await PacketFramer.ReadPacketAsync(session.Stream, cts.Token);
                    if (packet is null)
                    {
                        throw new IOException("EOF trước khi nhận handshake/frame đầu");
                    }

                    if (packet.Type == PacketType.Handshake)
                    {
                        handshake = packet.DeserializeJson<HandshakePayload>();
                    }
                    else if (packet.Type == PacketType.ScreenFrame)
                    {
                        sawFrame = true;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException("Hết giờ chờ handshake + frame đầu");
            }

            Assert.NotNull(handshake);
            Assert.Equal(clientId, handshake!.ClientId);
        }

        public async Task SendJsonAsync<T>(PacketType type, T payload, TimeSpan timeout)
        {
            using var cts = new CancellationTokenSource(timeout);
            await PacketFramer.WriteFrameAsync(Stream, type, PacketEnvelope.FromJson(type, payload).Payload, cts.Token);
        }

        public async Task<PacketEnvelope> ReadUntilAckAsync(string commandId, string commandType, TimeSpan timeout)
        {
            using var cts = new CancellationTokenSource(timeout);
            try
            {
                while (true)
                {
                    PacketEnvelope? packet = await PacketFramer.ReadPacketAsync(Stream, cts.Token);
                    if (packet is null)
                    {
                        throw new IOException($"EOF trước khi nhận ACK {commandType} {commandId}");
                    }

                    if (packet.Type != PacketType.Ack)
                    {
                        continue;
                    }

                    AckResponsePayload? ack = packet.DeserializeJson<AckResponsePayload>();
                    if (ack is not null
                        && string.Equals(ack.CommandId, commandId, StringComparison.Ordinal)
                        && string.Equals(ack.CommandType, commandType, StringComparison.Ordinal))
                    {
                        return packet;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException($"Hết giờ chờ ACK {commandType} {commandId}");
            }
        }

        public void Dispose()
        {
            try { _client.Close(); } catch { }
        }
    }
}

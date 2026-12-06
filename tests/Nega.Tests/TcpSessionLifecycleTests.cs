using System.Net;
using System.Net.Sockets;
using System.Text;
using Nega.Common.Models;
using Nega.Common.Protocol;
using Nega.Common.Security;
using Nega.Server.State;
using Nega.Server.TcpServer;

namespace Nega.Tests;

/// <summary>
/// Regression cho vòng đời phiên TCP phía Server (P1a): thay phiên cùng ClientId, EOF,
/// cancel và dừng server — kể cả phiên chưa handshake. Chỉ dùng loopback + cổng do OS cấp.
/// </summary>
public sealed class TcpSessionLifecycleTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task DuplicateClientId_ReplacementClosesOldSessionAndKeepsNewOneCurrent()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);

        try
        {
            await using Peer first = await Peer.ConnectAsync(port);
            await first.SendHandshakeAsync("dup-01");
            await WaitUntilAsync(
                () => registry.GetById("dup-01")?.IsTcpConnected == true,
                "phiên đầu tiên chưa được đăng ký");

            await using Peer second = await Peer.ConnectAsync(port);
            await second.SendHandshakeAsync("dup-01");

            Assert.True(
                await first.WaitForCloseAsync(WaitTimeout),
                "Server không đóng socket của phiên cũ sau khi phiên mới cùng ClientId đăng ký");

            // Barrier: pong chỉ được xử lý sau khi handshake (gồm việc chờ phiên cũ đóng) hoàn tất.
            await second.SendPongAsync(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 4242);
            await WaitUntilAsync(
                () => registry.GetById("dup-01")?.PingMs >= 4242,
                "phiên mới chưa xử lý pong sau handshake");

            Assert.True(
                registry.GetById("dup-01")!.IsTcpConnected,
                "Phiên cũ đóng muộn đã đánh dấu ngắt kết nối của phiên mới");

            Assert.Equal(1, await server.SendLockInputCommandAsync("dup-01", true));
            PacketEnvelope? command = await second.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout);
            Assert.NotNull(command);
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task PeerEof_ClosesSessionAndMarksWorkstationDisconnected()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);

        try
        {
            Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("eof-01");
            await WaitUntilAsync(
                () => registry.GetById("eof-01")?.IsTcpConnected == true,
                "phiên chưa được đăng ký");

            await peer.DisposeAsync(); // máy trạm đóng socket

            await WaitUntilAsync(
                () => registry.GetById("eof-01")?.IsTcpConnected == false,
                "EOF không đánh dấu ngắt kết nối");
            Assert.Equal(0, await server.SendLockInputCommandAsync("eof-01", true));
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task ServerStop_ClosesHandshakedAndPreHandshakeSessions()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);

        try
        {
            // Kết nối chưa handshake mở trước: vòng accept tuần tự nên khi phiên sau đã đăng ký
            // thì kết nối này chắc chắn đã được server nhận và theo dõi.
            await using Peer preHandshake = await Peer.ConnectAsync(port);

            await using Peer handshaked = await Peer.ConnectAsync(port);
            await handshaked.SendHandshakeAsync("stop-01");
            await WaitUntilAsync(
                () => registry.GetById("stop-01")?.IsTcpConnected == true,
                "phiên chưa được đăng ký");

            await server.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

            Assert.True(
                await preHandshake.WaitForCloseAsync(WaitTimeout),
                "Dừng server không đóng phiên chưa handshake");
            Assert.True(
                await handshaked.WaitForCloseAsync(WaitTimeout),
                "Dừng server không đóng phiên đã handshake");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task RunSession_CancelWithoutHandshake_ClosesSocketAndCompletes()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        try
        {
            Task<TcpClient> accept = listener.AcceptTcpClientAsync();
            await using Peer peer = await Peer.ConnectAsync(port);
            TcpClient serverSide = await accept;

            var registry = new WorkstationRegistry();
            var telemetry = new TelemetryService();
            var closed = new TaskCompletionSource<ClientSession>(TaskCreationOptions.RunContinuationsAsynchronously);

            await using var session = new ClientSession(
                serverSide,
                registry,
                telemetry,
                (_, _) => Task.CompletedTask,
                s => closed.TrySetResult(s));

            using var cts = new CancellationTokenSource();
            Task run = session.RunSessionAsync(cts.Token);
            cts.Cancel();

            await run.WaitAsync(WaitTimeout);
            Assert.Same(session, await closed.Task.WaitAsync(WaitTimeout));
            Assert.True(
                await peer.WaitForCloseAsync(WaitTimeout),
                "Cancel không đóng socket của phiên");
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task RepeatedHandshake_WithDifferentId_DoesNotLeaveGhostWorkstation()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using (Peer peer = await Peer.ConnectAsync(port))
            {
                await peer.SendHandshakeAsync("original-id");
                await WaitUntilAsync(
                    () => registry.GetById("original-id")?.IsTcpConnected == true,
                    "first identity not registered");
                await peer.SendHandshakeAsync("changed-id");
                // Accept either rejecting the second handshake or ignoring it. In both cases,
                // closing the peer must leave neither identity marked TCP-connected.
            }

            await WaitUntilAsync(
                () => registry.GetById("original-id")?.IsTcpConnected != true
                    && registry.GetById("changed-id")?.IsTcpConnected != true,
                "closed session left a ghost TCP-connected identity after repeated handshake");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task RepeatedHandshake_WithSameId_ClosesSession()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("same-id");
            await WaitUntilAsync(
                () => registry.GetById("same-id")?.IsTcpConnected == true,
                "phiên chưa được đăng ký");

            await peer.SendHandshakeAsync("same-id");

            Assert.True(
                await peer.WaitForCloseAsync(WaitTimeout),
                "Handshake lặp cùng ClientId không đóng phiên");
            await WaitUntilAsync(
                () => registry.GetById("same-id")?.IsTcpConnected == false,
                "Handshake lặp cùng ClientId để lại trạng thái TCP-connected");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task RepeatedHandshake_WithDifferentId_ClosesSessionAndClearsFirstIdentity()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("first-id");
            await WaitUntilAsync(
                () => registry.GetById("first-id")?.IsTcpConnected == true,
                "phiên chưa được đăng ký");

            await peer.SendHandshakeAsync("second-id");

            Assert.True(
                await peer.WaitForCloseAsync(WaitTimeout),
                "Handshake lặp khác ClientId không đóng phiên");
            await WaitUntilAsync(
                () => registry.GetById("first-id")?.IsTcpConnected == false,
                "Danh tính đầu vẫn TCP-connected sau khi phiên đóng");
            Assert.Null(registry.GetById("second-id"));
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Theory]
    [InlineData(PacketType.ScreenFrame)]
    [InlineData(PacketType.Ack)]
    [InlineData(PacketType.PingPong)]
    public async Task PacketBeforeHandshake_IsRejectedWithoutStateChange(PacketType type)
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);

            PacketEnvelope probe = type switch
            {
                PacketType.Ack => PacketEnvelope.FromJson(type, new AckResponsePayload
                {
                    ClientId = "ghost",
                    CommandType = "LOCK",
                    Detail = "before-handshake"
                }),
                PacketType.ScreenFrame => new PacketEnvelope(type, new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 }),
                _ => PacketEnvelope.FromJson(type, new PingPongPayload { IsPong = true, SentAtUnixMs = 1 })
            };

            await peer.SendRawAsync(probe.Type, probe.Payload);

            Assert.True(
                await peer.WaitForCloseAsync(WaitTimeout),
                $"Gói {type} trước handshake không bị đóng phiên");
            Assert.Empty(registry.GetAllSorted());
            Assert.Equal(0, telemetry.TcpFramesCount);
            Assert.DoesNotContain(telemetry.GetRecentLogs(60), log => log.Category == "LOCK");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task AckBeforeHandshake_DoesNotModifyExistingWorkstation()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        registry.UpsertFromUdpDiscovery(new UdpAnnounceMessage
        {
            ClientId = "seeded",
            Hostname = "MAY-SEED",
            IpAddress = "10.0.0.9",
            IsSimulated = true
        }, "10.0.0.9");
        Assert.False(registry.GetById("seeded")!.IsLocked);

        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendJsonAsync(PacketType.Ack, new AckResponsePayload
            {
                ClientId = "seeded",
                CommandType = "LOCK",
                Detail = "forged-before-handshake"
            });

            Assert.True(await peer.WaitForCloseAsync(WaitTimeout), "ACK trước handshake không bị đóng phiên");
            Assert.False(registry.GetById("seeded")!.IsLocked);
            Assert.DoesNotContain(telemetry.GetRecentLogs(60), log => log.Message.Contains("forged-before-handshake"));
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Handshake_WithEmptyPayload_IsRejected()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendRawAsync(PacketType.Handshake, Array.Empty<byte>());

            Assert.True(await peer.WaitForCloseAsync(WaitTimeout), "Handshake rỗng không bị đóng phiên");
            Assert.Empty(registry.GetAllSorted());
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Handshake_WithEmptyClientId_IsRejected()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            // HMAC hợp lệ cho chính ClientId rỗng, để chỉ còn kiểm tra ClientId có chặn được hay không.
            await peer.SendHandshakeAsync("   ");

            Assert.True(await peer.WaitForCloseAsync(WaitTimeout), "Handshake ClientId rỗng không bị đóng phiên");
            Assert.Empty(registry.GetAllSorted());
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Handshake_WithInvalidJson_IsRejected()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendRawAsync(PacketType.Handshake, Encoding.UTF8.GetBytes("{\"clientId\": "));

            Assert.True(await peer.WaitForCloseAsync(WaitTimeout), "Handshake JSON lỗi không bị đóng phiên");
            Assert.Empty(registry.GetAllSorted());
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Handshake_WithBadAuthTag_IsRejected()
    {
        // Test cần cluster key khác rỗng; TestEnvironment đặt NEGA_CLUSTER_KEY trước khi config được nạp.
        Assert.False(
            string.IsNullOrWhiteSpace(NegaRuntimeConfig.Current.ClusterKey),
            "Test cần NEGA_CLUSTER_KEY khác rỗng để kiểm tra HMAC");

        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("bad-auth-id", authTag: "DEADBEEF");

            Assert.True(await peer.WaitForCloseAsync(WaitTimeout), "Handshake sai HMAC không bị đóng phiên");
            Assert.Null(registry.GetById("bad-auth-id"));
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Ack_WithMismatchedClientId_IsRejectedBeforeSideEffects()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer a = await Peer.ConnectAsync(port);
            await a.SendHandshakeAsync("ack-a");
            await WaitUntilAsync(
                () => registry.GetById("ack-a")?.IsTcpConnected == true,
                "phiên A chưa được đăng ký");

            await using Peer b = await Peer.ConnectAsync(port);
            await b.SendHandshakeAsync("ack-b");
            await WaitUntilAsync(
                () => registry.GetById("ack-b")?.IsTcpConnected == true,
                "phiên B chưa được đăng ký");

            telemetry.RegisterAlertBroadcast(
                new EmergencyAlertPayload { AlertId = "alert-1", Title = "Test", Message = "Test" },
                2);

            // A giả danh B: một ACK đổi trạng thái khóa, một ACK xác nhận thông báo.
            await a.SendJsonAsync(PacketType.Ack, new AckResponsePayload
            {
                ClientId = "ack-b",
                CommandType = "LOCK",
                Detail = "forged-lock"
            });
            await a.SendJsonAsync(PacketType.Ack, new AckResponsePayload
            {
                ClientId = "ack-b",
                CommandId = "alert-1",
                CommandType = "ALERT_READ",
                Hostname = "FAKE-HOST",
                Detail = "forged-alert"
            });

            // Barrier: pong của A chỉ được xử lý sau hai ACK trên cùng một luồng.
            await a.SendPongAsync(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 4242);
            await WaitUntilAsync(
                () => registry.GetById("ack-a")?.PingMs >= 4242,
                "server chưa xử lý pong");

            WorkstationState target = registry.GetById("ack-b")!;
            Assert.False(target.IsLocked);
            Assert.Equal("Sẵn sàng", target.LastAckDetail);
            Assert.DoesNotContain(telemetry.GetRecentLogs(60), log => log.Message.Contains("forged-"));

            // Không có ACK nào được ghi nhận cho thông báo (RecordAlertAck chạy cùng khối với log ở trên).
            object summary = Assert.Single(telemetry.GetAlertSummaries());
            int ackCount = (int)summary.GetType().GetProperty("AckCount")!.GetValue(summary)!;
            Assert.Equal(0, ackCount);
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task ValidSession_AcceptsFrameAckAndPong()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("valid-01");
            await WaitUntilAsync(
                () => registry.GetById("valid-01")?.IsTcpConnected == true,
                "phiên chưa được đăng ký");

            await peer.SendRawAsync(PacketType.ScreenFrame, new byte[] { 0xFF, 0xD8, 0x11, 0x22 });
            await peer.SendPongAsync(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 4242);
            await WaitUntilAsync(
                () => registry.GetById("valid-01")?.PingMs >= 4242,
                "PONG hợp lệ không được xử lý");

            await peer.SendJsonAsync(PacketType.Ack, new AckResponsePayload
            {
                ClientId = "valid-01",
                CommandType = "LOCK",
                Detail = "locked-ok"
            });
            await WaitUntilAsync(
                () => registry.GetById("valid-01")!.IsLocked,
                "ACK hợp lệ không cập nhật trạng thái khóa");

            WorkstationState state = registry.GetById("valid-01")!;
            Assert.Equal(1, state.TotalFramesReceived);
            Assert.Equal(1, telemetry.TcpFramesCount);
            Assert.Equal("locked-ok", state.LastAckDetail);

            // So khớp ClientId theo OrdinalIgnoreCase như dictionary: khác hoa/thường vẫn hợp lệ.
            await peer.SendJsonAsync(PacketType.Ack, new AckResponsePayload
            {
                ClientId = "VALID-01",
                CommandType = "UNLOCK",
                Detail = "unlocked-ok"
            });
            await WaitUntilAsync(
                () => !registry.GetById("valid-01")!.IsLocked,
                "ACK khác hoa/thường bị từ chối nhầm");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task AlertAck_CaseVariantsFromSameSession_CountOnce()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("case-client");
            await WaitUntilAsync(() => registry.GetById("case-client")?.IsTcpConnected == true,
                "session not registered");
            telemetry.RegisterAlertBroadcast(new EmergencyAlertPayload
                { AlertId = "case-alert", Title = "Test", Message = "Test" }, 1);
            foreach (string id in new[] { "case-client", "CASE-CLIENT" })
            {
                await peer.SendJsonAsync(PacketType.Ack, new AckResponsePayload
                {
                    ClientId = id, CommandId = "case-alert", CommandType = "ALERT_READ",
                    Hostname = "TEST-PC", Success = true
                });
            }
            await peer.SendPongAsync(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 4242);
            await WaitUntilAsync(() => registry.GetById("case-client")?.PingMs >= 4242,
                "ACK barrier not reached");
            object summary = Assert.Single(telemetry.GetAlertSummaries());
            int count = (int)summary.GetType().GetProperty("AckCount")!.GetValue(summary)!;
            Assert.Equal(1, count);
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task AlertAck_ReconnectWithDifferentCasing_CountsOnce()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            telemetry.RegisterAlertBroadcast(new EmergencyAlertPayload
                { AlertId = "reconn-alert", Title = "Test", Message = "Test" }, 1);

            await using (Peer first = await Peer.ConnectAsync(port))
            {
                await first.SendHandshakeAsync("reconn-client");
                await WaitUntilAsync(
                    () => registry.GetById("reconn-client")?.IsTcpConnected == true,
                    "phiên đầu chưa đăng ký");
                await first.SendJsonAsync(PacketType.Ack, new AckResponsePayload
                {
                    ClientId = "reconn-client", CommandId = "reconn-alert", CommandType = "ALERT_READ", Hostname = "TEST-PC"
                });
                await first.SendPongAsync(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 4242);
                await WaitUntilAsync(
                    () => registry.GetById("reconn-client")?.PingMs >= 4242,
                    "ACK barrier phiên đầu chưa tới");
            }

            await WaitUntilAsync(
                () => registry.GetById("reconn-client")?.IsTcpConnected == false,
                "phiên đầu chưa đóng");

            // Kết nối lại với casing khác: cùng một máy, không được tính thành hai.
            await using (Peer second = await Peer.ConnectAsync(port))
            {
                await second.SendHandshakeAsync("RECONN-CLIENT");
                await WaitUntilAsync(
                    () => registry.GetById("reconn-client")?.IsTcpConnected == true,
                    "phiên sau chưa đăng ký");
                await second.SendJsonAsync(PacketType.Ack, new AckResponsePayload
                {
                    ClientId = "RECONN-CLIENT", CommandId = "reconn-alert", CommandType = "ALERT_READ", Hostname = "TEST-PC"
                });
                await second.SendPongAsync(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 7777);
                await WaitUntilAsync(
                    () => registry.GetById("reconn-client")?.PingMs >= 7777,
                    "ACK barrier phiên sau chưa tới");
            }

            object summary = Assert.Single(telemetry.GetAlertSummaries());
            int count = (int)summary.GetType().GetProperty("AckCount")!.GetValue(summary)!;
            Assert.Equal(1, count);
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    private static async Task<(TcpControlServer Server, int Port)> StartServerAsync(
        WorkstationRegistry registry,
        TelemetryService telemetry)
    {
        // Cổng 0: server giữ cổng OS cấp suốt thời gian test, không có khoảng trống như probe-rồi-đóng.
        var server = new TcpControlServer(registry, telemetry, 0, IPAddress.Loopback);
        await server.StartAsync(CancellationToken.None);
        return (server, server.BoundPort);
    }

    private static async Task StopServerAsync(TcpControlServer server)
    {
        try
        {
            await server.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            server.Dispose();
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string because)
    {
        DateTime deadline = DateTime.UtcNow + WaitTimeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Hết thời gian chờ: {because}");
            }

            await Task.Delay(10);
        }
    }

    /// <summary>Đầu cuối TCP phía máy trạm dùng trong test, nói đúng PacketFramer của sản phẩm.</summary>
    private sealed class Peer : IAsyncDisposable
    {
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly SemaphoreSlim _writeLock = new(1, 1);

        private Peer(TcpClient client)
        {
            _client = client;
            _client.NoDelay = true;
            _stream = client.GetStream();
        }

        public static async Task<Peer> ConnectAsync(int port)
        {
            var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port);
            return new Peer(client);
        }

        public async Task SendHandshakeAsync(string clientId, string? authTag = null)
        {
            long timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var payload = new HandshakePayload
            {
                ClientId = clientId,
                Hostname = "TEST-PC",
                OsDescription = "Test",
                Username = "tester",
                IpAddress = string.Empty,
                IsSimulated = true,
                TimestampUnixMs = timestamp,
                AuthTag = authTag ?? PacketAuthHelper.ComputeTag(
                    NegaRuntimeConfig.Current.ClusterKey,
                    clientId,
                    "TEST-PC",
                    timestamp.ToString())
            };

            await SendJsonAsync(PacketType.Handshake, payload);
        }

        public Task SendPongAsync(long sentAtUnixMs)
        {
            return SendJsonAsync(PacketType.PingPong, new PingPongPayload
            {
                IsPong = true,
                SentAtUnixMs = sentAtUnixMs
            });
        }

        public async Task SendJsonAsync<T>(PacketType type, T payload)
        {
            PacketEnvelope envelope = PacketEnvelope.FromJson(type, payload);
            await SendRawAsync(envelope.Type, envelope.Payload);
        }

        public async Task SendRawAsync(PacketType type, byte[] payload)
        {
            await PacketFramer.WritePacketAsync(_stream, type, payload, _writeLock);
        }

        public async Task<PacketEnvelope?> ReadUntilTypeAsync(PacketType type, TimeSpan timeout)
        {
            using var cts = new CancellationTokenSource(timeout);
            try
            {
                while (true)
                {
                    PacketEnvelope? packet = await PacketFramer.ReadPacketAsync(_stream, cts.Token);
                    if (packet is null || packet.Type == type)
                    {
                        return packet;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return null;
            }
        }

        /// <summary>Đọc tới khi đối phương đóng kết nối; trả false nếu quá hạn.</summary>
        public async Task<bool> WaitForCloseAsync(TimeSpan timeout)
        {
            using var cts = new CancellationTokenSource(timeout);
            try
            {
                while (true)
                {
                    PacketEnvelope? packet = await PacketFramer.ReadPacketAsync(_stream, cts.Token);
                    if (packet is null)
                    {
                        return true;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (IOException)
            {
                return true;
            }
            catch (SocketException)
            {
                return true;
            }
        }

        public ValueTask DisposeAsync()
        {
            _stream.Dispose();
            _client.Dispose();
            _writeLock.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

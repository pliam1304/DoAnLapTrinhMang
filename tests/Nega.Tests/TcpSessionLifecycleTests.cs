using System.Buffers.Binary;
using System.Diagnostics;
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
                (_, _, _) => Task.CompletedTask,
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

    [Fact]
    public async Task HandshakeDeadline_SilentConnection_ClosesAndReleasesSlot()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(
            registry, telemetry, maxConnections: 1, handshakeTimeoutMs: 400);
        try
        {
            await using Peer silent = await Peer.ConnectAsync(port);
            Assert.True(
                await silent.WaitForCloseAsync(WaitTimeout),
                "Server không đóng kết nối im lặng khi hết hạn handshake");

            // Trần 1: kết nối mới chỉ vào được nếu slot của phiên hết hạn đã được trả.
            await using Peer next = await Peer.ConnectAsync(port);
            await next.SendHandshakeAsync("deadline-01");
            await WaitUntilAsync(
                () => registry.GetById("deadline-01")?.IsTcpConnected == true,
                "slot chưa được trả sau khi hết hạn handshake");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task HandshakeDeadline_PartialHeader_ClosesSession()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry, handshakeTimeoutMs: 400);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendRawBytesAsync(new[]
            {
                ProtocolConstants.MagicHigh, ProtocolConstants.MagicLow, (byte)PacketType.Handshake
            });

            Assert.True(
                await peer.WaitForCloseAsync(WaitTimeout),
                "Server không đóng phiên khi header gửi dở quá hạn handshake");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task HandshakeDeadline_PartialPayload_ClosesSession()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry, handshakeTimeoutMs: 400);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            // Header khai báo 64 byte payload nhưng chỉ gửi 10 byte rồi im.
            await peer.SendPartialFrameAsync(PacketType.Handshake, declaredLength: 64, payloadBytesToSend: 10);

            Assert.True(
                await peer.WaitForCloseAsync(WaitTimeout),
                "Server không đóng phiên khi payload gửi dở quá hạn handshake");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task HandshakeDeadline_TrickledBytes_DoNotExtendDeadline()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        const int timeoutMs = 500;
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry, handshakeTimeoutMs: timeoutMs);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);

            // Header hợp lệ khai báo 4096 byte payload: parser đang chờ payload, nên byte đến sau
            // không thể gây lỗi framing — chỉ hạn handshake mới đóng được phiên.
            await peer.SendPartialFrameAsync(PacketType.Handshake, declaredLength: 4096, payloadBytesToSend: 0);
            var elapsed = Stopwatch.StartNew();

            using var trickleStop = new CancellationTokenSource();
            Task trickle = Task.Run(async () =>
            {
                try
                {
                    for (int i = 0; i < 30 && !trickleStop.IsCancellationRequested; i++)
                    {
                        await peer.SendRawBytesAsync(new byte[] { 0x00 });
                        await Task.Delay(100, trickleStop.Token);
                    }
                }
                catch
                {
                    // Socket đã bị server đóng hoặc hết việc; đây là kết quả mong đợi.
                }
            });

            try
            {
                Assert.True(
                    await peer.WaitForCloseAsync(WaitTimeout),
                    "Server không đóng phiên khi hạn handshake hết dù byte vẫn đến");

                long elapsedMs = elapsed.ElapsedMilliseconds;
                Assert.True(
                    elapsedMs < 2000,
                    $"Hạn handshake bị kéo dài bởi byte đến sau: đóng sau {elapsedMs} ms (hạn {timeoutMs} ms)");
            }
            finally
            {
                // Dọn task gửi kể cả khi assertion fail, để không còn ghi vào peer đã dispose.
                trickleStop.Cancel();
                await trickle;
            }
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task HandshakeDeadline_SuccessfulHandshake_OutlivesDeadline()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        const int timeoutMs = 400;
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry, handshakeTimeoutMs: timeoutMs);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("alive-01");
            await WaitUntilAsync(
                () => registry.GetById("alive-01")?.IsTcpConnected == true,
                "phiên chưa đăng ký");

            // Chờ dài hơn hạn: đây chính là phép thử, không phải chờ đồng bộ hoá.
            await Task.Delay(timeoutMs * 3);

            await peer.SendPongAsync(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 4242);
            await WaitUntilAsync(
                () => registry.GetById("alive-01")?.PingMs >= 4242,
                "phiên hợp lệ bị cắt sau khi hết hạn handshake");
            Assert.True(registry.GetById("alive-01")!.IsTcpConnected);
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task ConnectionLimit_RejectsNewConnectionAndKeepsExistingSession()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry, maxConnections: 1);
        try
        {
            await using Peer first = await Peer.ConnectAsync(port);
            await first.SendHandshakeAsync("limit-01");
            await WaitUntilAsync(
                () => registry.GetById("limit-01")?.IsTcpConnected == true,
                "phiên đầu chưa đăng ký");

            await using Peer extra = await Peer.ConnectAsync(port);
            Assert.True(
                await extra.WaitForCloseAsync(WaitTimeout),
                "Server không đóng kết nối vượt trần");

            // Phiên đang chạy không bị ảnh hưởng bởi kết nối bị từ chối.
            await first.SendPongAsync(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 4242);
            await WaitUntilAsync(
                () => registry.GetById("limit-01")?.PingMs >= 4242,
                "phiên hiện có bị ảnh hưởng khi kết nối mới vượt trần");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task ConnectionLimit_SlotReclaimedAfterEof()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry, maxConnections: 1);
        try
        {
            await using (Peer first = await Peer.ConnectAsync(port))
            {
                await first.SendHandshakeAsync("slot-01");
                await WaitUntilAsync(
                    () => registry.GetById("slot-01")?.IsTcpConnected == true,
                    "phiên đầu chưa đăng ký");
            }

            // Cờ ngắt được đặt sau khi slot đã trả trong OnSessionClosed, nên đây là barrier đúng.
            await WaitUntilAsync(
                () => registry.GetById("slot-01")?.IsTcpConnected == false,
                "phiên đầu chưa đóng sau EOF");

            await using Peer next = await Peer.ConnectAsync(port);
            await next.SendHandshakeAsync("slot-02");
            await WaitUntilAsync(
                () => registry.GetById("slot-02")?.IsTcpConnected == true,
                "slot chưa được trả sau EOF");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task ConnectionLimit_SlotReclaimedAfterProtocolError()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry, maxConnections: 1);
        try
        {
            await using (Peer bad = await Peer.ConnectAsync(port))
            {
                await bad.SendHandshakeAsync("err-01");
                await WaitUntilAsync(
                    () => registry.GetById("err-01")?.IsTcpConnected == true,
                    "phiên chưa đăng ký");

                // Khung sai magic: vòng đọc kết thúc bằng InvalidDataException, không phải EOF.
                await bad.SendRawBytesAsync(new byte[ProtocolConstants.HeaderSize]);
                await WaitUntilAsync(
                    () => registry.GetById("err-01")?.IsTcpConnected == false,
                    "phiên lỗi giao thức chưa được đánh dấu ngắt");
            }

            await using Peer next = await Peer.ConnectAsync(port);
            await next.SendHandshakeAsync("err-02");
            await WaitUntilAsync(
                () => registry.GetById("err-02")?.IsTcpConnected == true,
                "slot chưa được trả sau lỗi giao thức");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Replacement_StillWorksUnderShortHandshakeDeadline()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(
            registry, telemetry, maxConnections: 4, handshakeTimeoutMs: 1500);
        try
        {
            await using Peer first = await Peer.ConnectAsync(port);
            await first.SendHandshakeAsync("repl-01");
            await WaitUntilAsync(
                () => registry.GetById("repl-01")?.IsTcpConnected == true,
                "phiên đầu chưa đăng ký");

            await using Peer second = await Peer.ConnectAsync(port);
            await second.SendHandshakeAsync("repl-01");

            Assert.True(
                await first.WaitForCloseAsync(WaitTimeout),
                "Server không đóng phiên cũ khi thay phiên dưới hạn handshake ngắn");

            await second.SendPongAsync(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 4242);
            await WaitUntilAsync(
                () => registry.GetById("repl-01")?.PingMs >= 4242,
                "phiên mới không hoạt động sau khi thay phiên");
            Assert.True(registry.GetById("repl-01")!.IsTcpConnected);
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task HandshakeDeadline_DuringReplacementWait_EndsTaskAndReclaimsSlot()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        const int timeoutMs = 600;
        (TcpControlServer server, int port) = await StartServerAsync(
            registry, telemetry, maxConnections: 2, handshakeTimeoutMs: timeoutMs);
        try
        {
            await using Peer first = await Peer.ConnectAsync(port);
            await first.SendHandshakeAsync("cb-01");
            await WaitUntilAsync(
                () => registry.GetById("cb-01")?.IsTcpConnected == true,
                "phiên đầu chưa đăng ký");

            // Seam: giữ callback đăng ký đúng tại chỗ chờ phiên cũ và báo hiệu đã vào chờ.
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            server.ReplacementWaitOverride = _ =>
            {
                entered.TrySetResult();
                return new TaskCompletionSource().Task; // không bao giờ xong: chỉ token mới kết thúc được
            };

            await using Peer second = await Peer.ConnectAsync(port);
            await second.SendHandshakeAsync("cb-01");

            // Barrier: callback đang chờ thật, không dựa vào sleep.
            await entered.Task.WaitAsync(WaitTimeout);

            Assert.True(
                await second.WaitForCloseAsync(WaitTimeout),
                "phiên mới không đóng khi hết hạn lúc callback đang chờ thay phiên");

            // Không ghost: phiên hết hạn phải được gỡ khỏi registry/phiên hiện hành.
            await WaitUntilAsync(
                () => registry.GetById("cb-01")?.IsTcpConnected == false,
                "registry còn giữ phiên đã hết hạn trong lúc chờ thay phiên");

            server.ReplacementWaitOverride = null;

            // Trần 2: nếu slot của phiên hết hạn chưa được trả, kết nối thứ hai sẽ bị từ chối.
            await using Peer third = await Peer.ConnectAsync(port);
            await third.SendHandshakeAsync("cb-02");
            await WaitUntilAsync(
                () => registry.GetById("cb-02")?.IsTcpConnected == true,
                "slot thứ nhất chưa được trả");

            await using Peer fourth = await Peer.ConnectAsync(port);
            await fourth.SendHandshakeAsync("cb-03");
            await WaitUntilAsync(
                () => registry.GetById("cb-03")?.IsTcpConnected == true,
                "slot thứ hai chưa được trả");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task ServerStop_DuringReplacementWait_CompletesWithoutHanging()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        // Hạn dài để chỉ lệnh dừng mới giải phóng được callback đang chờ.
        (TcpControlServer server, int port) = await StartServerAsync(
            registry, telemetry, maxConnections: 4, handshakeTimeoutMs: 30000);
        bool stopped = false;
        try
        {
            await using Peer first = await Peer.ConnectAsync(port);
            await first.SendHandshakeAsync("stop-01");
            await WaitUntilAsync(
                () => registry.GetById("stop-01")?.IsTcpConnected == true,
                "phiên đầu chưa đăng ký");

            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            server.ReplacementWaitOverride = _ =>
            {
                entered.TrySetResult();
                return new TaskCompletionSource().Task;
            };

            await using Peer second = await Peer.ConnectAsync(port);
            await second.SendHandshakeAsync("stop-01");
            await entered.Task.WaitAsync(WaitTimeout);

            await StopServerAsync(server);
            stopped = true;

            Assert.True(
                await second.WaitForCloseAsync(WaitTimeout),
                "phiên đang chờ không đóng khi dừng server");
        }
        finally
        {
            if (!stopped)
            {
                await StopServerAsync(server);
            }
        }
    }

    [Fact]
    public async Task Send_LockWaitTimesOut_ReturnsFalseAndKeepsSessionOpen()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry, sendTimeoutMs: 200);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("send-01");
            await WaitUntilAsync(
                () => registry.GetById("send-01")?.IsTcpConnected == true,
                "phiên chưa đăng ký");

            ClientSession session = server.SessionForTest("send-01")!;
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            // Giữ write lock và bỏ qua token, mô phỏng write bị treo ở tầng OS.
            session.WriteOverride = (_, _) =>
            {
                entered.TrySetResult();
                return hold.Task;
            };

            PacketEnvelope packet = PacketEnvelope.FromJson(
                PacketType.PingPong, new PingPongPayload { IsPong = false });
            Task<bool> holder = session.SendPacketAsync(packet);
            await entered.Task.WaitAsync(WaitTimeout);

            // Lần gửi thứ hai chỉ chờ lock rồi hết hạn: chưa ghi byte nào nên không được đóng phiên.
            Assert.False(await session.SendPacketAsync(packet));

            hold.TrySetResult();
            Assert.True(await holder.WaitAsync(WaitTimeout));

            session.WriteOverride = null;
            Assert.True(
                await session.SendPacketAsync(packet),
                "phiên bị đóng oan sau khi hết hạn chờ write lock");
            Assert.True(registry.GetById("send-01")!.IsTcpConnected);
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Send_WriteTimeout_ClosesSession()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry, sendTimeoutMs: 200);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("send-02");
            await WaitUntilAsync(
                () => registry.GetById("send-02")?.IsTcpConnected == true,
                "phiên chưa đăng ký");

            ClientSession session = server.SessionForTest("send-02")!;
            // Ghi không bao giờ xong và tôn trọng token: hết hạn là huỷ giữa lúc ghi.
            session.WriteOverride = (_, ct) => Task.Delay(Timeout.Infinite, ct);

            PacketEnvelope packet = PacketEnvelope.FromJson(
                PacketType.PingPong, new PingPongPayload { IsPong = false });
            Assert.False(await session.SendPacketAsync(packet));

            // Chỉ chờ 1 s: nhịp ping 5 s cũng đóng phiên khi gửi lỗi, nên chờ lâu sẽ pass vì lý do sai.
            Assert.True(
                await peer.WaitForCloseAsync(TimeSpan.FromSeconds(1)),
                "phiên không đóng ngay sau khi ghi quá hạn (khung có thể dở dang)");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Send_WriteError_ClosesSessionAndStopsReuse()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("send-03");
            await WaitUntilAsync(
                () => registry.GetById("send-03")?.IsTcpConnected == true,
                "phiên chưa đăng ký");

            ClientSession session = server.SessionForTest("send-03")!;
            int writes = 0;
            session.WriteOverride = (_, _) =>
            {
                Interlocked.Increment(ref writes);
                throw new IOException("ghi lỗi");
            };

            PacketEnvelope packet = PacketEnvelope.FromJson(
                PacketType.PingPong, new PingPongPayload { IsPong = false });
            Assert.False(await session.SendPacketAsync(packet));
            // Như trên: phải đóng ngay, không đợi nhịp ping 5 s đóng hộ.
            Assert.True(
                await peer.WaitForCloseAsync(TimeSpan.FromSeconds(1)),
                "phiên không đóng ngay sau lỗi ghi");

            // Lần sau phải trả false ngay, không chạm lại bước ghi trên stream mất đồng bộ.
            Assert.False(await session.SendPacketAsync(packet));
            Assert.Equal(1, Volatile.Read(ref writes));
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Send_CallerCancelledWhileWaitingLock_ReturnsFalseWithoutClosing()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry, sendTimeoutMs: 5000);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("send-04");
            await WaitUntilAsync(
                () => registry.GetById("send-04")?.IsTcpConnected == true,
                "phiên chưa đăng ký");

            ClientSession session = server.SessionForTest("send-04")!;
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            session.WriteOverride = (_, _) =>
            {
                entered.TrySetResult();
                return hold.Task;
            };

            PacketEnvelope packet = PacketEnvelope.FromJson(
                PacketType.PingPong, new PingPongPayload { IsPong = false });
            Task<bool> holder = session.SendPacketAsync(packet);
            await entered.Task.WaitAsync(WaitTimeout);

            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Assert.False(await session.SendPacketAsync(packet, cancelled.Token));

            hold.TrySetResult();
            Assert.True(await holder.WaitAsync(WaitTimeout));

            session.WriteOverride = null;
            Assert.True(
                await session.SendPacketAsync(packet),
                "phiên bị đóng oan khi caller huỷ trước khi ghi");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Send_SessionClosedWhileWaitingLock_ReturnsFalsePromptly()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        // Hạn gửi dài để phép thử là "vòng đời phiên huỷ", không phải hạn gửi.
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry, sendTimeoutMs: 5000);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("send-05");
            await WaitUntilAsync(
                () => registry.GetById("send-05")?.IsTcpConnected == true,
                "phiên chưa đăng ký");

            ClientSession session = server.SessionForTest("send-05")!;
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            session.WriteOverride = (_, _) =>
            {
                entered.TrySetResult();
                return hold.Task;
            };

            PacketEnvelope packet = PacketEnvelope.FromJson(
                PacketType.PingPong, new PingPongPayload { IsPong = false });
            Task<bool> holder = session.SendPacketAsync(packet);
            await entered.Task.WaitAsync(WaitTimeout);

            Task<bool> waiter = session.SendPacketAsync(packet);
            session.Close();

            Assert.False(await waiter.WaitAsync(TimeSpan.FromSeconds(2)));

            hold.TrySetResult();
            await holder.WaitAsync(WaitTimeout);
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Dispatch_SlowPeersDoNotBlockHealthyPeer()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(
            registry, telemetry, sendTimeoutMs: 5000, dispatchConcurrency: 4);
        var slowPeers = new List<Peer>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            string[] slowIds = { "block-01", "block-02", "block-03" };
            foreach (string id in slowIds)
            {
                Peer slowPeer = await Peer.ConnectAsync(port);
                slowPeers.Add(slowPeer);
                await slowPeer.SendHandshakeAsync(id);
                await WaitUntilAsync(
                    () => registry.GetById(id)?.IsTcpConnected == true,
                    $"{id} chưa đăng ký");
            }

            await using Peer healthy = await Peer.ConnectAsync(port);
            await healthy.SendHandshakeAsync("healthy-01");
            await WaitUntilAsync(
                () => registry.GetById("healthy-01")?.IsTcpConnected == true,
                "phiên khỏe chưa đăng ký");

            int entered = 0;
            foreach (string id in slowIds)
            {
                // Chỉ chặn gói lệnh: ping định kỳ vẫn đi qua, nếu không ping sẽ vô tình làm tăng bộ đếm.
                server.SessionForTest(id)!.WriteOverride = (envelope, _) =>
                {
                    if (envelope.Type != PacketType.CmdLockInput)
                    {
                        return Task.CompletedTask;
                    }

                    Interlocked.Increment(ref entered);
                    return release.Task;
                };
            }

            Task<int> dispatch = server.SendLockInputCommandAsync("ALL", true);

            // Ba peer chậm phải cùng vào vùng ghi: dispatch chạy song song, không tuần tự.
            await WaitUntilAsync(
                () => Volatile.Read(ref entered) == slowIds.Length,
                "dispatch không chạy song song: peer chậm chặn các peer còn lại");

            // Peer khỏe nhận được trong khi các peer chậm vẫn đang giữ write lock.
            Assert.NotNull(await healthy.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout));

            release.TrySetResult();
            Assert.Equal(4, await dispatch.WaitAsync(WaitTimeout));
        }
        finally
        {
            release.TrySetResult();
            foreach (Peer slowPeer in slowPeers)
            {
                await slowPeer.DisposeAsync();
            }
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Dispatch_OnePeerWriteError_DoesNotCancelOthers()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        try
        {
            await using Peer badPeer = await Peer.ConnectAsync(port);
            await badPeer.SendHandshakeAsync("bad-01");
            await WaitUntilAsync(
                () => registry.GetById("bad-01")?.IsTcpConnected == true,
                "phiên lỗi chưa đăng ký");

            await using Peer goodPeer = await Peer.ConnectAsync(port);
            await goodPeer.SendHandshakeAsync("good-01");
            await WaitUntilAsync(
                () => registry.GetById("good-01")?.IsTcpConnected == true,
                "phiên khỏe chưa đăng ký");

            server.SessionForTest("bad-01")!.WriteOverride = (_, _) => throw new IOException("ghi lỗi");

            Task<int> dispatch = server.SendLockInputCommandAsync("ALL", true);
            Assert.NotNull(await goodPeer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout));
            Assert.Equal(1, await dispatch.WaitAsync(WaitTimeout));

            await WaitUntilAsync(
                () => registry.GetById("bad-01")?.IsTcpConnected == false,
                "phiên ghi lỗi chưa được đóng ngay",
                TimeSpan.FromSeconds(1));
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Dispatch_AfterServerStop_ReturnsZeroWithoutHanging()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(registry, telemetry);
        await using Peer peer = await Peer.ConnectAsync(port);
        await peer.SendHandshakeAsync("stop-dispatch");
        await WaitUntilAsync(
            () => registry.GetById("stop-dispatch")?.IsTcpConnected == true,
            "phiên chưa đăng ký");

        await StopServerAsync(server);

        Assert.Equal(
            0,
            await server.SendLockInputCommandAsync("ALL", true).WaitAsync(WaitTimeout));
    }

    /// <summary>
    /// R1 (WB-05R): số target lớn hơn trần mỗi đợt. Giữ writer bằng signal, đếm active/max để chứng minh
    /// cổng không bị vượt và target đang chờ chỉ vào vùng ghi sau khi có slot được nhả.
    /// </summary>
    [Fact]
    public async Task Dispatch_TargetsExceedConcurrency_NeverExceedsLimit()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        // Trần 2 cho 5 target: 3 target phải chờ cổng, không được vào vùng ghi sớm.
        (TcpControlServer server, int port) = await StartServerAsync(
            registry, telemetry, sendTimeoutMs: 5000, dispatchConcurrency: 2);

        string[] ids = { "cap-01", "cap-02", "cap-03", "cap-04", "cap-05" };
        var peers = new List<Peer>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int active = 0;
        int entered = 0;
        int maxActive = 0;
        try
        {
            foreach (string id in ids)
            {
                Peer peer = await Peer.ConnectAsync(port);
                peers.Add(peer);
                await peer.SendHandshakeAsync(id);
                await WaitUntilAsync(
                    () => registry.GetById(id)?.IsTcpConnected == true,
                    $"{id} chưa đăng ký");
            }

            foreach (string id in ids)
            {
                server.SessionForTest(id)!.WriteOverride = async (envelope, _) =>
                {
                    if (envelope.Type != PacketType.CmdLockInput)
                    {
                        return; // chỉ giữ lệnh điều khiển; ping định kỳ không được chạm bộ đếm
                    }

                    Interlocked.Increment(ref entered);
                    TrackMax(ref maxActive, Interlocked.Increment(ref active));

                    // Cố ý bỏ qua token: mô phỏng write kẹt ở tầng OS, chỉ release mới kết thúc.
                    // Vì vậy finally của test phải luôn set release, kể cả khi assertion fail.
                    try
                    {
                        await release.Task;
                    }
                    finally
                    {
                        Interlocked.Decrement(ref active);
                    }
                };
            }

            Task<int> dispatch = server.SendLockInputCommandAsync("ALL", true);

            // Chờ tới khi có writer vào vùng ghi. Dùng ">=" chứ không "==": nếu cổng bị bỏ thì active
            // nhảy thẳng 0→5 và phép chờ "== 2" sẽ hết giờ, che mất lỗi thật là vượt trần.
            await WaitUntilAsync(
                () => Volatile.Read(ref active) >= 2,
                "không có writer nào vào vùng ghi");

            int peak = Volatile.Read(ref maxActive);
            Assert.True(
                peak == 2,
                $"đỉnh writer đồng thời là {peak} nhưng trần mỗi đợt là 2 — trần bị vượt");

            // Hai slot đang bị giữ bởi hai writer chưa release: target thứ ba không được vào vùng ghi.
            int enteredNow = Volatile.Read(ref entered);
            Assert.True(
                enteredNow == 2,
                $"đã có {enteredNow} writer vào vùng ghi khi cổng còn đầy — trần bị vượt");

            // Cửa sổ âm: bỏ cổng thì 3 target còn lại vào ngay và bộ đếm vượt 2 trong vài ms.
            Assert.False(
                await WaitForConditionAsync(
                    () => Volatile.Read(ref entered) > 2,
                    TimeSpan.FromMilliseconds(150)),
                "target đang chờ đã vào vùng ghi khi cổng còn đầy — trần bị vượt");

            release.TrySetResult();

            Assert.Equal(5, await WithTimeoutAsync(dispatch, "đợt gửi không hoàn tất sau khi release"));
            Assert.Equal(2, Volatile.Read(ref maxActive));
            Assert.Equal(0, Volatile.Read(ref active));
        }
        finally
        {
            release.TrySetResult();
            foreach (Peer peer in peers)
            {
                await peer.DisposeAsync();
            }

            await StopServerAsync(server);
        }
    }

    /// <summary>
    /// R2 (WB-05R): Stop khi đang có writer ghi và target chờ cổng. Writer hợp tác token, hạn gửi để dài
    /// nên nguyên nhân duy nhất là Stop. Đợt gửi phải kết thúc và không ghi được frame nào.
    /// </summary>
    [Fact]
    public async Task Dispatch_ServerStopWhileWriting_CancelsWaitingTargetsWithoutWriting()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(
            registry, telemetry, sendTimeoutMs: 30_000, dispatchConcurrency: 1);

        string[] ids = { "stopw-01", "stopw-02", "stopw-03" };
        var peers = new List<Peer>();
        int active = 0;
        int completed = 0;
        bool stopped = false;
        try
        {
            foreach (string id in ids)
            {
                Peer peer = await Peer.ConnectAsync(port);
                peers.Add(peer);
                await peer.SendHandshakeAsync(id);
                await WaitUntilAsync(
                    () => registry.GetById(id)?.IsTcpConnected == true,
                    $"{id} chưa đăng ký");
            }

            foreach (string id in ids)
            {
                server.SessionForTest(id)!.WriteOverride = async (envelope, ct) =>
                {
                    if (envelope.Type != PacketType.CmdLockInput)
                    {
                        return;
                    }

                    Interlocked.Increment(ref active);
                    try
                    {
                        // Hợp tác huỷ: Stop huỷ token vòng đời phiên nên write kết thúc, không nhờ timeout.
                        await Task.Delay(Timeout.Infinite, ct);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref active);
                    }

                    Interlocked.Increment(ref completed); // chỉ tới đây nếu ghi xong thật
                };
            }

            Task<int> dispatch = server.SendLockInputCommandAsync("ALL", true);
            await WaitUntilAsync(() => Volatile.Read(ref active) == 1, "writer chưa vào vùng ghi");

            await StopServerAsync(server);
            stopped = true;

            Assert.Equal(0, await WithTimeoutAsync(dispatch, "đợt gửi không kết thúc sau khi Stop — task còn chờ"));
            Assert.Equal(0, Volatile.Read(ref active));
            Assert.Equal(0, Volatile.Read(ref completed));
            foreach (string id in ids)
            {
                Assert.False(registry.GetById(id)!.IsTcpConnected, $"{id} vẫn còn kết nối sau Stop");
            }
        }
        finally
        {
            if (!stopped)
            {
                await StopServerAsync(server);
            }

            foreach (Peer peer in peers)
            {
                await peer.DisposeAsync();
            }
        }
    }

    /// <summary>
    /// R2 (WB-05R): caller huỷ khi đang có writer ghi và target chờ cổng. Target chờ bị huỷ ở cổng
    /// nên không chạm bước ghi và **không** bị đóng; writer đã vào vùng ghi thì phải đóng.
    /// </summary>
    [Fact]
    public async Task Dispatch_CallerCancelWhileWriting_StopsWaitingTargetsAndKeepsThemOpen()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(
            registry, telemetry, sendTimeoutMs: 30_000, dispatchConcurrency: 1);

        string[] ids = { "ccw-01", "ccw-02", "ccw-03" };
        var peers = new List<Peer>();
        using var caller = new CancellationTokenSource();
        int active = 0;
        int entered = 0;
        int completed = 0;
        string? writerId = null;
        try
        {
            foreach (string id in ids)
            {
                Peer peer = await Peer.ConnectAsync(port);
                peers.Add(peer);
                await peer.SendHandshakeAsync(id);
                await WaitUntilAsync(
                    () => registry.GetById(id)?.IsTcpConnected == true,
                    $"{id} chưa đăng ký");
            }

            foreach (string id in ids)
            {
                string captured = id;
                server.SessionForTest(id)!.WriteOverride = async (envelope, ct) =>
                {
                    if (envelope.Type != PacketType.CmdLockInput)
                    {
                        return;
                    }

                    Interlocked.Exchange(ref writerId, captured);
                    Interlocked.Increment(ref entered);
                    Interlocked.Increment(ref active);
                    try
                    {
                        await Task.Delay(Timeout.Infinite, ct);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref active);
                    }

                    Interlocked.Increment(ref completed);
                };
            }

            Task<int> dispatch = server.SendLockInputCommandAsync("ALL", true, ct: caller.Token);
            await WaitUntilAsync(() => Volatile.Read(ref active) == 1, "writer chưa vào vùng ghi");

            // Huỷ đúng lúc writer đang ghi và 2 target còn lại đang chờ cổng.
            caller.Cancel();

            Assert.Equal(0, await WithTimeoutAsync(dispatch, "đợt gửi không kết thúc sau khi caller huỷ"));
            Assert.Equal(0, Volatile.Read(ref active));
            Assert.Equal(0, Volatile.Read(ref completed));

            // Trần 1 nên chỉ writer đầu vào được; hai target chờ bị huỷ ngay ở cổng.
            Assert.Equal(1, Volatile.Read(ref entered));

            string writer = writerId!;
            await WaitUntilAsync(
                () => registry.GetById(writer)?.IsTcpConnected == false,
                "phiên đang ghi chưa đóng sau khi caller huỷ giữa lúc ghi",
                TimeSpan.FromSeconds(1));
            foreach (string id in ids)
            {
                if (id == writer)
                {
                    continue;
                }

                Assert.True(
                    registry.GetById(id)!.IsTcpConnected,
                    $"{id} bị đóng oan dù chưa ghi byte nào");
            }
        }
        finally
        {
            caller.Cancel();
            foreach (Peer peer in peers)
            {
                await peer.DisposeAsync();
            }

            await StopServerAsync(server);
        }
    }

    /// <summary>
    /// R2 (WB-05R): caller huỷ **giữa lúc ghi** (không phải hết hạn gửi) cũng phải đóng phiên,
    /// vì khung có thể dở dang. Hạn gửi để dài để nguyên nhân duy nhất là token của caller.
    /// </summary>
    [Fact]
    public async Task Send_CallerCancelledDuringWrite_ClosesSession()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        (TcpControlServer server, int port) = await StartServerAsync(
            registry, telemetry, sendTimeoutMs: 30_000);
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("send-06");
            await WaitUntilAsync(
                () => registry.GetById("send-06")?.IsTcpConnected == true,
                "phiên chưa đăng ký");

            ClientSession session = server.SessionForTest("send-06")!;
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            session.WriteOverride = async (_, ct) =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            };

            using var caller = new CancellationTokenSource();
            PacketEnvelope packet = PacketEnvelope.FromJson(
                PacketType.PingPong, new PingPongPayload { IsPong = false });
            Task<bool> send = session.SendPacketAsync(packet, caller.Token);
            await entered.Task.WaitAsync(WaitTimeout);

            caller.Cancel();
            Assert.False(await send.WaitAsync(WaitTimeout));

            // Đã vào vùng ghi nên phải đóng ngay, không đợi nhịp ping 5 s đóng hộ.
            Assert.True(
                await peer.WaitForCloseAsync(TimeSpan.FromSeconds(1)),
                "phiên không đóng khi caller huỷ giữa lúc ghi");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public void ServerOptions_RejectInvalidLimits()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => new TcpControlServer(registry, telemetry, 0, IPAddress.Loopback, maxConnections: 0));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new TcpControlServer(registry, telemetry, 0, IPAddress.Loopback, handshakeTimeoutMs: 0));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new TcpControlServer(registry, telemetry, 0, IPAddress.Loopback, sendTimeoutMs: 0));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new TcpControlServer(registry, telemetry, 0, IPAddress.Loopback, dispatchConcurrency: 0));
    }

    [Fact]
    public async Task ClosedBeforeRun_SessionTaskCompletesAndReportsClosed()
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
                (_, _, _) => Task.CompletedTask,
                s => closed.TrySetResult(s));

            // Đóng trước khi Run: GetStream() sẽ ném, nhưng phiên vẫn phải dọn và báo đóng
            // để server thu hồi slot, không treo task.
            session.Close();

            await session.RunSessionAsync(CancellationToken.None).WaitAsync(WaitTimeout);
            Assert.Same(session, await closed.Task.WaitAsync(WaitTimeout));
            Assert.True(
                await peer.WaitForCloseAsync(WaitTimeout),
                "socket không đóng khi phiên bị đóng trước Run");
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void ClientSessionOptions_RejectInvalidTimeout()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        using var tcpClient = new TcpClient();

        // Gọi trực tiếp ClientSession, không qua server: validate phải nằm ở chính constructor này.
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClientSession(
            tcpClient,
            registry,
            telemetry,
            (_, _, _) => Task.CompletedTask,
            _ => { },
            handshakeTimeoutMs: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ClientSession(
            tcpClient,
            registry,
            telemetry,
            (_, _, _) => Task.CompletedTask,
            _ => { },
            sendTimeoutMs: 0));
    }

    private static async Task<(TcpControlServer Server, int Port)> StartServerAsync(
        WorkstationRegistry registry,
        TelemetryService telemetry,
        int maxConnections = ProtocolConstants.MaxConcurrentTcpConnections,
        int handshakeTimeoutMs = ProtocolConstants.TcpHandshakeTimeoutMs,
        int sendTimeoutMs = ProtocolConstants.TcpSendTimeoutMs,
        int dispatchConcurrency = ProtocolConstants.MaxDispatchConcurrency)
    {
        // Cổng 0: server giữ cổng OS cấp suốt thời gian test, không có khoảng trống như probe-rồi-đóng.
        var server = new TcpControlServer(
            registry,
            telemetry,
            0,
            IPAddress.Loopback,
            maxConnections,
            handshakeTimeoutMs,
            sendTimeoutMs,
            dispatchConcurrency);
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

    private static async Task WaitUntilAsync(Func<bool> condition, string because, TimeSpan? timeout = null)
    {
        DateTime deadline = DateTime.UtcNow + (timeout ?? WaitTimeout);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Hết thời gian chờ: {because}");
            }

            await Task.Delay(10);
        }
    }

    /// <summary>
    /// Chờ có điều kiện trong hạn, trả false nếu hết hạn. Dùng cho phép thử "điều này **không** xảy ra":
    /// ví dụ chứng minh target đang chờ không lọt vào vùng ghi khi cổng còn đầy.
    /// </summary>
    private static async Task<bool> WaitForConditionAsync(Func<bool> condition, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                return false;
            }

            await Task.Delay(10);
        }

        return true;
    }

    /// <summary>Ghi lại giá trị lớn nhất từng thấy bằng CAS, không dùng lock.</summary>
    private static void TrackMax(ref int target, int value)
    {
        int seen;
        while (value > (seen = Volatile.Read(ref target)))
        {
            if (Interlocked.CompareExchange(ref target, value, seen) == seen)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Chờ task có hạn và đổi `TimeoutException` trần thành thông điệp kiểm thử rõ ràng —
    /// nếu không, một đợt gửi bị treo chỉ báo "The operation has timed out" và không nói được vì sao.
    /// </summary>
    private static async Task<T> WithTimeoutAsync<T>(Task<T> task, string because, TimeSpan? timeout = null)
    {
        try
        {
            return await task.WaitAsync(timeout ?? WaitTimeout);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"Hết thời gian chờ: {because}");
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

        /// <summary>Ghi byte thô không đóng khung — dùng để giả lập header/payload gửi dở.</summary>
        public async Task SendRawBytesAsync(byte[] bytes)
        {
            await _writeLock.WaitAsync();
            try
            {
                await _stream.WriteAsync(bytes);
                await _stream.FlushAsync();
            }
            finally
            {
                _writeLock.Release();
            }
        }

        /// <summary>Gửi trọn header khai báo <paramref name="declaredLength"/> nhưng chỉ một phần payload.</summary>
        public Task SendPartialFrameAsync(PacketType type, int declaredLength, int payloadBytesToSend)
        {
            byte[] buffer = new byte[ProtocolConstants.HeaderSize + payloadBytesToSend];
            buffer[0] = ProtocolConstants.MagicHigh;
            buffer[1] = ProtocolConstants.MagicLow;
            buffer[2] = (byte)type;
            BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(3, 4), declaredLength);
            return SendRawBytesAsync(buffer);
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
            catch (IOException) when (cts.IsCancellationRequested)
            {
                return null; // huỷ do hết giờ đọc, không phải đối phương đóng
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
            catch (IOException) when (cts.IsCancellationRequested)
            {
                // NetworkStream có thể bọc huỷ thành IOException; đây là hết giờ, không phải đóng.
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

using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Server.State;
using QuanLyPhongMay.Server.TcpServer;
using static QuanLyPhongMay.Tests.TcpTestHarness;

namespace QuanLyPhongMay.Tests;

/// <summary>
/// OC-03 / P2c1: heartbeat phía Server. Mỗi phiên chỉ có một probe PING đang chờ; PONG phải mang
/// đúng token SentAtUnixMs của probe đó. Test dùng interval/timeout ngắn tường minh để không phụ
/// thuộc 5 giây mặc định, nhưng chạy qua đúng ClientSession/TcpControlServer thật trên loopback.
/// </summary>
public sealed class TcpHeartbeatTests
{
    [Fact]
    public async Task SilentPeer_ReadingPingButNotPonging_IsClosedAndResourcesReclaimed()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(
            registry,
            telemetry,
            maxConnections: 1,
            pingIntervalMs: 40,
            pongTimeoutMs: 250);

        try
        {
            await using Peer silent = await Peer.ConnectAsync(port);
            await silent.SendHandshakeAsync("silent-hb");
            await WaitUntilAsync(
                () => registry.GetById("silent-hb")?.IsTcpConnected == true,
                "phiên im lặng chưa đăng ký");

            Assert.Equal(1, await server.SendLockInputCommandAsync("silent-hb", true));
            Assert.Equal(1, server.LedgerForTest.Count);

            // Peer vẫn đọc được PING nhưng cố ý không trả PONG.
            PacketEnvelope? pingPacket = await silent.ReadUntilTypeAsync(PacketType.PingPong, WaitTimeout);
            Assert.NotNull(pingPacket);
            PingPongPayload? ping = pingPacket.DeserializeJson<PingPongPayload>();
            Assert.NotNull(ping);
            Assert.False(ping.IsPong);

            Assert.True(
                await silent.WaitForCloseAsync(WaitTimeout),
                "Peer không trả PONG nhưng phiên không bị đóng");

            await WaitUntilAsync(
                () => registry.GetById("silent-hb")?.IsTcpConnected == false,
                "Phiên timeout chưa được đánh dấu ngắt");
            await WaitUntilAsync(
                () => server.LedgerForTest.Count == 0,
                "Pending của phiên timeout chưa được thu hồi");
            Assert.Null(server.SessionForTest("silent-hb"));

            // Trần 1 kết nối: phiên mới chỉ đăng ký được nếu slot của phiên timeout đã được trả.
            await using Peer next = await Peer.ConnectAsync(port);
            await next.SendHandshakeAsync("after-timeout");
            await WaitUntilAsync(
                () => registry.GetById("after-timeout")?.IsTcpConnected == true,
                "Slot chưa được trả sau timeout heartbeat");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task HealthyPeer_AnsweringEveryProbe_StaysConnectedAcrossCycles()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(
            registry,
            telemetry,
            pingIntervalMs: 40,
            pongTimeoutMs: 400);

        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("healthy-hb");
            await WaitUntilAsync(
                () => registry.GetById("healthy-hb")?.IsTcpConnected == true,
                "phiên khỏe chưa đăng ký");

            ClientSession session = server.SessionForTest("healthy-hb")!;
            long previousToken = 0;

            for (int cycle = 0; cycle < 4; cycle++)
            {
                PacketEnvelope? packet = await peer.ReadUntilTypeAsync(PacketType.PingPong, WaitTimeout);
                Assert.NotNull(packet);
                PingPongPayload? ping = packet.DeserializeJson<PingPongPayload>();
                Assert.NotNull(ping);
                Assert.False(ping.IsPong);
                Assert.True(
                    ping.SentAtUnixMs > previousToken,
                    $"Token probe phải tăng dần: trước {previousToken}, nhận {ping.SentAtUnixMs}");

                previousToken = ping.SentAtUnixMs;
                await peer.SendPongAsync(previousToken);

                long expectedToken = previousToken;
                await WaitUntilAsync(
                    () => session.LastAcceptedProbeId == expectedToken,
                    $"PONG của probe {expectedToken} chưa được chấp nhận");
            }

            Assert.True(registry.GetById("healthy-hb")!.IsTcpConnected);
            Assert.True(registry.GetById("healthy-hb")!.PingMs >= 1);
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task UnsolicitedStaleAndDuplicatePongs_AndOtherTraffic_DoNotSatisfyNextProbe()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(
            registry,
            telemetry,
            pingIntervalMs: 40,
            pongTimeoutMs: 350);

        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("bad-pong");
            await WaitUntilAsync(
                () => registry.GetById("bad-pong")?.IsTcpConnected == true,
                "phiên chưa đăng ký");

            ClientSession session = server.SessionForTest("bad-pong")!;

            // PONG không có probe nào đang chờ: không được tạo RTT hay hoàn tất probe tương lai.
            await peer.SendPongAsync(777_777);
            await Task.Delay(100);
            Assert.Equal(0, session.LastAcceptedProbeId);
            Assert.Equal(1, registry.GetById("bad-pong")!.PingMs);

            long firstToken = await peer.AnswerNextProbeAsync(WaitTimeout);
            await WaitUntilAsync(
                () => session.LastAcceptedProbeId == firstToken,
                "PONG hợp lệ đầu tiên chưa được chấp nhận");

            PacketEnvelope? nextPacket = await peer.ReadUntilTypeAsync(PacketType.PingPong, WaitTimeout);
            Assert.NotNull(nextPacket);
            PingPongPayload? nextPing = nextPacket.DeserializeJson<PingPongPayload>();
            Assert.NotNull(nextPing);
            Assert.False(nextPing.IsPong);
            long secondToken = nextPing.SentAtUnixMs;
            Assert.True(secondToken > firstToken);

            // Token cũ/lặp và token không tồn tại không được thay probe đang chờ; frame khác cũng không gia hạn.
            await peer.SendPongAsync(firstToken);
            await peer.SendPongAsync(firstToken);
            await peer.SendPongAsync(secondToken + 999_999);
            await peer.SendRawAsync(PacketType.ScreenFrame, new byte[] { 0xFF, 0xD8, 0xBA, 0x02 });
            await Task.Delay(100);

            Assert.Equal(firstToken, session.LastAcceptedProbeId);
            Assert.True(registry.GetById("bad-pong")!.IsTcpConnected);

            // Nếu PONG sai/cũ/lặp bị bỏ qua thì probe thứ hai vẫn đang chờ: chưa có PING mới.
            // Có PING mới trong cửa sổ này nghĩa là một PONG không khớp đã hoàn tất probe.
            PacketEnvelope? unexpectedNextPing = await peer.ReadUntilTypeAsync(
                PacketType.PingPong,
                TimeSpan.FromMilliseconds(120));
            Assert.Null(unexpectedNextPing);

            Assert.True(
                await peer.WaitForCloseAsync(WaitTimeout),
                "PONG sai/cũ/lặp hoặc traffic khác đã kéo dài hạn của probe thật");
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Replacement_OldProbeDeadlineDoesNotCloseNewSession()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(
            registry,
            telemetry,
            maxConnections: 4,
            pingIntervalMs: 40,
            pongTimeoutMs: 250);

        try
        {
            await using Peer first = await Peer.ConnectAsync(port);
            await first.SendHandshakeAsync("replace-hb");
            await WaitUntilAsync(
                () => registry.GetById("replace-hb")?.IsTcpConnected == true,
                "phiên đầu chưa đăng ký");
            ClientSession firstSession = server.SessionForTest("replace-hb")!;

            // Để probe đầu đang chờ khi phiên bị thay thế.
            Assert.NotNull(await first.ReadUntilTypeAsync(PacketType.PingPong, WaitTimeout));

            await using Peer second = await Peer.ConnectAsync(port);
            await second.SendHandshakeAsync("replace-hb");
            Assert.True(
                await first.WaitForCloseAsync(WaitTimeout),
                "Phiên cũ không bị đóng khi thay phiên");
            await WaitUntilAsync(
                () => server.SessionForTest("replace-hb") is { } current
                    && !ReferenceEquals(current, firstSession),
                "Phiên mới chưa trở thành hiện hành");
            ClientSession secondSession = server.SessionForTest("replace-hb")!;
            Assert.NotSame(firstSession, secondSession);

            // Trả probe cho phiên mới lâu hơn hạn probe của phiên cũ: timeout cũ không được đóng phiên mới.
            for (int cycle = 0; cycle < 8; cycle++)
            {
                long token = await second.AnswerNextProbeAsync(WaitTimeout);
                await WaitUntilAsync(
                    () => secondSession.LastAcceptedProbeId == token,
                    $"Phiên mới chưa nhận PONG {token}");
            }

            Assert.True(registry.GetById("replace-hb")!.IsTcpConnected);
            Assert.Same(secondSession, server.SessionForTest("replace-hb"));
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task Stop_WhileProbePending_ClosesPeerWithoutHanging()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var (server, port) = await StartServerAsync(
            registry,
            telemetry,
            pingIntervalMs: 40,
            pongTimeoutMs: 5_000);

        bool stopped = false;
        try
        {
            await using Peer peer = await Peer.ConnectAsync(port);
            await peer.SendHandshakeAsync("stop-hb");
            await WaitUntilAsync(
                () => registry.GetById("stop-hb")?.IsTcpConnected == true,
                "phiên chưa đăng ký");
            Assert.NotNull(await peer.ReadUntilTypeAsync(PacketType.PingPong, WaitTimeout));

            // Probe đang chờ nhưng không có PONG; Stop phải huỷ vòng chờ và đóng peer.
            await StopServerAsync(server);
            stopped = true;

            Assert.True(
                await peer.WaitForCloseAsync(WaitTimeout),
                "Stop khi probe đang chờ không đóng socket phiên");
        }
        finally
        {
            if (!stopped)
            {
                await StopServerAsync(server);
            }
        }
    }
}

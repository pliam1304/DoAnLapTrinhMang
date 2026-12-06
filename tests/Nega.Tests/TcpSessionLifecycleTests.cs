using System.Net;
using System.Net.Sockets;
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

        public async Task SendHandshakeAsync(string clientId)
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
                AuthTag = PacketAuthHelper.ComputeTag(
                    NegaRuntimeConfig.Current.ClusterKey,
                    clientId,
                    "TEST-PC",
                    timestamp.ToString())
            };

            await SendAsync(PacketType.Handshake, payload);
        }

        public Task SendPongAsync(long sentAtUnixMs)
        {
            return SendAsync(PacketType.PingPong, new PingPongPayload
            {
                IsPong = true,
                SentAtUnixMs = sentAtUnixMs
            });
        }

        private async Task SendAsync<T>(PacketType type, T payload)
        {
            PacketEnvelope envelope = PacketEnvelope.FromJson(type, payload);
            await PacketFramer.WritePacketAsync(_stream, envelope.Type, envelope.Payload, _writeLock);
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

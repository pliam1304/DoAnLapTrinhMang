using System.Net;
using System.Net.WebSockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Common.Security;
using QuanLyPhongMay.Server.Bridge;
using QuanLyPhongMay.Server.State;
using static QuanLyPhongMay.Tests.TcpTestHarness;

namespace QuanLyPhongMay.Tests;

public sealed class TeacherScreenTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HostSocket_BroadcastsToBothCapableWorkstations_AndStopsOnClose(bool http2)
    {
        var registry = new WorkstationRegistry();
        var (tcp, port) = await StartServerAsync(registry, new TelemetryService());
        try
        {
            var accounts = new AccountManager();
            accounts.CreateOrUpdateAccount("screen-viewer", "test-pass", "Viewer");
            var viewer = accounts.AuthenticateCredentials("screen-viewer", "test-pass")!;
            var host = accounts.AuthenticateCredentials("admin", QuanLyPhongMayRuntimeConfig.Current.AdminPin)!;
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, endpoint =>
                endpoint.Protocols = http2 ? HttpProtocols.Http2 : HttpProtocols.Http1));
            builder.Services.AddSingleton(accounts);
            builder.Services.AddSingleton(tcp);
            await using WebApplication app = builder.Build();
            app.UseWebSockets();
            app.MapTeacherScreen();
            await app.StartAsync();

            var origin = new Uri(app.Urls.Single());
            var endpoint = new UriBuilder(origin) { Scheme = "ws", Path = "/api/teacher-screen" }.Uri;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            CancellationToken ct = deadline.Token;
            using var transport = new HttpMessageInvoker(new SocketsHttpHandler());

            using var denied = ConnectSocket(viewer.SessionId, origin.ToString().TrimEnd('/'), http2);
            await Assert.ThrowsAsync<WebSocketException>(() => denied.ConnectAsync(endpoint, transport, ct));
            using var crossOrigin = ConnectSocket(host.SessionId, "https://unrelated.example", http2);
            await Assert.ThrowsAsync<WebSocketException>(() => crossOrigin.ConnectAsync(endpoint, transport, ct));

            await using var first = await Peer.ConnectAsync(port);
            await using var second = await Peer.ConnectAsync(port);
            await using var simulated = await Peer.ConnectAsync(port);
            await first.SendHandshakeAsync("screen-first", isSimulated: false, supportsTeacherScreen: true);
            await second.SendHandshakeAsync("screen-second", isSimulated: false, supportsTeacherScreen: true);
            await simulated.SendHandshakeAsync("screen-simulator", supportsTeacherScreen: true);
            await WaitUntilAsync(() => registry.GetById("screen-first")?.IsTcpConnected == true &&
                registry.GetById("screen-second")?.IsTcpConnected == true &&
                registry.GetById("screen-simulator")?.IsTcpConnected == true, "teacher screen handshakes");

            using var publisher = ConnectSocket(host.SessionId, origin.ToString().TrimEnd('/'), http2);
            await publisher.ConnectAsync(endpoint, transport, ct);
            byte[] jpeg = [0xff, 0xd8, 0xff, 0xd9];
            await publisher.SendAsync(jpeg.AsMemory(0, 2), WebSocketMessageType.Binary, false, ct);
            await publisher.SendAsync(jpeg.AsMemory(2), WebSocketMessageType.Binary, true, ct);
            var ack = new byte[8];
            var reply = await publisher.ReceiveAsync(ack.AsMemory(), ct);
            Assert.Equal("2", Encoding.UTF8.GetString(ack, 0, reply.Count));
            Assert.Equal(jpeg, (await first.ReadUntilTypeAsync(PacketType.TeacherScreenFrame, WaitTimeout))!.Payload);
            Assert.Equal(jpeg, (await second.ReadUntilTypeAsync(PacketType.TeacherScreenFrame, WaitTimeout))!.Payload);

            await publisher.CloseAsync(WebSocketCloseStatus.NormalClosure, "", ct);
            Assert.Empty((await first.ReadUntilTypeAsync(PacketType.TeacherScreenFrame, WaitTimeout))!.Payload);
            Assert.Empty((await second.ReadUntilTypeAsync(PacketType.TeacherScreenFrame, WaitTimeout))!.Payload);
        }
        finally
        {
            await StopServerAsync(tcp);
        }
    }

    private static ClientWebSocket ConnectSocket(string sessionId, string origin, bool http2)
    {
        var client = new ClientWebSocket();
        client.Options.HttpVersion = http2 ? HttpVersion.Version20 : HttpVersion.Version11;
        client.Options.HttpVersionPolicy = HttpVersionPolicy.RequestVersionExact;
        client.Options.SetRequestHeader("Origin", origin);
        client.Options.SetRequestHeader("Cookie", $"phongmay_session={sessionId}");
        return client;
    }
}

using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Common.Security;
using QuanLyPhongMay.Server.Bridge;
using QuanLyPhongMay.Server.Discovery;
using QuanLyPhongMay.Server.State;
using QuanLyPhongMay.Server.TcpServer;
using static QuanLyPhongMay.Tests.TcpTestHarness;

namespace QuanLyPhongMay.Tests;

public sealed class RetryAckFailedOfflineRegressionTests
{
    [Fact]
    public async Task RetryEndpoint_CachesAckFailedAfterDisconnectWithoutReservingOrWriting()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ManualClock(new DateTimeOffset(2026, 12, 11, 8, 0, 0, TimeSpan.Zero));
        var ledger = new PendingCommandLedger(now: () => clock.UtcNow);
        var descriptors = new RetryDescriptorRegistry();
        var tcpServer = new TcpControlServer(
            registry,
            telemetry,
            tcpPort: 0,
            bindAddress: IPAddress.Loopback,
            ledger: ledger,
            pendingTtl: TimeSpan.FromSeconds(30),
            pingIntervalMs: 60_000,
            pongTimeoutMs: 60_000,
            retryDescriptors: descriptors,
            expiryPollInterval: TimeSpan.FromHours(1));
        await tcpServer.StartAsync(CancellationToken.None);

        var accounts = new AccountManager();
        accounts.CreateOrUpdateAccount("ackfailed-coadmin", "review-pass", "CoAdmin");
        accounts.CreateOrUpdateAccount("ackfailed-viewer", "review-pass", "Viewer");

        WebApplication? app = null;
        try
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(ServerApiEndpoints).Assembly.GetName().Name,
                EnvironmentName = "Testing"
            });
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddSingleton(registry);
            builder.Services.AddSingleton(telemetry);
            builder.Services.AddSingleton(accounts);
            builder.Services.AddSingleton(tcpServer);
            builder.Services.AddSingleton(new UdpDiscoveryService(registry, telemetry, 0, tcpServer.BoundPort));
            builder.Services.AddSingleton(new LabSimulatorService(telemetry, 0, tcpServer.BoundPort));
            app = builder.Build();
            app.MapQuanLyPhongMayApi();
            await app.StartAsync();

            using var unauthenticated = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            using HttpClient viewer = await LoginAsync(app.Urls.Single(), "ackfailed-viewer", "review-pass");
            using HttpClient coAdmin = await LoginAsync(app.Urls.Single(), "ackfailed-coadmin", "review-pass");

            HttpResponseMessage unauthResponse = await unauthenticated.PostAsJsonAsync(
                "/api/control/retry", new { clientId = "ackfailed-offline", commandId = "missing" });
            Assert.Equal(HttpStatusCode.Unauthorized, unauthResponse.StatusCode);
            HttpResponseMessage viewerResponse = await viewer.PostAsJsonAsync(
                "/api/control/retry", new { clientId = "ackfailed-offline", commandId = "missing" });
            Assert.Equal(HttpStatusCode.Forbidden, viewerResponse.StatusCode);

            await using Peer peer = await Peer.ConnectAsync(tcpServer.BoundPort);
            await peer.SendHandshakeAsync("ackfailed-offline");
            await WaitUntilAsync(
                () => registry.GetById("ackfailed-offline")?.IsTcpConnected == true,
                "ackfailed client handshake");
            Assert.Equal(1, await tcpServer.SendLockInputCommandAsync(
                "ackfailed-offline", true, actorUsername: "host"));
            LockInputPayload first = (await peer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!
                .DeserializeJson<LockInputPayload>()!;

            clock.Advance(TimeSpan.FromSeconds(31));
            PendingCommandResult expired = Assert.Single(ledger.ExpireDue());
            Assert.True(descriptors.TryAttachResult(expired));

            HttpResponseMessage retryResponse = await coAdmin.PostAsJsonAsync(
                "/api/control/retry", new { clientId = "ackfailed-offline", commandId = first.CommandId });
            Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);
            string retryJson = await retryResponse.Content.ReadAsStringAsync();
            Assert.Contains("\"Reserved\"", retryJson, StringComparison.Ordinal);
            Assert.Contains("\"attempt\":1", retryJson, StringComparison.Ordinal);

            LockInputPayload retry = (await peer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!
                .DeserializeJson<LockInputPayload>()!;
            await peer.SendAckAsync(
                retry.CommandId,
                "LOCK",
                "ackfailed-offline",
                success: false,
                detail: "agent rejected lock",
                attempt: retry.Attempt,
                currentLocked: false);
            await WaitUntilAsync(
                () => descriptors.TryGet("ackfailed-offline", first.CommandId)?.Terminal?.Kind
                    == PendingCommandResultKind.AckFailed,
                "cached AckFailed result");

            RetryDescriptor descriptor = descriptors.TryGet("ackfailed-offline", first.CommandId)!;
            Assert.Equal(1, descriptor.Attempt);
            Assert.Equal(PendingCommandResultKind.AckFailed, descriptor.Terminal!.Kind);
            Assert.Equal(1, descriptor.Terminal.Attempt);
            Assert.Equal(0, ledger.Count);

            int writesAfterDisconnect = 0;
            tcpServer.SessionForTest("ackfailed-offline")!.WriteOverride = (_, _) =>
            {
                Interlocked.Increment(ref writesAfterDisconnect);
                return Task.CompletedTask;
            };
            await peer.DisposeAsync();
            await WaitUntilAsync(
                () => registry.GetById("ackfailed-offline")?.IsTcpConnected == false,
                "ackfailed client disconnect");

            HttpResponseMessage offlineResponse = await coAdmin.PostAsJsonAsync(
                "/api/control/retry", new { clientId = "ackfailed-offline", commandId = first.CommandId });
            Assert.Equal(HttpStatusCode.OK, offlineResponse.StatusCode);
            string offlineJson = await offlineResponse.Content.ReadAsStringAsync();
            Assert.Contains("\"CachedFinal\"", offlineJson, StringComparison.Ordinal);
            Assert.Contains("\"attempt\":1", offlineJson, StringComparison.Ordinal);
            Assert.Contains("\"kind\":\"AckFailed\"", offlineJson, StringComparison.Ordinal);
            Assert.Contains("agent rejected lock", offlineJson, StringComparison.Ordinal);
            Assert.Equal(1, descriptor.Attempt);
            Assert.Equal(0, ledger.Count);
            Assert.Equal(0, Volatile.Read(ref writesAfterDisconnect));
        }
        finally
        {
            if (app is not null)
            {
                await app.StopAsync();
                await app.DisposeAsync();
            }

            await tcpServer.StopAsync(CancellationToken.None);
            tcpServer.Dispose();
        }
    }

    private static async Task<HttpClient> LoginAsync(string baseUrl, string username, string password)
    {
        var handler = new HttpClientHandler { UseCookies = true, CookieContainer = new CookieContainer() };
        var client = new HttpClient(handler) { BaseAddress = new Uri(baseUrl) };
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/auth/login", new AuthLoginRequestDto(username, password, null, null));
        response.EnsureSuccessStatusCode();
        return client;
    }

    private sealed class ManualClock
    {
        private long _utcTicks;

        public ManualClock(DateTimeOffset start) => _utcTicks = start.UtcTicks;
        public DateTimeOffset UtcNow => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

        public void Advance(TimeSpan delta) => Interlocked.Add(ref _utcTicks, delta.Ticks);
    }
}

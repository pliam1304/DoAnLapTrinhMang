using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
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

internal static class RetryHttpReviewEnvironment
{
    [ModuleInitializer]
    internal static void Initialize() =>
        Environment.SetEnvironmentVariable("PHONGMAY_REQUIRE_PIN_ON_LOCALHOST", "true");
}

/// <summary>Independent HTTP-host review for the draft retry endpoint.</summary>
public sealed class RetryHttpEndpointReviewTests
{
    [Fact]
    public async Task RetryEndpoint_HostAuthMatrixAndWirePayloadAreEnforced()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var clock = new ReviewClock(new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero));
        var ledger = new PendingCommandLedger(
            now: () => clock.UtcNow);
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
        accounts.CreateOrUpdateAccount("review-coadmin", "review-pass", "CoAdmin");
        accounts.CreateOrUpdateAccount("review-viewer", "review-pass", "Viewer");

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

            using var unauth = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            using HttpClient viewer = await LoginAsync(app.Urls.Single(), "review-viewer", "review-pass");
            using HttpClient coAdmin = await LoginAsync(app.Urls.Single(), "review-coadmin", "review-pass");

            HttpResponseMessage unauthResponse = await unauth.PostAsJsonAsync(
                "/api/control/retry", new { clientId = "http-review", commandId = "missing" });
            Assert.Equal(HttpStatusCode.Unauthorized, unauthResponse.StatusCode);

            HttpResponseMessage viewerResponse = await viewer.PostAsJsonAsync(
                "/api/control/retry", new { clientId = "http-review", commandId = "missing" });
            Assert.Equal(HttpStatusCode.Forbidden, viewerResponse.StatusCode);

            HttpResponseMessage invalidResponse = await coAdmin.PostAsJsonAsync(
                "/api/control/retry", new { clientId = " ", commandId = "" });
            Assert.Equal(HttpStatusCode.BadRequest, invalidResponse.StatusCode);
            using var malformedBody = new StringContent("{", null, "application/json");
            HttpResponseMessage malformedResponse = await coAdmin.PostAsync(
                "/api/control/retry", malformedBody);
            Assert.Equal(HttpStatusCode.BadRequest, malformedResponse.StatusCode);

            using var host = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            host.DefaultRequestHeaders.Add("X-QuanLyPhongMay-Admin-Pin", QuanLyPhongMayRuntimeConfig.Current.AdminPin);

            await using Peer peer = await Peer.ConnectAsync(tcpServer.BoundPort);
            await peer.SendHandshakeAsync("http-review");
            await WaitUntilAsync(() => registry.GetById("http-review")?.IsTcpConnected == true, "handshake");

            HttpResponseMessage hostMissingDescriptor = await host.PostAsJsonAsync(
                "/api/control/retry", new { clientId = "http-review", commandId = "missing" });
            Assert.Equal(HttpStatusCode.NotFound, hostMissingDescriptor.StatusCode);

            Assert.Equal(1, await tcpServer.SendLockInputCommandAsync("http-review", true, actorUsername: "host"));
            LockInputPayload first = (await peer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!
                .DeserializeJson<LockInputPayload>()!;

            HttpResponseMessage coalescedResponse = await coAdmin.PostAsJsonAsync(
                "/api/control/retry", new { clientId = "http-review", commandId = first.CommandId });
            Assert.Equal(HttpStatusCode.Conflict, coalescedResponse.StatusCode);
            string coalescedJson = await coalescedResponse.Content.ReadAsStringAsync();
            Assert.Contains("\"CoalescedPending\"", coalescedJson, StringComparison.Ordinal);
            Assert.Contains("\"attempt\":0", coalescedJson, StringComparison.Ordinal);

            clock.Advance(TimeSpan.FromSeconds(31));
            PendingCommandResult expired = Assert.Single(ledger.ExpireDue());
            Assert.True(descriptors.TryAttachResult(expired));

            HttpResponseMessage retryResponse = await coAdmin.PostAsJsonAsync(
                "/api/control/retry",
                new
                {
                    clientId = " http-review ",
                    commandId = $" {first.CommandId} ",
                    payload = new { locked = false, attempt = 99 }
                });
            Assert.Equal(HttpStatusCode.OK, retryResponse.StatusCode);
            string retryJson = await retryResponse.Content.ReadAsStringAsync();
            Assert.Contains("\"Reserved\"", retryJson, StringComparison.Ordinal);
            Assert.Contains("\"attempt\":1", retryJson, StringComparison.Ordinal);

            LockInputPayload retry = (await peer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!
                .DeserializeJson<LockInputPayload>()!;
            Assert.Equal(first.CommandId, retry.CommandId);
            Assert.True(retry.Locked);
            Assert.Equal(1, retry.Attempt);

            await peer.SendAckAsync(retry.CommandId, "LOCK", "http-review", attempt: retry.Attempt);
            await WaitUntilAsync(
                () => descriptors.TryGet("http-review", first.CommandId)?.Terminal is not null,
                "cached retry ACK");
            HttpResponseMessage cachedResponse = await coAdmin.PostAsJsonAsync(
                "/api/control/retry", new { clientId = "http-review", commandId = first.CommandId });
            Assert.Equal(HttpStatusCode.OK, cachedResponse.StatusCode);
            string cachedJson = await cachedResponse.Content.ReadAsStringAsync();
            Assert.Contains("\"CachedFinal\"", cachedJson, StringComparison.Ordinal);
            Assert.Contains("\"attempt\":1", cachedJson, StringComparison.Ordinal);

            await peer.DisposeAsync();
            await WaitUntilAsync(
                () => registry.GetById("http-review")?.IsTcpConnected == false,
                "cached client disconnect");
            Assert.Equal(0, ledger.Count);

            // A completed descriptor remains readable after disconnect: no live session is needed,
            // no new reservation is made, and no frame can be written to the closed client.
            HttpResponseMessage offlineCachedResponse = await coAdmin.PostAsJsonAsync(
                "/api/control/retry", new { clientId = "http-review", commandId = first.CommandId });
            Assert.Equal(HttpStatusCode.OK, offlineCachedResponse.StatusCode);
            string offlineCachedJson = await offlineCachedResponse.Content.ReadAsStringAsync();
            Assert.Contains("\"CachedFinal\"", offlineCachedJson, StringComparison.Ordinal);
            Assert.Contains("\"attempt\":1", offlineCachedJson, StringComparison.Ordinal);
            Assert.Contains("\"kind\":\"Acknowledged\"", offlineCachedJson, StringComparison.Ordinal);
            Assert.Equal(0, ledger.Count);

            // An unresolved expiry is not a cached final result. Without a live session it remains
            // unavailable and must not be revived into a new attempt.
            await using Peer expiredPeer = await Peer.ConnectAsync(tcpServer.BoundPort);
            await expiredPeer.SendHandshakeAsync("http-expired-offline");
            await WaitUntilAsync(
                () => registry.GetById("http-expired-offline")?.IsTcpConnected == true,
                "expired client handshake");
            Assert.Equal(1, await tcpServer.SendLockInputCommandAsync(
                "http-expired-offline", true, actorUsername: "host"));
            LockInputPayload expiredFirst = (await expiredPeer.ReadUntilTypeAsync(PacketType.CmdLockInput, WaitTimeout))!
                .DeserializeJson<LockInputPayload>()!;
            clock.Advance(TimeSpan.FromSeconds(31));
            PendingCommandResult expiredTerminal = Assert.Single(ledger.ExpireDue());
            Assert.True(descriptors.TryAttachResult(expiredTerminal));
            await expiredPeer.DisposeAsync();
            await WaitUntilAsync(
                () => registry.GetById("http-expired-offline")?.IsTcpConnected == false,
                "expired client disconnect");

            HttpResponseMessage offlineExpiredResponse = await coAdmin.PostAsJsonAsync(
                "/api/control/retry", new { clientId = "http-expired-offline", commandId = expiredFirst.CommandId });
            Assert.Equal(HttpStatusCode.Conflict, offlineExpiredResponse.StatusCode);
            string offlineExpiredJson = await offlineExpiredResponse.Content.ReadAsStringAsync();
            Assert.Contains("\"SessionUnavailable\"", offlineExpiredJson, StringComparison.Ordinal);
            Assert.DoesNotContain("\"CachedFinal\"", offlineExpiredJson, StringComparison.Ordinal);
            Assert.Equal(0, ledger.Count);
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

    private sealed class ReviewClock
    {
        private long _utcTicks;

        public ReviewClock(DateTimeOffset start) => _utcTicks = start.UtcTicks;
        public DateTimeOffset UtcNow => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

        public void Advance(TimeSpan delta) => Interlocked.Add(ref _utcTicks, delta.Ticks);
    }
}

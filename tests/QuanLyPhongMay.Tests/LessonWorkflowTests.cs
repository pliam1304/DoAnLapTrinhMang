using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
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

namespace QuanLyPhongMay.Tests;

public sealed class LessonWorkflowTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("phongmay-test").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    [Theory]
    [InlineData(-1, 30, true)]
    [InlineData(-1, 31, false)]
    [InlineData(0, 1, false)]
    public void DeadlineIsEnforcedPerMachine(int start, int finish, bool allowed)
    {
        var store = new LessonStore(_root);
        var due = DateTimeOffset.UtcNow.AddMinutes(1);
        var id = store.Assign(store.Create("Lab"), "Bài 01", due, null, null);
        void Submit() => store.Submit(id, "pc1", Guid.NewGuid(), "a.txt", [1], due.AddSeconds(start), due.AddSeconds(finish));
        if (allowed) Submit();
        else Assert.Throws<InvalidOperationException>(Submit);
        store.Extend(id, "pc2", 5);
        Assert.Equal(due, store.ViewFor("pc1").Assignments.Single().Deadline);
        store.Extend(id, null, 10);
        Assert.Equal(due.AddMinutes(15), store.ViewFor("pc2").Assignments.Single().Deadline);
        Assert.Equal(due.AddMinutes(10), store.ViewFor("pc1").Assignments.Single().Deadline);
        if (allowed) Assert.Throws<InvalidOperationException>(Submit);
    }

    [Fact]
    public void ReopenRequiresSuccessfulReplacementAndGuardsReplay()
    {
        var store = new LessonStore(_root);
        var now = DateTimeOffset.UtcNow;
        var lesson = store.Create("Test");
        var id = store.Assign(lesson, "B", now.AddMinutes(5), null, null);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        void Send(Guid request, byte b) => store.Submit(id, "pc", request, "b.txt", [b], now, now);
        Send(first, 1);
        Assert.Throws<InvalidOperationException>(() => Send(second, 2));
        store.Reopen(id, "pc");
        Directory.CreateDirectory(Path.Combine(_root, "lessons.json.tmp"));
        Assert.ThrowsAny<Exception>(() => Send(second, 2));
        Directory.Delete(Path.Combine(_root, "lessons.json.tmp"));
        Assert.Equal(new byte[] { 1 }, store.Read(id, "pc").Data);
        Assert.True(store.ViewFor("pc").Assignments.Single().Reopened);
        Send(second, 2);
        store = new LessonStore(_root);
        store.Reopen(id, "pc");
        Send(first, 1);
        Assert.Equal(new byte[] { 2 }, store.Read(id, "pc").Data);
        Assert.Single(Directory.GetFiles(_root, "*.bin"));
        store.Close(lesson);
        Assert.Throws<InvalidOperationException>(() => Send(Guid.NewGuid(), 3));
        store.Delete(lesson);
        Assert.Empty(Directory.GetFiles(_root, "*.bin"));
    }

    [Fact]
    public void QueuePreservesPositionAndScopesStudentState()
    {
        var store = new LessonStore(_root);
        var id = store.Create("Lab");
        foreach (var pc in new[] { "pc1", "pc2", "PC1" }) store.Help(id, pc, "raise");
        store.Help(id, "pc1", "accept");
        Assert.Equal("accepted", store.ViewFor("pc1").Help);
        Assert.Equal("raised", store.ViewFor("pc2").Help);
        Assert.Equal("off", store.ViewFor("pc3").Help);
        Assert.Equal(new[] { "pc1", "pc2" }, store.List().Single().Help.Select(h => h.ClientId));
        store.Help(id, "pc1", "complete");
        store.Help(id, "pc2", "cancel");
        Assert.Empty(store.List().Single().Help);
    }

    [Fact]
    public void ChunksRejectWrongOrderAndRoundTripFiveMiB()
    {
        var bytes = new byte[ClassroomFile.MaxBytes];
        Random.Shared.NextBytes(bytes);
        var chunks = LessonChunk.Encode(Guid.NewGuid(), Guid.NewGuid(), "Bài.zip", bytes)
            .Select(packet => packet.DeserializeJson<LessonChunk>()!).ToArray();
        var transfer = new LessonTransfer();
        var now = DateTimeOffset.UtcNow;
        Assert.Throws<InvalidDataException>(() => transfer.Append(chunks[1], now));
        foreach (var chunk in chunks[..^1]) Assert.Null(transfer.Append(chunk, now));
        Assert.Equal(bytes, transfer.Append(chunks[^1], now.AddSeconds(2)));
        Assert.Equal(now, transfer.Started);
        Assert.Throws<InvalidDataException>(() => transfer.Append(chunks[0] with { Name = "../a" }, now));
    }

    [Fact]
    public async Task DashboardEnforcesRoleAndDownloadsSavedWork()
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        var accounts = new AccountManager();
        var store = new LessonStore(_root);
        using var tcp = new TcpControlServer(registry, telemetry, tcpPort: 0) { Lessons = store };
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(registry);
        builder.Services.AddSingleton(telemetry);
        builder.Services.AddSingleton(accounts);
        builder.Services.AddSingleton(tcp);
        builder.Services.AddSingleton(new UdpDiscoveryService(registry, telemetry, 0, 0));
        builder.Services.AddSingleton(new LabSimulatorService(telemetry, 0, 0));
        await using var app = builder.Build();
        app.MapQuanLyPhongMayApi();
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single() + "/api/lessons/") };
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("")).StatusCode);
        void Login(string role)
        {
            var user = "lab-" + role;
            accounts.CreateOrUpdateAccount(user, "test-password", role);
            var session = accounts.AuthenticateCredentials(user, "test-password")!;
            http.DefaultRequestHeaders.Remove("Cookie");
            http.DefaultRequestHeaders.Add("Cookie", "phongmay_session=" + session.SessionId);
        }
        async Task<HttpStatusCode> Broadcast(string suffix)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/files/broadcast" + suffix);
            request.Headers.Add("X-Classroom-Filename", "de.txt");
            request.Content = new ByteArrayContent([42]);
            request.Content.Headers.ContentType = new("application/octet-stream");
            using var response = await http.SendAsync(request);
            return response.StatusCode;
        }
        Login("CoAdmin");
        Assert.Equal(HttpStatusCode.OK, await Broadcast("/z"));
        Assert.Equal(HttpStatusCode.BadRequest, await Broadcast("/other"));
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/network-events")).StatusCode);
        (await http.PostAsJsonAsync("create", new { title = "Lab" })).EnsureSuccessStatusCode();
        var lessonId = store.List().Single().Id;
        (await http.PostAsJsonAsync("assign", new { lessonId, title = "Bài", deadline = DateTimeOffset.UtcNow.AddHours(1) })).EnsureSuccessStatusCode();
        var id = store.List().Single().Assignments.Single().Id;
        var now = DateTimeOffset.UtcNow;
        store.Submit(id, "pc", Guid.NewGuid(), "secret.txt", [42], now, now);
        using var zip = new ZipArchive(new MemoryStream(await http.GetByteArrayAsync($"{id}/zip")));
        Assert.Equal("pc_secret.txt", zip.Entries.Single().Name);
        Login("Viewer");
        Assert.Equal(HttpStatusCode.Forbidden, await Broadcast("/z"));
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync("/api/network-events")).StatusCode);
        Assert.DoesNotContain("secret.txt", await http.GetStringAsync(""));
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync($"{id}/file?clientId=pc")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync($"{id}/zip")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsJsonAsync("delete", new { lessonId })).StatusCode);
        Login("Host");
        Assert.Equal(HttpStatusCode.OK, await Broadcast(""));
        Assert.Equal(HttpStatusCode.OK, await Broadcast("/classroom"));
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/network-events")).StatusCode);
        Assert.Equal(new byte[] { 42 }, await http.GetByteArrayAsync($"{id}/file?clientId=pc"));
        (await http.PostAsJsonAsync("delete", new { lessonId })).EnsureSuccessStatusCode();
        Assert.Empty(store.List());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(30)]
    public async Task RealTlsSessionReceivesPromptAndReturnsReceipt(int count)
    {
        using var cert = TcpTlsLoopbackIntegrationTests.TlsMaterial.Create("pc");
        var options = new TcpTlsServerOptions(cert.Server, cert.Ca, new(CertificateIdentityKind.DnsName, "server.lab"),
            id => new CertificateIdentity(CertificateIdentityKind.Uri, $"urn:phongmay:agent:{id}"), TimeSpan.FromSeconds(15));
        var store = new LessonStore(_root);
        var lesson = store.Create("Lab");
        var aid = store.Assign(lesson, "Bài", DateTimeOffset.UtcNow.AddMinutes(2), "de.txt", [12]);
        using var server = new TcpControlServer(new(), new(), tcpPort: 0, bindAddress: IPAddress.Loopback,
            tlsOptions: options, pingIntervalMs: 60000, handshakeTimeoutMs: 20000, maxConnections: 40) { Lessons = store };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        var keys = Enumerable.Range(1, count).Select(i => $"pc-{i:00}").ToDictionary(id => id,
            id => TcpTlsLoopbackIntegrationTests.TlsMaterial.CreateLeaf(cert.Ca, CertificateRole.Agent,
                new(CertificateIdentityKind.Uri, $"urn:phongmay:agent:{id}"), DateTimeOffset.UtcNow));
        var allReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int ready = 0;
        await server.StartAsync(ct);
        try
        {
            await Task.WhenAll(keys.Select(pair => Connect(pair.Key, pair.Value)));
            Assert.Equal(count, store.List().Single().Assignments.Single().Progress.Length);
        }
        finally
        {
            await TcpTestHarness.StopServerAsync(server);
            foreach (var key in keys.Values) key.Dispose();
        }

        async Task Connect(string client, X509Certificate2 key)
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, server.BoundPort, ct);
            using var ssl = new SslStream(tcp.GetStream(), false, (_, peer, _, _) => cert.Server.Equals(peer));
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "server.lab", ClientCertificates = new X509CertificateCollection { key }
            }, ct);
            Task Send(PacketEnvelope p) => PacketFramer.WriteFrameAsync(ssl, p.Type, p.Payload, ct);
            Task Request(string action, Guid id) => Send(PacketEnvelope.FromJson(PacketType.LessonRequest, new LessonRequest(action, id)));
            async Task<PacketEnvelope> Read() => (await PacketFramer.ReadPacketAsync(ssl, ct))!;
            var hs = new HandshakePayload { ClientId = client, Hostname = client, SupportsClassroomFiles = true, SupportsLessons = true, SupportsFileDestinations = count == 1 };
            hs.AuthTag = PacketAuthHelper.ComputeTag(QuanLyPhongMayRuntimeConfig.Current.ClusterKey, client, client, hs.TimestampUnixMs.ToString());
            await Send(PacketEnvelope.FromJson(PacketType.Handshake, hs));
            await Request("raise", lesson);
            Assert.Equal("raised", (await Read()).DeserializeJson<LessonView>()!.Help);
            await Request("prompt", aid);
            Assert.Equal(new byte[] { 12 }, (await Read()).DeserializeJson<LessonChunk>()!.Data);
            Assert.Equal(PacketType.LessonView, (await Read()).Type);
            await Request("received", aid);
            Assert.True((await Read()).DeserializeJson<LessonView>()!.Assignments.Single().Received);
            if (Interlocked.Increment(ref ready) == count) allReady.SetResult();
            await allReady.Task.WaitAsync(ct);
            if (count == 1)
            {
                var file = ClassroomFile.Encode("test.txt", [42]);
                var sent = server.BroadcastClassroomFileAsync(file, FileDestination.ZRoot, ct);
                var incoming = await Read();
                Assert.Equal(PacketType.FileDelivery, incoming.Type);
                Assert.True(FileDelivery.TryDecode(incoming.Payload, out var transfer, out var destination, out _, out var bytes));
                Assert.Equal(FileDestination.ZRoot, destination);
                Assert.Equal(new byte[] { 42 }, bytes.ToArray());
                await Send(FileDelivery.Receipt(Guid.NewGuid(), FileSaveResult.Saved));
                await Send(FileDelivery.Receipt(transfer, FileSaveResult.Denied));
                var result = Assert.Single(await sent);
                Assert.False(result.Saved);
                Assert.Contains("quyền ghi", result.Message);
                var again = server.BroadcastClassroomFileAsync(file, FileDestination.Classroom, ct);
                Assert.True(FileDelivery.TryDecode((await Read()).Payload, out transfer, out destination, out _, out _));
                Assert.Equal(FileDestination.Classroom, destination);
                await Send(FileDelivery.Receipt(transfer, FileSaveResult.Saved));
                Assert.True(Assert.Single(await again).Saved);
            }
            else if (client == "pc-01")
            {
                var skipped = await server.BroadcastClassroomFileAsync(ClassroomFile.Encode("test.txt", [42]), FileDestination.ZRoot, ct);
                Assert.NotEmpty(skipped);
                Assert.All(skipped, status => Assert.Contains("cập nhật", status.Message));
            }
            var receipt = Guid.NewGuid();
            foreach (var frame in LessonChunk.Encode(aid, receipt, "answer.txt", new byte[70000])) await Send(frame);
            Assert.Equal(receipt, (await Read()).DeserializeJson<LessonView>()!.Assignments.Single().Receipt);
            Assert.Equal(70000, store.Read(aid, client).Data.Length);
        }

    }
}

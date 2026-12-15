using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using QuanLyPhongMay.Agent.TcpClient;
using QuanLyPhongMay.Common.Security;
using QuanLyPhongMay.Server.State;
using QuanLyPhongMay.Server.TcpServer;
using static QuanLyPhongMay.Tests.TcpTestHarness;

namespace QuanLyPhongMay.Tests;

public sealed class TcpTlsLoopbackIntegrationTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task ValidMutualTls_RunsApplicationHandshakeLockAckAndJpeg()
    {
        using var material = TlsMaterial.Create("agent-tls");
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        TcpControlServer server = await StartServerAsync(registry, telemetry, material, TimeSpan.FromSeconds(2));
        TcpClientAgent agent = CreateAgent(server.BoundPort, material, "agent-tls");
        using var stop = new CancellationTokenSource();
        Task run = agent.RunAsync(stop.Token);

        try
        {
            await WaitUntilAsync(
                () => registry.GetById("agent-tls")?.IsTcpConnected == true,
                "TLS Agent chưa đăng ký sau application handshake",
                Wait);
            await WaitUntilAsync(
                () => (registry.GetById("agent-tls")?.TotalFramesReceived ?? 0) > 0,
                "TLS Agent chưa gửi JPEG frame",
                Wait);

            Assert.Equal(1, await server.SendLockInputCommandAsync("agent-tls", locked: true));
            await WaitUntilAsync(
                () => registry.GetById("agent-tls")?.LastAckDetail.Contains("Đã khóa", StringComparison.Ordinal) == true,
                "TLS ACK LOCK chưa về",
                Wait);
        }
        finally
        {
            await StopAgentAsync(agent, stop, run);
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task UnknownCaAndWrongServerIdentity_FailBeforeRegistryRegistration()
    {
        using var material = TlsMaterial.Create("agent-negative");
        using var wrongCaMaterial = TlsMaterial.Create("agent-negative-ca");

        var unknownCaRegistry = new WorkstationRegistry();
        var unknownCaTelemetry = new TelemetryService();
        TcpControlServer unknownCaServer = await StartServerAsync(
            unknownCaRegistry, unknownCaTelemetry, material, TimeSpan.FromSeconds(2));
        TcpClientAgent unknownCaAgent = CreateAgent(unknownCaServer.BoundPort, wrongCaMaterial, "agent-negative-ca");
        using var unknownStop = new CancellationTokenSource();
        Task unknownRun = unknownCaAgent.RunAsync(unknownStop.Token);

        try
        {
            await WaitUntilAsync(
                () => unknownCaAgent.ConnectionAttemptsForTest > 0,
                "unknown-CA agent chưa thử kết nối",
                Wait);
            await Task.Delay(250);
            Assert.Null(unknownCaRegistry.GetById("agent-negative-ca"));
            Assert.False(unknownCaAgent.IsConnected);
        }
        finally
        {
            await StopAgentAsync(unknownCaAgent, unknownStop, unknownRun);
            await StopServerAsync(unknownCaServer);
        }

        var wrongIdentityRegistry = new WorkstationRegistry();
        var wrongIdentityTelemetry = new TelemetryService();
        TcpControlServer wrongIdentityServer = await StartServerAsync(
            wrongIdentityRegistry, wrongIdentityTelemetry, material, TimeSpan.FromSeconds(2));
        TcpClientAgent wrongIdentityAgent = CreateAgent(
            wrongIdentityServer.BoundPort,
            material,
            "agent-negative",
            expectedServerIdentity: new CertificateIdentity(CertificateIdentityKind.DnsName, "not-server.lab"));
        using var wrongIdentityStop = new CancellationTokenSource();
        Task wrongIdentityRun = wrongIdentityAgent.RunAsync(wrongIdentityStop.Token);

        try
        {
            await WaitUntilAsync(
                () => wrongIdentityAgent.ConnectionAttemptsForTest > 0,
                "wrong-identity agent chưa thử kết nối",
                Wait);
            await Task.Delay(250);
            Assert.Null(wrongIdentityRegistry.GetById("agent-negative"));
            Assert.False(wrongIdentityAgent.IsConnected);
        }
        finally
        {
            await StopAgentAsync(wrongIdentityAgent, wrongIdentityStop, wrongIdentityRun);
            await StopServerAsync(wrongIdentityServer);
        }
    }

    [Fact]
    public async Task MissingClientCertificateAndClientIdMismatch_NeverPublishRegistrySession()
    {
        using var material = TlsMaterial.Create("agent-good");
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        TcpControlServer server = await StartServerAsync(registry, telemetry, material, TimeSpan.FromSeconds(2));

        using (var tcp = new TcpClient())
        {
            await tcp.ConnectAsync(IPAddress.Loopback, server.BoundPort);
            using var ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false, ValidateServer);
            using var authCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            bool authenticated = false;
            try
            {
                await ssl.AuthenticateAsClientAsync(
                    new SslClientAuthenticationOptions
                    {
                        TargetHost = "server.lab",
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                        RemoteCertificateValidationCallback = ValidateServer
                    },
                    authCts.Token);
                authenticated = true;
            }
            catch
            {
                // Missing client certificate is expected to fail the server-side mTLS gate.
            }

            bool closed = !authenticated;
            if (authenticated)
            {
                using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try
                {
                    closed = await ssl.ReadAsync(new byte[1], closeCts.Token) == 0;
                }
                catch (IOException)
                {
                    closed = true;
                }
                catch (SocketException)
                {
                    closed = true;
                }
            }

            Assert.True(closed, "Server phải đóng TLS session thiếu client certificate trước application handshake");
            Assert.Null(registry.GetById("agent-good"));
        }

        TcpClientAgent mismatchAgent = CreateAgent(server.BoundPort, material, "agent-wrong-id");
        using var stop = new CancellationTokenSource();
        Task run = mismatchAgent.RunAsync(stop.Token);
        try
        {
            await WaitUntilAsync(
                () => mismatchAgent.ConnectionAttemptsForTest > 0,
                "mismatch-id agent chưa thử kết nối",
                Wait);
            await Task.Delay(250);
            Assert.Null(registry.GetById("agent-wrong-id"));
            Assert.False(mismatchAgent.IsConnected);
        }
        finally
        {
            await StopAgentAsync(mismatchAgent, stop, run);
            await StopServerAsync(server);
        }
    }

    [Fact]
    public async Task TlsHandshakeTimeoutClosesUnauthenticatedTcpSession()
    {
        using var material = TlsMaterial.Create("agent-timeout");
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        TcpControlServer server = await StartServerAsync(registry, telemetry, material, TimeSpan.FromMilliseconds(100));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, server.BoundPort);
        NetworkStream stream = tcp.GetStream();
        byte[] buffer = new byte[1];
        using var readCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        bool closed = false;
        try
        {
            closed = await stream.ReadAsync(buffer, readCts.Token) == 0;
        }
        catch (IOException)
        {
            closed = true;
        }
        catch (SocketException)
        {
            closed = true;
        }

        Assert.True(closed, "TLS handshake timeout phải đóng raw TCP session");
        Assert.Null(registry.GetById("agent-timeout"));
        await StopServerAsync(server);
    }

    private static async Task<TcpControlServer> StartServerAsync(
        WorkstationRegistry registry,
        TelemetryService telemetry,
        TlsMaterial material,
        TimeSpan timeout)
    {
        string ExpectedClientUri(string clientId) => $"urn:phongmay:agent:{clientId}";
        var options = new TcpTlsServerOptions(
            material.Server,
            material.Ca,
            new CertificateIdentity(CertificateIdentityKind.DnsName, "server.lab"),
            clientId => new CertificateIdentity(CertificateIdentityKind.Uri, ExpectedClientUri(clientId)),
            timeout);
        var server = new TcpControlServer(
            registry,
            telemetry,
            tcpPort: 0,
            bindAddress: IPAddress.Loopback,
            maxConnections: 4,
            handshakeTimeoutMs: 2_000,
            sendTimeoutMs: 2_000,
            pingIntervalMs: 500,
            pongTimeoutMs: 2_000,
            tlsOptions: options);
        await server.StartAsync(CancellationToken.None);
        return server;
    }

    private static TcpClientAgent CreateAgent(
        int port,
        TlsMaterial material,
        string clientId,
        CertificateIdentity? expectedServerIdentity = null)
    {
        var options = new TcpTlsClientOptions(
            material.Client,
            material.Ca,
            new CertificateIdentity(CertificateIdentityKind.Uri, $"urn:phongmay:agent:{material.ClientIdentity}"),
            expectedServerIdentity ?? new CertificateIdentity(CertificateIdentityKind.DnsName, "server.lab"),
            "server.lab",
            TimeSpan.FromSeconds(2));
        var agent = new TcpClientAgent(
            clientId,
            "TLS-TEST-PC",
            "test",
            "127.0.0.1",
            isSimulated: true,
            sendTimeoutMs: 2_000,
            inboundLivenessTimeoutMs: 5_000,
            tlsOptions: options);
        agent.UpdateDiscoveredServer("127.0.0.1", port);
        return agent;
    }

    private static bool ValidateServer(
        object sender,
        X509Certificate? certificate,
        X509Chain? chain,
        SslPolicyErrors errors)
    {
        return certificate is X509Certificate2 peer
            && CertificateLoader.ValidatePeerCertificate(
                peer,
                CertificateRole.Server,
                new CertificateIdentity(CertificateIdentityKind.DnsName, "server.lab")).IsValid;
    }

    private static async Task StopAgentAsync(TcpClientAgent agent, CancellationTokenSource stop, Task run)
    {
        stop.Cancel();
        await run.WaitAsync(Wait);
        Assert.False(agent.HasActiveConnectionForTest);
        Assert.Equal(0, agent.LiveSessionTaskCountForTest);
    }

    internal sealed class TlsMaterial : IDisposable
    {
        private TlsMaterial(
            X509Certificate2 ca,
            X509Certificate2 server,
            X509Certificate2 client,
            string clientIdentity)
        {
            Ca = ca;
            Server = server;
            Client = client;
            ClientIdentity = clientIdentity;
        }

        public X509Certificate2 Ca { get; }
        public X509Certificate2 Server { get; }
        public X509Certificate2 Client { get; }
        public string ClientIdentity { get; }

        public static TlsMaterial Create(string clientIdentity)
        {
            var now = DateTimeOffset.UtcNow;
            X509Certificate2 ca = CreateCa(now);
            X509Certificate2 server = CreateLeaf(
                ca,
                CertificateRole.Server,
                new CertificateIdentity(CertificateIdentityKind.DnsName, "server.lab"),
                now);
            X509Certificate2 client = CreateLeaf(
                ca,
                CertificateRole.Agent,
                new CertificateIdentity(CertificateIdentityKind.Uri, $"urn:phongmay:agent:{clientIdentity}"),
                now);
            return new TlsMaterial(ca, server, client, clientIdentity);
        }

        public void Dispose()
        {
            Client.Dispose();
            Server.Dispose();
            Ca.Dispose();
        }

        private static X509Certificate2 CreateCa(DateTimeOffset now)
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=P3a loopback CA", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
            return request.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));
        }

        internal static X509Certificate2 CreateLeaf(
            X509Certificate2 ca,
            CertificateRole role,
            CertificateIdentity identity,
            DateTimeOffset now)
        {
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=P3a loopback leaf", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var san = new SubjectAlternativeNameBuilder();
            if (identity.Kind == CertificateIdentityKind.DnsName)
            {
                san.AddDnsName(identity.Value);
            }
            else if (identity.Kind == CertificateIdentityKind.Uri)
            {
                san.AddUri(new Uri(identity.Value, UriKind.Absolute));
            }
            else
            {
                san.AddIpAddress(IPAddress.Parse(identity.Value));
            }

            request.CertificateExtensions.Add(san.Build());
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
                new OidCollection
                {
                    new(role == CertificateRole.Server
                        ? "1.3.6.1.5.5.7.3.1"
                        : "1.3.6.1.5.5.7.3.2")
                },
                critical: true));
            using var issued = request.Create(
                ca,
                now.AddMinutes(-5),
                now.AddHours(1),
                RandomNumberGenerator.GetBytes(16));
            return issued.CopyWithPrivateKey(key);
        }
    }
}

using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Common.Security;
using QuanLyPhongMay.Server.State;
using QuanLyPhongMay.Server.TcpServer;
using static QuanLyPhongMay.Tests.TcpTestHarness;

namespace QuanLyPhongMay.Tests;

public sealed class TcpTlsNegativeCertificateTests
{
    [Fact]
    public async Task WrongClientEku_IsRejectedBeforeRegistryRegistration()
    {
        using var material = TcpTlsLoopbackIntegrationTests.TlsMaterial.Create("wrong-eku");
        using X509Certificate2 wrongEku = CreateClientCertificate(
            material.Ca,
            "wrong-eku",
            CertificateRole.Server,
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddHours(1));

        await AssertRejectedBeforeRegistryAsync(material, wrongEku, "wrong-eku");
    }

    [Fact]
    public async Task ExpiredClientCertificate_IsRejectedBeforeRegistryRegistration()
    {
        using var material = TcpTlsLoopbackIntegrationTests.TlsMaterial.Create("expired");
        using X509Certificate2 expired = CreateClientCertificate(
            material.Ca,
            "expired",
            CertificateRole.Agent,
            DateTimeOffset.UtcNow.AddHours(-12),
            DateTimeOffset.UtcNow.AddHours(-1));

        await AssertRejectedBeforeRegistryAsync(material, expired, "expired");
    }

    private static async Task AssertRejectedBeforeRegistryAsync(
        TcpTlsLoopbackIntegrationTests.TlsMaterial material,
        X509Certificate2 clientCertificate,
        string clientId)
    {
        var registry = new WorkstationRegistry();
        var telemetry = new TelemetryService();
        TcpControlServer server = await StartServerAsync(registry, telemetry, material);

        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, server.BoundPort);
            using var ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false, ValidateServer);
            bool closed = false;
            bool authenticated = false;

            try
            {
                using var authCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await ssl.AuthenticateAsClientAsync(
                    new SslClientAuthenticationOptions
                    {
                        TargetHost = "server.lab",
                        ClientCertificates = new X509CertificateCollection { clientCertificate },
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                        RemoteCertificateValidationCallback = ValidateServer
                    },
                    authCts.Token);
                authenticated = true;
            }
            catch (AuthenticationException)
            {
                closed = true;
            }
            catch (IOException)
            {
                closed = true;
            }
            catch (SocketException)
            {
                closed = true;
            }

            if (authenticated)
            {
                long timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var handshake = new HandshakePayload
                {
                    ClientId = clientId,
                    Hostname = "TLS-NEGATIVE-PC",
                    OsDescription = "Test",
                    IsSimulated = true,
                    TimestampUnixMs = timestamp,
                    AuthTag = PacketAuthHelper.ComputeTag(
                        QuanLyPhongMayRuntimeConfig.Current.ClusterKey,
                        clientId,
                        "TLS-NEGATIVE-PC",
                        timestamp.ToString())
                };

                try
                {
                    PacketEnvelope packet = PacketEnvelope.FromJson(PacketType.Handshake, handshake);
                    await PacketFramer.WriteFrameAsync(ssl, packet.Type, packet.Payload, CancellationToken.None);
                }
                catch (IOException)
                {
                    closed = true;
                }
                catch (SocketException)
                {
                    closed = true;
                }

                if (!closed)
                {
                    using var readCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    try
                    {
                        closed = await ssl.ReadAsync(new byte[1], readCts.Token) == 0;
                    }
                    catch (OperationCanceledException)
                    {
                        closed = true;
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
            }

            Assert.True(closed, "Server phải đóng certificate Agent sai role hoặc hết hạn");
            Assert.Null(registry.GetById(clientId));
        }
        finally
        {
            await StopServerAsync(server);
        }
    }

    private static async Task<TcpControlServer> StartServerAsync(
        WorkstationRegistry registry,
        TelemetryService telemetry,
        TcpTlsLoopbackIntegrationTests.TlsMaterial material)
    {
        var options = new TcpTlsServerOptions(
            material.Server,
            material.Ca,
            new CertificateIdentity(CertificateIdentityKind.DnsName, "server.lab"),
            clientId => new CertificateIdentity(CertificateIdentityKind.Uri, $"urn:phongmay:agent:{clientId}"),
            TimeSpan.FromSeconds(2));
        var server = new TcpControlServer(
            registry,
            telemetry,
            tcpPort: 0,
            bindAddress: IPAddress.Loopback,
            handshakeTimeoutMs: 2_000,
            sendTimeoutMs: 2_000,
            pingIntervalMs: 500,
            pongTimeoutMs: 2_000,
            tlsOptions: options);
        await server.StartAsync(CancellationToken.None);
        return server;
    }

    private static X509Certificate2 CreateClientCertificate(
        X509Certificate2 ca,
        string clientId,
        CertificateRole role,
        DateTimeOffset notBefore,
        DateTimeOffset notAfter)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=P3a negative client", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddUri(new Uri($"urn:phongmay:agent:{clientId}", UriKind.Absolute));
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection
            {
                new(role == CertificateRole.Server
                    ? "1.3.6.1.5.5.7.3.1"
                    : "1.3.6.1.5.5.7.3.2")
            },
            critical: true));
        using X509Certificate2 issued = request.Create(
            ca,
            notBefore,
            notAfter,
            RandomNumberGenerator.GetBytes(16));
        return issued.CopyWithPrivateKey(key);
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
}

using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using QuanLyPhongMay.Common.Security;

namespace QuanLyPhongMay.Tests;

public sealed class SecurityStartupLoaderTests
{
    [Fact]
    public void DevelopmentStartupIsLoopbackAndDoesNotCreateTlsOptions()
    {
        var config = new QuanLyPhongMayRuntimeConfig
        {
            SecurityProfile = "dev",
            BindHost = "127.0.0.1"
        };

        ServerSecurityStartupOptions loaded = SecurityStartupLoader.LoadServer(config);

        Assert.Equal(SecurityProfileMode.Development, loaded.Profile);
        Assert.True(IPAddress.IsLoopback(loaded.BindAddress));
        Assert.Null(loaded.TcpTls);
        Assert.Null(loaded.HttpsCertificate);
        Assert.True(loaded.EnableSimulator);
    }

    [Fact]
    public void DevelopmentAgentManualTargetMustBeLoopback()
    {
        Assert.Throws<InvalidOperationException>(
            () => SecurityStartupLoader.ValidateManualAgentTarget("dev", "192.168.1.50"));

        SecurityStartupLoader.ValidateManualAgentTarget("dev", "127.0.0.1");
        SecurityStartupLoader.ValidateManualAgentTarget("lan", "192.168.1.50");
    }

    [Theory]
    [InlineData("", "127.0.0.1")]
    [InlineData("prod", "127.0.0.1")]
    [InlineData("dev", "0.0.0.0")]
    public void InvalidProfileOrDevBindFailsBeforeStartup(string profile, string bindHost)
    {
        var config = new QuanLyPhongMayRuntimeConfig
        {
            SecurityProfile = profile,
            BindHost = bindHost
        };

        Assert.Throws<InvalidOperationException>(() => SecurityStartupLoader.LoadServer(config));
    }

    [Fact]
    public void LanMissingKeyCertificateAndIdentityFailsClosed()
    {
        var config = new QuanLyPhongMayRuntimeConfig
        {
            SecurityProfile = "lan",
            BindHost = "0.0.0.0"
        };

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => SecurityStartupLoader.LoadServer(config));

        Assert.Contains("cluster key", error.Message);
        Assert.Contains("CA certificate path", error.Message);
        Assert.Contains("certificate path", error.Message);
        Assert.Contains("private key path", error.Message);
        Assert.Contains("expected identity", error.Message);
    }

    [Fact]
    public void LanConfiguredPathsThatCannotLoadFailBeforeListener()
    {
        var config = new QuanLyPhongMayRuntimeConfig
        {
            SecurityProfile = "lan",
            BindHost = "0.0.0.0",
            ClusterKey = "startup-test-key",
            CaCertificatePath = Path.Combine(Path.GetTempPath(), "qpm-ca-missing.pem"),
            ServerCertificatePath = Path.Combine(Path.GetTempPath(), "qpm-server-missing.pem"),
            ServerPrivateKeyPath = Path.Combine(Path.GetTempPath(), "qpm-server-missing.key.pem"),
            ServerIdentityType = "dns",
            ServerIdentity = "server.lab"
        };

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => SecurityStartupLoader.LoadServer(config));

        Assert.Contains("CA certificate", error.Message);
    }

    [Fact]
    public void LanCustomAgentIdentityMismatchFailsBeforeCertificateLoad()
    {
        var config = new QuanLyPhongMayRuntimeConfig
        {
            SecurityProfile = "lan",
            BindHost = "127.0.0.1",
            ClusterKey = "startup-test-key",
            CaCertificatePath = Path.Combine(Path.GetTempPath(), "qpm-agent-ca-missing.pem"),
            AgentCertificatePath = Path.Combine(Path.GetTempPath(), "qpm-agent-missing.pem"),
            AgentPrivateKeyPath = Path.Combine(Path.GetTempPath(), "qpm-agent-missing.key.pem"),
            AgentIdentityType = "uri",
            AgentIdentity = "urn:phongmay:custom:agent-01",
            ExpectedServerIdentityType = "dns",
            ExpectedServerIdentity = "server.lab"
        };

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => SecurityStartupLoader.LoadAgent(config, "agent-01"));

        Assert.Contains("URI 'urn:phongmay:agent:agent-01'", error.Message);
        Assert.DoesNotContain("CA certificate", error.Message);
    }

    [Fact]
    public void LanDefaultAgentIdentityUsesCanonicalUriBeforeCertificateLoad()
    {
        var config = new QuanLyPhongMayRuntimeConfig
        {
            SecurityProfile = "lan",
            BindHost = "127.0.0.1",
            ClusterKey = "startup-test-key",
            CaCertificatePath = Path.Combine(Path.GetTempPath(), "qpm-agent-default-ca-missing.pem"),
            AgentCertificatePath = Path.Combine(Path.GetTempPath(), "qpm-agent-default-missing.pem"),
            AgentPrivateKeyPath = Path.Combine(Path.GetTempPath(), "qpm-agent-default.key.pem"),
            AgentIdentityType = "uri",
            AgentIdentity = string.Empty,
            ExpectedServerIdentityType = "dns",
            ExpectedServerIdentity = "server.lab"
        };

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => SecurityStartupLoader.LoadAgent(config, "agent-default"));

        Assert.Contains("CA certificate", error.Message);
    }

    [Fact]
    public void LanAgentIdentityWrongKindFailsBeforeCertificateLoad()
    {
        var config = new QuanLyPhongMayRuntimeConfig
        {
            SecurityProfile = "lan",
            BindHost = "127.0.0.1",
            ClusterKey = "startup-test-key",
            CaCertificatePath = Path.Combine(Path.GetTempPath(), "qpm-agent-kind-ca-missing.pem"),
            AgentCertificatePath = Path.Combine(Path.GetTempPath(), "qpm-agent-kind-missing.pem"),
            AgentPrivateKeyPath = Path.Combine(Path.GetTempPath(), "qpm-agent-kind.key.pem"),
            AgentIdentityType = "dns",
            AgentIdentity = "urn:phongmay:agent:agent-kind",
            ExpectedServerIdentityType = "dns",
            ExpectedServerIdentity = "server.lab"
        };

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => SecurityStartupLoader.LoadAgent(config, "agent-kind"));

        Assert.Contains("URI 'urn:phongmay:agent:agent-kind'", error.Message);
        Assert.DoesNotContain("CA certificate", error.Message);
    }

    [Fact]
    public async Task LanStartupCertificateCanBackAnActualHttpsLoopbackHost()
    {
        var now = DateTimeOffset.UtcNow;
        using var ca = CreateCa(now);
        using var server = CreateServer(ca, now);
        using var temp = new TemporaryDirectory();
        string caPath = Path.Combine(temp.Path, "ca.pem");
        string certPath = Path.Combine(temp.Path, "server.pem");
        string keyPath = Path.Combine(temp.Path, "server.key.pem");
        File.WriteAllText(caPath, Pem("CERTIFICATE", ca.Export(X509ContentType.Cert)));
        File.WriteAllText(certPath, Pem("CERTIFICATE", server.Export(X509ContentType.Cert)));
        using (RSA key = server.GetRSAPrivateKey()!)
        {
            File.WriteAllText(keyPath, Pem("PRIVATE KEY", key.ExportPkcs8PrivateKey()));
        }

        var config = new QuanLyPhongMayRuntimeConfig
        {
            SecurityProfile = "lan",
            BindHost = "127.0.0.1",
            ClusterKey = "startup-test-key",
            CaCertificatePath = caPath,
            ServerCertificatePath = certPath,
            ServerPrivateKeyPath = keyPath,
            ServerIdentityType = "dns",
            ServerIdentity = "server.lab"
        };
        ServerSecurityStartupOptions security = SecurityStartupLoader.LoadServer(config);
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(SecurityStartupLoaderTests).Assembly.GetName().Name,
            EnvironmentName = "Testing"
        });
        builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(security.HttpsCertificate!)));
        WebApplication app = builder.Build();
        app.MapGet("/health", () => Results.Ok(new { ok = true }));
        try
        {
            await app.StartAsync();
            using var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (_, certificate, _, _) =>
                    certificate is X509Certificate2 peer
                    && CertificateLoader.ValidatePeerCertificate(
                        peer,
                        CertificateRole.Server,
                        new CertificateIdentity(CertificateIdentityKind.DnsName, "server.lab")).IsValid
                    && CertificateLoader.IsTrustedBy(peer, ca)
            };
            using var client = new HttpClient(handler);
            HttpResponseMessage response = await client.GetAsync(new Uri(app.Urls.Single() + "/health"));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private static string Pem(string label, byte[] bytes) => new(PemEncoding.Write(label, bytes));

    private static X509Certificate2 CreateCa(DateTimeOffset now)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=P3b startup CA", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        return request.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));
    }

    private static X509Certificate2 CreateServer(X509Certificate2 ca, DateTimeOffset now)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=server.lab", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("server.lab");
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, critical: true));
        using var issued = request.Create(ca, now.AddMinutes(-5), now.AddHours(1), RandomNumberGenerator.GetBytes(16));
        return issued.CopyWithPrivateKey(key);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory() => Path = Directory.CreateTempSubdirectory("qpm-startup-").FullName;
        public string Path { get; }
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}

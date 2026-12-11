using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using QuanLyPhongMay.Common.Security;

namespace QuanLyPhongMay.Tests;

public sealed class SecurityProfileAndCertificateLoaderTests
{
    [Fact]
    public void ProfileValidationRejectsUnknownProfileAndNonLoopbackDev()
    {
        var unknown = SecurityProfileValidator.Validate(new SecurityProfileConfig("prod", "127.0.0.1"));
        var devOnLan = SecurityProfileValidator.Validate(new SecurityProfileConfig("dev", "192.168.1.20"));
        var devOnIpv6Loopback = SecurityProfileValidator.Validate(new SecurityProfileConfig("dev", "::1"));
        var devOnLocalhost = SecurityProfileValidator.Validate(new SecurityProfileConfig("dev", "localhost"));

        Assert.False(unknown.IsValid);
        Assert.Contains("'dev' or 'lan'", unknown.Errors.Single());
        Assert.False(devOnLan.IsValid);
        Assert.Contains("loopback", devOnLan.Errors.Single());
        Assert.True(devOnIpv6Loopback.IsValid);
        Assert.True(devOnLocalhost.IsValid);
        Assert.True(SecurityProfileValidator.TryParse("LAN", out var mode));
        Assert.Equal(SecurityProfileMode.Lan, mode);
    }

    [Fact]
    public void LanProfileRequiresKeyTrustCertificateAndIdentity()
    {
        var result = SecurityProfileValidator.Validate(new SecurityProfileConfig("lan", "0.0.0.0"));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("cluster key"));
        Assert.Contains(result.Errors, error => error.Contains("CA certificate path"));
        Assert.Contains(result.Errors, error => error.Contains("certificate path"));
        Assert.Contains(result.Errors, error => error.Contains("private key path"));
        Assert.Contains(result.Errors, error => error.Contains("expected identity"));
    }

    [Fact]
    public void LoaderReadsPemIdentityAndBuildsChainAgainstExplicitCa()
    {
        var now = DateTimeOffset.UtcNow;
        using var ca = CreateCertificateAuthority(now);
        using var leaf = CreateLeaf(ca, CertificateRole.Server, "server.lab", now.AddMinutes(-5), now.AddHours(1));
        using var temp = new TemporaryDirectory();
        var certPath = Path.Combine(temp.Path, "server.pem");
        var keyPath = Path.Combine(temp.Path, "server.key.pem");
        var caPath = Path.Combine(temp.Path, "ca.pem");

        File.WriteAllText(certPath, new string(PemEncoding.Write("CERTIFICATE", leaf.Export(X509ContentType.Cert))));
        using (var key = leaf.GetRSAPrivateKey())
        {
            Assert.NotNull(key);
            File.WriteAllText(keyPath, new string(PemEncoding.Write("PRIVATE KEY", key!.ExportPkcs8PrivateKey())));
        }
        File.WriteAllText(caPath, new string(PemEncoding.Write("CERTIFICATE", ca.Export(X509ContentType.Cert))));

        using var loaded = CertificateLoader.LoadIdentity(certPath, keyPath);
        using var trustAnchor = CertificateLoader.LoadTrustAnchor(caPath);
        var validation = CertificateLoader.Validate(loaded, CertificateRole.Server, "server.lab", now);

        Assert.True(validation.IsValid, string.Join("; ", validation.Errors));
        Assert.True(CertificateLoader.IsTrustedBy(loaded, trustAnchor));
    }

    [Fact]
    public void CertificateValidationRequiresPrivateKeyValidityRoleEkuAndIdentity()
    {
        var now = DateTimeOffset.UtcNow;
        using var ca = CreateCertificateAuthority(now);
        using var server = CreateLeaf(ca, CertificateRole.Server, "server.lab", now.AddMinutes(-5), now.AddHours(1));
        using var publicOnly = new X509Certificate2(server.Export(X509ContentType.Cert));
        using var expired = CreateLeaf(ca, CertificateRole.Server, "server.lab", now.AddHours(-2), now.AddHours(-1));
        using var caIdentity = CreateLeaf(ca, CertificateRole.Server, "server.lab", now.AddMinutes(-5), now.AddHours(1), certificateAuthority: true);

        var wrongRole = CertificateLoader.Validate(server, CertificateRole.Agent, "server.lab", now);
        var wrongIdentity = CertificateLoader.Validate(server, CertificateRole.Server, "other.lab", now);
        var missingKey = CertificateLoader.Validate(publicOnly, CertificateRole.Server, "server.lab", now);
        var outsideValidity = CertificateLoader.Validate(expired, CertificateRole.Server, "server.lab", now);
        var identityCa = CertificateLoader.Validate(caIdentity, CertificateRole.Server, "server.lab", now);

        Assert.Contains(wrongRole.Errors, error => error.Contains("client authentication EKU"));
        Assert.Contains(wrongIdentity.Errors, error => error.Contains("identity"));
        Assert.Contains(missingKey.Errors, error => error.Contains("private key"));
        Assert.Contains(outsideValidity.Errors, error => error.Contains("validity"));
        Assert.Contains(identityCa.Errors, error => error.Contains("must not be a CA"));
    }

    [Fact]
    public void TrustRejectsCertificateWhenAnchorIsNotACa()
    {
        var now = DateTimeOffset.UtcNow;
        using var ca = CreateCertificateAuthority(now);
        using var leaf = CreateLeaf(ca, CertificateRole.Server, "server.lab", now.AddMinutes(-5), now.AddHours(1));
        using var nonCa = CreateLeaf(ca, CertificateRole.Server, "not-a-ca.lab", now.AddMinutes(-5), now.AddHours(1));

        Assert.False(CertificateLoader.IsTrustedBy(leaf, nonCa));
    }

    private static X509Certificate2 CreateCertificateAuthority(DateTimeOffset now)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=QuanLyPhongMay test CA", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        return request.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));
    }

    private static X509Certificate2 CreateLeaf(
        X509Certificate2 ca,
        CertificateRole role,
        string identity,
        DateTimeOffset notBefore,
        DateTimeOffset notAfter,
        bool certificateAuthority = false)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={identity}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(identity);
        request.CertificateExtensions.Add(san.Build());
        if (certificateAuthority)
        {
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        }
        var eku = new OidCollection
        {
            new(role == CertificateRole.Server ? "1.3.6.1.5.5.7.3.1" : "1.3.6.1.5.5.7.3.2")
        };
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(eku, true));
        using var issued = request.Create(ca, notBefore.UtcDateTime, notAfter.UtcDateTime, RandomNumberGenerator.GetBytes(16));
        return issued.CopyWithPrivateKey(key);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory() => Path = Directory.CreateTempSubdirectory("qpm-p3a-").FullName;

        public string Path { get; }

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}

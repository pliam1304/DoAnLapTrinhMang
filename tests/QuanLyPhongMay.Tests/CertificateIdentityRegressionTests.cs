using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using QuanLyPhongMay.Common.Security;

namespace QuanLyPhongMay.Tests;

public sealed class CertificateIdentityRegressionTests
{
    [Fact]
    public void DnsIdentityIsCaseInsensitiveButCannotMatchAnIpSan()
    {
        var now = DateTimeOffset.UtcNow;
        using var dnsCertificate = CreateCertificate(request =>
        {
            var san = new SubjectAlternativeNameBuilder();
            san.AddDnsName("Server.Lab");
            request.CertificateExtensions.Add(san.Build());
        }, now);
        using var ipCertificate = CreateCertificate(request =>
        {
            var san = new SubjectAlternativeNameBuilder();
            san.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(san.Build());
        }, now);

        var dns = CertificateLoader.ValidatePeerCertificate(
            dnsCertificate,
            CertificateRole.Server,
            new CertificateIdentity(CertificateIdentityKind.DnsName, "server.lab"),
            now);
        var dnsAgainstIp = CertificateLoader.ValidatePeerCertificate(
            ipCertificate,
            CertificateRole.Server,
            new CertificateIdentity(CertificateIdentityKind.DnsName, "127.0.0.1"),
            now);
        var ipAgainstDns = CertificateLoader.ValidatePeerCertificate(
            dnsCertificate,
            CertificateRole.Server,
            new CertificateIdentity(CertificateIdentityKind.IpAddress, "127.0.0.1"),
            now);

        Assert.True(dns.IsValid, string.Join("; ", dns.Errors));
        Assert.False(dnsAgainstIp.IsValid);
        Assert.False(ipAgainstDns.IsValid);
    }

    [Fact]
    public void IpIdentityMatchesAddressBytesAndPeerValidationDoesNotRequirePrivateKey()
    {
        var now = DateTimeOffset.UtcNow;
        using var certificate = CreateCertificate(request =>
        {
            var san = new SubjectAlternativeNameBuilder();
            san.AddIpAddress(IPAddress.Parse("2001:db8::1"));
            request.CertificateExtensions.Add(san.Build());
        }, now);
        using var publicOnly = new X509Certificate2(certificate.Export(X509ContentType.Cert));
        var identity = new CertificateIdentity(CertificateIdentityKind.IpAddress, "2001:0DB8:0:0:0:0:0:1");

        var peer = CertificateLoader.ValidatePeerCertificate(publicOnly, CertificateRole.Server, identity, now);
        var local = CertificateLoader.ValidateLocalIdentity(publicOnly, CertificateRole.Server, identity, now);

        Assert.True(peer.IsValid, string.Join("; ", peer.Errors));
        Assert.Contains(local.Errors, error => error.Contains("private key"));
    }

    [Fact]
    public void UriIdentityUsesConservativeOrdinalComparison()
    {
        var now = DateTimeOffset.UtcNow;
        const string uri = "urn:QuanLyPhongMay:Agent:01";
        using var certificate = CreateCertificate(request =>
        {
            var san = new SubjectAlternativeNameBuilder();
            san.AddUri(new Uri(uri, UriKind.Absolute));
            request.CertificateExtensions.Add(san.Build());
        }, now, CertificateRole.Agent);

        var exact = CertificateLoader.ValidatePeerCertificate(
            certificate,
            CertificateRole.Agent,
            new CertificateIdentity(CertificateIdentityKind.Uri, uri),
            now);
        var differentCase = CertificateLoader.ValidatePeerCertificate(
            certificate,
            CertificateRole.Agent,
            new CertificateIdentity(CertificateIdentityKind.Uri, uri.ToLowerInvariant()),
            now);

        Assert.True(exact.IsValid, string.Join("; ", exact.Errors));
        Assert.False(differentCase.IsValid);
    }

    [Fact]
    public void MalformedTrailingSanDerAndInvalidRoleAreRejected()
    {
        var now = DateTimeOffset.UtcNow;
        using var malformed = CreateCertificate(request =>
        {
            // A valid one-byte DNS GeneralName followed by an unconsumed outer byte.
            request.CertificateExtensions.Add(new X509Extension(
                "2.5.29.17",
                new byte[] { 0x30, 0x03, 0x82, 0x01, 0x61, 0x00 },
                critical: false));
        }, now);
        using var valid = CreateCertificate(request =>
        {
            var san = new SubjectAlternativeNameBuilder();
            san.AddDnsName("server.lab");
            request.CertificateExtensions.Add(san.Build());
        }, now);

        var malformedResult = CertificateLoader.ValidatePeerCertificate(
            malformed,
            CertificateRole.Server,
            new CertificateIdentity(CertificateIdentityKind.DnsName, "a"),
            now);
        var invalidRole = CertificateLoader.ValidatePeerCertificate(
            valid,
            (CertificateRole)99,
            new CertificateIdentity(CertificateIdentityKind.DnsName, "server.lab"),
            now);

        Assert.Contains(malformedResult.Errors, error => error.Contains("malformed"));
        Assert.Contains(invalidRole.Errors, error => error.Contains("role is invalid"));
    }

    [Fact]
    public void UnknownGeneralNameIsIgnoredAndInvalidIdentityInputsFailClosed()
    {
        var now = DateTimeOffset.UtcNow;
        using var unknown = CreateCertificate(request =>
        {
            // A valid, unsupported otherName GeneralName must not become an identity match.
            var san = new SubjectAlternativeNameBuilder();
            san.AddUserPrincipalName("user@lab");
            request.CertificateExtensions.Add(san.Build());
        }, now);

        var unknownResult = CertificateLoader.ValidatePeerCertificate(
            unknown,
            CertificateRole.Server,
            new CertificateIdentity(CertificateIdentityKind.DnsName, "server.lab"),
            now);
        var nullValue = CertificateLoader.ValidatePeerCertificate(
            unknown,
            CertificateRole.Server,
            new CertificateIdentity(CertificateIdentityKind.DnsName, null!),
            now);
        var invalidKind = CertificateLoader.ValidatePeerCertificate(
            unknown,
            CertificateRole.Server,
            new CertificateIdentity((CertificateIdentityKind)99, "server.lab"),
            now);

        Assert.Contains(unknownResult.Errors, error => error.Contains("identity does not match"));
        Assert.Contains(nullValue.Errors, error => error.Contains("identity does not match"));
        Assert.Contains(invalidKind.Errors, error => error.Contains("identity kind is invalid"));
    }

    [Fact]
    public void CustomRootTrustRejectsLeafSignedByAnotherCa()
    {
        var now = DateTimeOffset.UtcNow;
        using var trustedCa = CreateCertificateAuthority(now);
        using var otherCa = CreateCertificateAuthority(now);
        using var leaf = CreateLeaf(
            otherCa,
            CertificateRole.Server,
            "server.lab",
            now.AddMinutes(-5),
            now.AddHours(1));

        Assert.False(CertificateLoader.IsTrustedBy(leaf, trustedCa));
    }

    private static X509Certificate2 CreateCertificateAuthority(DateTimeOffset now)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=P3a identity test CA",
            key,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign,
            critical: true));
        return request.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));
    }

    private static X509Certificate2 CreateLeaf(
        X509Certificate2 ca,
        CertificateRole role,
        string identity,
        DateTimeOffset notBefore,
        DateTimeOffset notAfter)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={identity}",
            key,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(identity);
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
            notBefore.UtcDateTime,
            notAfter.UtcDateTime,
            RandomNumberGenerator.GetBytes(16));
        return issued.CopyWithPrivateKey(key);
    }

    private static X509Certificate2 CreateCertificate(
        Action<CertificateRequest> addSan,
        DateTimeOffset now,
        CertificateRole role = CertificateRole.Server)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=P3a identity test",
            key,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        addSan(request);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection
            {
                new(role == CertificateRole.Server
                    ? "1.3.6.1.5.5.7.3.1"
                    : "1.3.6.1.5.5.7.3.2")
            },
            critical: true));
        return request.CreateSelfSigned(now.AddMinutes(-5), now.AddHours(1));
    }
}

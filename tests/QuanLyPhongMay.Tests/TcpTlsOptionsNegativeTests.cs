using QuanLyPhongMay.Common.Security;

namespace QuanLyPhongMay.Tests;

public sealed class TcpTlsOptionsNegativeTests
{
    [Theory]
    [InlineData((int)CertificateIdentityKind.DnsName, null)]
    [InlineData(99, "server.lab")]
    [InlineData((int)CertificateIdentityKind.IpAddress, "not-an-ip")]
    [InlineData((int)CertificateIdentityKind.Uri, "not-an-absolute-uri")]
    public void ValidateClient_RejectsMalformedExpectedServerIdentity(int kind, string? value)
    {
        var options = new TcpTlsClientOptions(
            null!,
            null!,
            new CertificateIdentity(CertificateIdentityKind.Uri, "urn:phongmay:agent:test"),
            new CertificateIdentity((CertificateIdentityKind)kind, value!),
            "server.lab",
            TimeSpan.FromSeconds(1));

        Assert.Throws<ArgumentException>(() => TcpTlsOptionsValidator.ValidateClient(options));
    }

    [Fact]
    public void ValidateClient_RejectsNonPositiveHandshakeTimeout()
    {
        var options = new TcpTlsClientOptions(
            null!,
            null!,
            new CertificateIdentity(CertificateIdentityKind.Uri, "urn:phongmay:agent:test"),
            new CertificateIdentity(CertificateIdentityKind.DnsName, "server.lab"),
            "server.lab",
            TimeSpan.Zero);

        Assert.Throws<ArgumentOutOfRangeException>(() => TcpTlsOptionsValidator.ValidateClient(options));
    }
}

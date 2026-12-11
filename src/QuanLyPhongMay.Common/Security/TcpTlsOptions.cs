using System.Security.Cryptography.X509Certificates;
using System.Net;

namespace QuanLyPhongMay.Common.Security;

/// <summary>Opt-in server-side TLS material for the TCP control/JPEG stream.</summary>
public sealed record TcpTlsServerOptions(
    X509Certificate2 ServerCertificate,
    X509Certificate2 TrustAnchor,
    CertificateIdentity ServerIdentity,
    Func<string, CertificateIdentity?> ExpectedClientIdentity,
    TimeSpan HandshakeTimeout);

/// <summary>Opt-in agent-side TLS material for the TCP control/JPEG stream.</summary>
public sealed record TcpTlsClientOptions(
    X509Certificate2 ClientCertificate,
    X509Certificate2 TrustAnchor,
    CertificateIdentity ClientIdentity,
    CertificateIdentity ExpectedServerIdentity,
    string TargetHost,
    TimeSpan HandshakeTimeout);

public static class TcpTlsOptionsValidator
{
    public static void ValidateServer(TcpTlsServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ValidateTimeout(options.HandshakeTimeout);
        ArgumentNullException.ThrowIfNull(options.ExpectedClientIdentity);
        ValidateIdentityShape(options.ServerIdentity, nameof(options.ServerIdentity));
        ValidateCertificate(
            options.ServerCertificate,
            CertificateRole.Server,
            options.ServerIdentity,
            options.TrustAnchor,
            "server");
    }

    public static void ValidateClient(TcpTlsClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ValidateTimeout(options.HandshakeTimeout);
        if (string.IsNullOrWhiteSpace(options.TargetHost))
        {
            throw new ArgumentException("TLS target host is required", nameof(options));
        }

        ValidateIdentityShape(options.ClientIdentity, nameof(options.ClientIdentity));
        ValidateIdentityShape(options.ExpectedServerIdentity, nameof(options.ExpectedServerIdentity));
        ValidateCertificate(
            options.ClientCertificate,
            CertificateRole.Agent,
            options.ClientIdentity,
            options.TrustAnchor,
            "client");
    }

    private static void ValidateCertificate(
        X509Certificate2 certificate,
        CertificateRole role,
        CertificateIdentity identity,
        X509Certificate2 trustAnchor,
        string label)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        ArgumentNullException.ThrowIfNull(trustAnchor);

        CertificateValidationResult local = CertificateLoader.ValidateLocalIdentity(certificate, role, identity);
        if (!local.IsValid)
        {
            throw new ArgumentException(
                $"Invalid TLS {label} certificate: {string.Join("; ", local.Errors)}");
        }

        if (!CertificateLoader.IsTrustedBy(certificate, trustAnchor))
        {
            throw new ArgumentException($"TLS {label} certificate is not trusted by the configured CA");
        }
    }

    private static void ValidateTimeout(TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "TLS handshake timeout must be positive");
        }
    }

    private static void ValidateIdentityShape(CertificateIdentity identity, string parameterName)
    {
        if (!Enum.IsDefined(typeof(CertificateIdentityKind), identity.Kind)
            || string.IsNullOrWhiteSpace(identity.Value))
        {
            throw new ArgumentException("TLS certificate identity kind and value are required", parameterName);
        }

        if (identity.Kind == CertificateIdentityKind.IpAddress
            && !IPAddress.TryParse(identity.Value, out _))
        {
            throw new ArgumentException("TLS IP identity is malformed", parameterName);
        }

        if (identity.Kind == CertificateIdentityKind.Uri
            && !Uri.TryCreate(identity.Value, UriKind.Absolute, out _))
        {
            throw new ArgumentException("TLS URI identity is malformed", parameterName);
        }
    }
}

using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace QuanLyPhongMay.Common.Security;

public sealed record ServerSecurityStartupOptions(
    SecurityProfileMode Profile,
    IPAddress BindAddress,
    TcpTlsServerOptions? TcpTls,
    X509Certificate2? HttpsCertificate,
    bool EnableSimulator);

public sealed record AgentSecurityStartupOptions(
    SecurityProfileMode Profile,
    TcpTlsClientOptions? TcpTls);

/// <summary>
/// Loads and validates security material before a host/listener is created. It never logs certificate
/// contents or private keys; certificate objects remain owned by the process options for its lifetime.
/// </summary>
public static class SecurityStartupLoader
{
    public static void ValidateManualAgentTarget(string? profileValue, string? target)
    {
        if (string.IsNullOrWhiteSpace(target)
            || !SecurityProfileValidator.TryParse(profileValue, out SecurityProfileMode profile)
            || profile != SecurityProfileMode.Development)
        {
            return;
        }

        if (!IPAddress.TryParse(target.Trim(), out IPAddress? address) || !IPAddress.IsLoopback(address))
        {
            throw new InvalidOperationException(
                "Development security profile permits only a loopback manual Agent server target");
        }
    }

    public static ServerSecurityStartupOptions LoadServer(QuanLyPhongMayRuntimeConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        SecurityProfileMode profile = ParseAndValidateProfile(config, config.ServerCertificatePath, config.ServerPrivateKeyPath, config.ServerIdentity);
        IPAddress bindAddress = ParseBindAddress(config.BindHost);

        if (profile == SecurityProfileMode.Development)
        {
            return new(profile, bindAddress, null, null, EnableSimulator: true);
        }

        X509Certificate2 ca = LoadCa(config.CaCertificatePath);
        X509Certificate2 serverCertificate = LoadIdentity(config.ServerCertificatePath, config.ServerPrivateKeyPath, "server");
        CertificateIdentity serverIdentity = ParseIdentity(config.ServerIdentityType, config.ServerIdentity, "server identity");
        var tls = new TcpTlsServerOptions(
            serverCertificate,
            ca,
            serverIdentity,
            clientId => new CertificateIdentity(
                CertificateIdentityKind.Uri,
                $"urn:phongmay:agent:{clientId}"),
            TimeSpan.FromMilliseconds(config.TlsHandshakeTimeoutMs));
        TcpTlsOptionsValidator.ValidateServer(tls);
        return new(profile, bindAddress, tls, serverCertificate, EnableSimulator: false);
    }

    public static AgentSecurityStartupOptions LoadAgent(
        QuanLyPhongMayRuntimeConfig config,
        string clientId)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new ArgumentException("clientId is required", nameof(clientId));
        }

        SecurityProfileMode profile = ParseAndValidateProfile(
            config,
            config.AgentCertificatePath,
            config.AgentPrivateKeyPath,
            config.ExpectedServerIdentity);
        if (profile == SecurityProfileMode.Development)
        {
            return new(profile, null);
        }

        // The server currently has no identity manifest: it maps every ClientId
        // to this canonical URI. Reject a custom value before loading material
        // or opening a connection instead of accepting a configuration that can
        // never complete the server-side mTLS identity check.
        string expectedAgentIdentity = DefaultAgentIdentity(clientId);
        if (!string.Equals(config.AgentIdentityType.Trim(), "uri", StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(config.AgentIdentity)
            && !string.Equals(config.AgentIdentity.Trim(), expectedAgentIdentity, StringComparison.Ordinal))
        )
        {
            throw new InvalidOperationException(
                $"Configured agent identity must be URI '{expectedAgentIdentity}' until the server identity manifest is configured");
        }

        X509Certificate2 ca = LoadCa(config.CaCertificatePath);
        X509Certificate2 clientCertificate = LoadIdentity(config.AgentCertificatePath, config.AgentPrivateKeyPath, "agent");
        CertificateIdentity clientIdentity = ParseIdentity(
            config.AgentIdentityType,
            string.IsNullOrWhiteSpace(config.AgentIdentity)
                ? expectedAgentIdentity
                : config.AgentIdentity,
            "agent identity");
        CertificateIdentity expectedServerIdentity = ParseIdentity(
            config.ExpectedServerIdentityType,
            config.ExpectedServerIdentity,
            "expected server identity");
        var tls = new TcpTlsClientOptions(
            clientCertificate,
            ca,
            clientIdentity,
            expectedServerIdentity,
            TargetHostFor(expectedServerIdentity),
            TimeSpan.FromMilliseconds(config.TlsHandshakeTimeoutMs));
        TcpTlsOptionsValidator.ValidateClient(tls);
        return new(profile, tls);
    }

    private static string DefaultAgentIdentity(string clientId) => $"urn:phongmay:agent:{clientId}";

    private static SecurityProfileMode ParseAndValidateProfile(
        QuanLyPhongMayRuntimeConfig config,
        string certificatePath,
        string privateKeyPath,
        string expectedIdentity)
    {
        var profileConfig = new SecurityProfileConfig(
            config.SecurityProfile,
            config.BindHost,
            config.ClusterKey,
            config.CaCertificatePath,
            certificatePath,
            privateKeyPath,
            expectedIdentity);
        SecurityProfileValidationResult validation = SecurityProfileValidator.Validate(profileConfig);
        if (!validation.IsValid || !SecurityProfileValidator.TryParse(config.SecurityProfile, out SecurityProfileMode profile))
        {
            throw new InvalidOperationException(
                $"Invalid QuanLyPhongMay security startup configuration: {string.Join("; ", validation.Errors)}");
        }

        if (config.TlsHandshakeTimeoutMs < 100)
        {
            throw new InvalidOperationException("TLS handshake timeout must be at least 100 ms");
        }

        return profile;
    }

    private static IPAddress ParseBindAddress(string bindHost)
    {
        if (IPAddress.TryParse(bindHost, out IPAddress? address))
        {
            return address;
        }

        if (string.Equals(bindHost, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return IPAddress.Loopback;
        }

        throw new InvalidOperationException("Bind host must be a literal IP address for TCP startup");
    }

    private static X509Certificate2 LoadCa(string path)
    {
        try
        {
            return CertificateLoader.LoadTrustAnchor(path);
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException or IOException)
        {
            throw new InvalidOperationException("Unable to load configured CA certificate", ex);
        }
    }

    private static X509Certificate2 LoadIdentity(string certificatePath, string privateKeyPath, string label)
    {
        try
        {
            return CertificateLoader.LoadIdentity(certificatePath, privateKeyPath);
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException or IOException)
        {
            throw new InvalidOperationException($"Unable to load configured {label} certificate identity", ex);
        }
    }

    private static CertificateIdentity ParseIdentity(string type, string value, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"{label} is required");
        }

        CertificateIdentityKind kind = type.Trim().ToLowerInvariant() switch
        {
            "dns" or "dnsname" => CertificateIdentityKind.DnsName,
            "ip" or "ipaddress" => CertificateIdentityKind.IpAddress,
            "uri" => CertificateIdentityKind.Uri,
            _ => throw new InvalidOperationException($"{label} type must be dns, ip or uri")
        };
        return new(kind, value.Trim());
    }

    private static string TargetHostFor(CertificateIdentity identity) => identity.Kind switch
    {
        CertificateIdentityKind.DnsName => identity.Value,
        CertificateIdentityKind.IpAddress => identity.Value,
        // SNI is a host name, not a URI identity; the callback still checks the typed URI/SAN.
        CertificateIdentityKind.Uri => "localhost",
        _ => throw new InvalidOperationException("Unsupported expected server identity type")
    };
}

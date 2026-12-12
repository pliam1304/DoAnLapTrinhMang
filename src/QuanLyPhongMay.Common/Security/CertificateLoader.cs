using System.Formats.Asn1;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace QuanLyPhongMay.Common.Security;

public enum CertificateRole
{
    Server,
    Agent
}

public enum CertificateIdentityKind
{
    DnsName,
    IpAddress,
    Uri
}

public readonly record struct CertificateIdentity(CertificateIdentityKind Kind, string Value);

public sealed record CertificateValidationResult(IReadOnlyList<string> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

public static class CertificateLoader
{
    private const string ServerAuthenticationOid = "1.3.6.1.5.5.7.3.1";
    private const string ClientAuthenticationOid = "1.3.6.1.5.5.7.3.2";
    private const string SubjectAlternativeNameOid = "2.5.29.17";

    public static X509Certificate2 LoadIdentity(string certificatePath, string privateKeyPath)
    {
        if (string.IsNullOrWhiteSpace(certificatePath))
        {
            throw new ArgumentException("certificate path is required", nameof(certificatePath));
        }

        if (string.IsNullOrWhiteSpace(privateKeyPath))
        {
            throw new ArgumentException("private key path is required", nameof(privateKeyPath));
        }

        // CreateFromPemFile returns an ephemeral private key. SslStream on Windows Schannel
        // rejects that key with "platform does not support ephemeral keys". Re-import the
        // PEM pair through a short-lived PKCS#12 blob and persist the key in the user key store.
        using X509Certificate2 certificate = new(certificatePath);
        string privateKeyPem = File.ReadAllText(privateKeyPath);
        X509Certificate2 withKey;
        if (certificate.GetRSAPublicKey() is not null)
        {
            using RSA key = RSA.Create();
            key.ImportFromPem(privateKeyPem);
            using X509Certificate2 paired = certificate.CopyWithPrivateKey(key);
            withKey = new X509Certificate2(
                paired.Export(X509ContentType.Pkcs12),
                (string?)null,
                X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.Exportable);
        }
        else if (certificate.GetECDsaPublicKey() is not null)
        {
            using ECDsa key = ECDsa.Create();
            key.ImportFromPem(privateKeyPem);
            using X509Certificate2 paired = certificate.CopyWithPrivateKey(key);
            withKey = new X509Certificate2(
                paired.Export(X509ContentType.Pkcs12),
                (string?)null,
                X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.Exportable);
        }
        else
        {
            throw new CryptographicException("Unsupported identity certificate public key algorithm");
        }

        return withKey;
    }

    public static X509Certificate2 LoadTrustAnchor(string caCertificatePath)
    {
        if (string.IsNullOrWhiteSpace(caCertificatePath))
        {
            throw new ArgumentException("CA certificate path is required", nameof(caCertificatePath));
        }

        return new X509Certificate2(caCertificatePath);
    }

    public static CertificateValidationResult Validate(
        X509Certificate2 certificate,
        CertificateRole role,
        string expectedIdentity,
        DateTimeOffset? now = null)
        => ValidateLocalIdentity(
            certificate,
            role,
            new CertificateIdentity(CertificateIdentityKind.DnsName, expectedIdentity),
            now);

    public static CertificateValidationResult ValidateLocalIdentity(
        X509Certificate2 certificate,
        CertificateRole role,
        CertificateIdentity expectedIdentity,
        DateTimeOffset? now = null)
        => ValidateCore(certificate, role, expectedIdentity, requirePrivateKey: true, now);

    public static CertificateValidationResult ValidatePeerCertificate(
        X509Certificate2 certificate,
        CertificateRole role,
        CertificateIdentity expectedIdentity,
        DateTimeOffset? now = null)
        => ValidateCore(certificate, role, expectedIdentity, requirePrivateKey: false, now);

    private static CertificateValidationResult ValidateCore(
        X509Certificate2 certificate,
        CertificateRole role,
        CertificateIdentity expectedIdentity,
        bool requirePrivateKey,
        DateTimeOffset? now)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        var errors = new List<string>();
        var at = (now ?? DateTimeOffset.UtcNow).UtcDateTime;

        if (!Enum.IsDefined(typeof(CertificateRole), role))
        {
            errors.Add("certificate role is invalid");
        }

        if (requirePrivateKey && !certificate.HasPrivateKey)
        {
            errors.Add("certificate private key is required");
        }

        var basicConstraints = certificate.Extensions.OfType<X509BasicConstraintsExtension>().FirstOrDefault();
        if (basicConstraints?.CertificateAuthority == true)
        {
            errors.Add("identity certificate must not be a CA");
        }

        if (at < certificate.NotBefore.ToUniversalTime() || at > certificate.NotAfter.ToUniversalTime())
        {
            errors.Add("certificate is outside its validity period");
        }

        if (Enum.IsDefined(typeof(CertificateRole), role))
        {
            var requiredEku = role == CertificateRole.Server
                ? ServerAuthenticationOid
                : ClientAuthenticationOid;
            var eku = certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().FirstOrDefault();
            if (eku is null || !eku.EnhancedKeyUsages.Cast<Oid>().Any(oid => oid.Value == requiredEku))
            {
                errors.Add($"certificate is missing {(role == CertificateRole.Server ? "server" : "client")} authentication EKU");
            }
        }

        if (!Enum.IsDefined(typeof(CertificateIdentityKind), expectedIdentity.Kind))
        {
            errors.Add("certificate identity kind is invalid");
        }
        else if (!TryReadSubjectAlternativeNames(certificate, out IReadOnlyList<CertificateIdentity> subjectAlternativeNames))
        {
            errors.Add("certificate subject alternative name is malformed");
        }
        else if (!MatchesIdentity(subjectAlternativeNames, expectedIdentity))
        {
            errors.Add("certificate identity does not match expected identity");
        }

        return new(errors);
    }

    public static bool IsTrustedBy(X509Certificate2 certificate, X509Certificate2 trustAnchor)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        ArgumentNullException.ThrowIfNull(trustAnchor);

        var basicConstraints = trustAnchor.Extensions.OfType<X509BasicConstraintsExtension>().FirstOrDefault();
        if (basicConstraints?.CertificateAuthority != true)
        {
            return false;
        }

        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(trustAnchor);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return chain.Build(certificate);
    }

    private static bool TryReadSubjectAlternativeNames(
        X509Certificate2 certificate,
        out IReadOnlyList<CertificateIdentity> identities)
    {
        var names = new List<CertificateIdentity>();
        var extension = certificate.Extensions.FirstOrDefault(item => item.Oid?.Value == SubjectAlternativeNameOid);
        if (extension is null)
        {
            identities = names;
            return true;
        }

        try
        {
            var outer = new AsnReader(extension.RawData, AsnEncodingRules.DER);
            var reader = outer.ReadSequence();
            outer.ThrowIfNotEmpty();
            while (reader.HasData)
            {
                var tag = reader.PeekTag();
                if (tag.TagClass == TagClass.ContextSpecific && !tag.IsConstructed && tag.TagValue == 2)
                {
                    names.Add(new CertificateIdentity(
                        CertificateIdentityKind.DnsName,
                        reader.ReadCharacterString(
                            UniversalTagNumber.IA5String,
                            new Asn1Tag(TagClass.ContextSpecific, tag.TagValue))));
                }
                else if (tag.TagClass == TagClass.ContextSpecific && !tag.IsConstructed && tag.TagValue == 6)
                {
                    names.Add(new CertificateIdentity(
                        CertificateIdentityKind.Uri,
                        reader.ReadCharacterString(
                            UniversalTagNumber.IA5String,
                            new Asn1Tag(TagClass.ContextSpecific, tag.TagValue))));
                }
                else if (tag.TagClass == TagClass.ContextSpecific && !tag.IsConstructed && tag.TagValue == 7)
                {
                    byte[] bytes = reader.ReadOctetString(new Asn1Tag(TagClass.ContextSpecific, tag.TagValue));
                    if (bytes.Length is not (4 or 16))
                    {
                        throw new AsnContentException("IP SAN must contain 4 or 16 octets");
                    }

                    names.Add(new CertificateIdentity(CertificateIdentityKind.IpAddress, new IPAddress(bytes).ToString()));
                }
                else
                {
                    // Keep valid SAN types we do not match, but force DER validation so malformed
                    // or trailing values cannot be silently treated as an identity miss.
                    reader.ReadEncodedValue();
                }
            }
            identities = names;
            return true;
        }
        catch (Exception ex) when (ex is AsnContentException or ArgumentException)
        {
            identities = Array.Empty<CertificateIdentity>();
            return false;
        }
    }

    private static bool MatchesIdentity(
        IReadOnlyList<CertificateIdentity> subjectAlternativeNames,
        CertificateIdentity expected)
    {
        if (string.IsNullOrWhiteSpace(expected.Value))
        {
            return false;
        }

        return expected.Kind switch
        {
            CertificateIdentityKind.DnsName => subjectAlternativeNames.Any(name =>
                name.Kind == CertificateIdentityKind.DnsName
                && string.Equals(name.Value, expected.Value, StringComparison.OrdinalIgnoreCase)),
            CertificateIdentityKind.Uri => subjectAlternativeNames.Any(name =>
                name.Kind == CertificateIdentityKind.Uri
                && string.Equals(name.Value, expected.Value, StringComparison.Ordinal)),
            CertificateIdentityKind.IpAddress => MatchesIpAddress(subjectAlternativeNames, expected.Value),
            _ => false
        };
    }

    private static bool MatchesIpAddress(
        IReadOnlyList<CertificateIdentity> subjectAlternativeNames,
        string expected)
    {
        if (!IPAddress.TryParse(expected, out IPAddress? expectedAddress))
        {
            return false;
        }

        byte[] expectedBytes = expectedAddress.GetAddressBytes();
        return subjectAlternativeNames.Any(name =>
            name.Kind == CertificateIdentityKind.IpAddress
            && IPAddress.TryParse(name.Value, out IPAddress? actualAddress)
            && expectedBytes.AsSpan().SequenceEqual(actualAddress.GetAddressBytes()));
    }
}

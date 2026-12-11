using System.Net;
using System.Net.Sockets;

namespace QuanLyPhongMay.Common.Security;

public enum SecurityProfileMode
{
    Development,
    Lan
}

public sealed record SecurityProfileConfig(
    string? Profile,
    string? BindHost,
    string? ClusterKey = null,
    string? CaCertificatePath = null,
    string? CertificatePath = null,
    string? PrivateKeyPath = null,
    string? ExpectedIdentity = null);

public sealed record SecurityProfileValidationResult(IReadOnlyList<string> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

public static class SecurityProfileValidator
{
    public static SecurityProfileValidationResult Validate(SecurityProfileConfig? config)
    {
        var errors = new List<string>();
        if (config is null)
        {
            errors.Add("security profile is required");
            return new(errors);
        }

        var profile = config.Profile?.Trim().ToLowerInvariant();
        if (profile is not ("dev" or "lan"))
        {
            errors.Add("security profile must be 'dev' or 'lan'");
            return new(errors);
        }

        if (string.IsNullOrWhiteSpace(config.BindHost))
        {
            errors.Add("bind host is required");
        }
        else if (profile == "dev" && !IsLoopback(config.BindHost))
        {
            errors.Add("dev security profile requires a loopback bind host");
        }

        if (profile == "lan")
        {
            Require(config.ClusterKey, "cluster key", errors);
            Require(config.CaCertificatePath, "CA certificate path", errors);
            Require(config.CertificatePath, "certificate path", errors);
            Require(config.PrivateKeyPath, "private key path", errors);
            Require(config.ExpectedIdentity, "expected identity", errors);
        }

        return new(errors);
    }

    public static bool TryParse(string? value, out SecurityProfileMode mode)
    {
        if (string.Equals(value?.Trim(), "dev", StringComparison.OrdinalIgnoreCase))
        {
            mode = SecurityProfileMode.Development;
            return true;
        }

        if (string.Equals(value?.Trim(), "lan", StringComparison.OrdinalIgnoreCase))
        {
            mode = SecurityProfileMode.Lan;
            return true;
        }

        mode = default;
        return false;
    }

    private static void Require(string? value, string name, ICollection<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"lan security profile requires {name}");
        }
    }

    private static bool IsLoopback(string host)
    {
        var value = host.Trim();
        if (IPAddress.TryParse(value, out var address))
        {
            return IPAddress.IsLoopback(address);
        }

        // A hosts/DNS override must not turn the dev-only name into a LAN bind.
        if (!string.Equals(value, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            IPAddress[] addresses = Dns.GetHostAddresses(value);
            return addresses.Length > 0 && addresses.All(IPAddress.IsLoopback);
        }
        catch (SocketException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}

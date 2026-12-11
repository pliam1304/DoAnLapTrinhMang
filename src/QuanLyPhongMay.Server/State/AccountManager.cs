using System.Collections.Concurrent;
using System.Security.Cryptography;
using QuanLyPhongMay.Common.Security;

namespace QuanLyPhongMay.Server.State;

public sealed class UserAccount
{
    public string Username { get; init; } = string.Empty;
    internal string PasswordHash { get; set; } = string.Empty;
    public string Role { get; set; } = "Viewer"; // "Host" | "CoAdmin" | "Viewer"
    public string DisplayName { get; set; } = string.Empty;
    public string InviteToken { get; set; } = string.Empty;
    public string CreatedAtText { get; init; } = DateTime.Now.ToString("HH:mm:ss");
}

public sealed class ActiveSessionInfo
{
    public string SessionId { get; init; } = string.Empty;
    public string Username { get; init; } = string.Empty;
    public string Role { get; init; } = "Viewer";
    public string DisplayName { get; init; } = string.Empty;
    public DateTimeOffset ExpiresAtUtc { get; init; } = DateTimeOffset.UtcNow.AddHours(8);
}

/// <summary>
/// Quản lý danh sách Tài khoản truy cập từ xa (Host / CoAdmin / Viewer) và Phiên đăng nhập (Session).
/// Cho phép Máy chính (Host) cấp tài khoản + mật khẩu hoặc gửi Link mời nhanh cho các máy khác vào theo dõi / điều khiển.
/// </summary>
public sealed class AccountManager
{
    internal int CredentialFailureEntryCountForTest => _credentialFailures.Count;
    private readonly ConcurrentDictionary<string, UserAccount> _accounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ActiveSessionInfo> _sessions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (int Failures, DateTimeOffset BlockedUntil)> _credentialFailures = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _credentialGate = new();
    private static readonly TimeSpan LoginBackoff = TimeSpan.FromSeconds(30);
    private const int MaxFailuresBeforeBackoff = 5;
    private const int MaxCredentialFailureEntries = 4096;

    public AccountManager()
    {
        var cfg = QuanLyPhongMayRuntimeConfig.Current;

        // 1. Tài khoản Host chính (lấy mật khẩu từ PHONGMAY_ADMIN_PIN trong .env hoặc tự sinh)
        CreateOrUpdateAccount("admin", cfg.AdminPin, "Host", "Máy chủ Chính (Host)");

        // 2. Tạo sẵn 2 tài khoản mẫu để Host có thể gửi ngay cho đồng đội hoặc giảng viên
        string coAdminPass = RandomNumberGenerator.GetInt32(100000, 999999).ToString();
        string viewerPass = RandomNumberGenerator.GetInt32(100000, 999999).ToString();

        CreateOrUpdateAccount("coadmin", coAdminPass, "CoAdmin", "Đồng Quản trị (Nhóm)");
        CreateOrUpdateAccount("viewer", viewerPass, "Viewer", "Khách / Giảng viên (Chỉ xem)");
    }

    public UserAccount CreateOrUpdateAccount(string username, string password, string role, string? displayName = null)
    {
        username = username.Trim().ToLowerInvariant();
        string normalizedRole = NormalizeRole(role);
        string inviteToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

        var account = new UserAccount
        {
            Username = username,
            PasswordHash = HashPassword(password.Trim()),
            Role = normalizedRole,
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? username : displayName.Trim(),
            InviteToken = inviteToken,
            CreatedAtText = DateTime.Now.ToString("HH:mm:ss")
        };

        _accounts[username] = account;
        return account;
    }

    public bool RemoveAccount(string username)
    {
        if (string.Equals(username, "admin", StringComparison.OrdinalIgnoreCase))
        {
            return false; // Không cho xóa tài khoản gốc
        }

        bool removed = _accounts.TryRemove(username.Trim(), out _);
        if (removed)
        {
            foreach (var kv in _sessions.Where(s => string.Equals(s.Value.Username, username, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                _sessions.TryRemove(kv.Key, out _);
            }
        }
        return removed;
    }

    public IReadOnlyList<UserAccount> GetAllAccounts()
    {
        return _accounts.Values
            .OrderBy(a => a.Role == "Host" ? 0 : (a.Role == "CoAdmin" ? 1 : 2))
            .ThenBy(a => a.Username)
            .ToList();
    }

    public ActiveSessionInfo? AuthenticateCredentials(string username, string password)
        => AuthenticateCredentials(username, password, null);

    public ActiveSessionInfo? AuthenticateCredentials(string username, string password, string? sourceKey)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            return null;
        }

        string normalizedUsername = username.Trim().ToLowerInvariant();
        string source = string.IsNullOrWhiteSpace(sourceKey) ? "local" : sourceKey.Trim();
        string key = $"{normalizedUsername}|{source}";
        lock (_credentialGate)
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            foreach (string expiredKey in _credentialFailures
                .Where(pair => pair.Value.BlockedUntil != DateTimeOffset.MinValue && pair.Value.BlockedUntil <= now)
                .Select(pair => pair.Key)
                .ToList())
            {
                _credentialFailures.Remove(expiredKey);
            }

            if (_credentialFailures.TryGetValue(key, out var state) && state.BlockedUntil > now)
            {
                return null;
            }

            if (!_accounts.TryGetValue(normalizedUsername, out UserAccount? account)
                || !VerifyPassword(password.Trim(), account.PasswordHash))
            {
                int failures = state.Failures + 1;
                if (!_credentialFailures.ContainsKey(key) && _credentialFailures.Count >= MaxCredentialFailureEntries)
                {
                    string evictionKey = _credentialFailures
                        .OrderBy(pair => pair.Value.BlockedUntil == DateTimeOffset.MinValue ? DateTimeOffset.MinValue : pair.Value.BlockedUntil)
                        .Select(pair => pair.Key)
                        .First();
                    _credentialFailures.Remove(evictionKey);
                }
                _credentialFailures[key] = failures >= MaxFailuresBeforeBackoff
                    ? (failures, now.Add(LoginBackoff))
                    : (failures, DateTimeOffset.MinValue);
                return null;
            }

            _credentialFailures.Remove(key);
            return CreateSession(account);
        }
    }

    public ActiveSessionInfo? AuthenticateInviteToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        UserAccount? match = _accounts.Values.FirstOrDefault(a =>
            PacketAuthHelper.ConstantTimeEquals(token.Trim(), a.InviteToken));

        return match is not null ? CreateSession(match) : null;
    }

    public ActiveSessionInfo? GetSession(string? sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return null;
        }

        if (_sessions.TryGetValue(sessionId, out ActiveSessionInfo? session))
        {
            if (session.ExpiresAtUtc > DateTimeOffset.UtcNow)
            {
                return session;
            }
            _sessions.TryRemove(sessionId, out _);
        }
        return null;
    }

    public void RevokeSession(string? sessionId)
    {
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            _sessions.TryRemove(sessionId, out _);
        }
    }

    private ActiveSessionInfo CreateSession(UserAccount account)
    {
        string sessionId = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var session = new ActiveSessionInfo
        {
            SessionId = sessionId,
            Username = account.Username,
            Role = account.Role,
            DisplayName = account.DisplayName,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddHours(8)
        };
        _sessions[sessionId] = session;
        return session;
    }

    private static string NormalizeRole(string? role)
    {
        if (string.Equals(role, "Host", StringComparison.OrdinalIgnoreCase)) return "Host";
        if (string.Equals(role, "CoAdmin", StringComparison.OrdinalIgnoreCase)) return "CoAdmin";
        return "Viewer";
    }

    private static string HashPassword(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, 100_000, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2-sha256$100000${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    private static bool VerifyPassword(string password, string encoded)
    {
        string[] parts = encoded.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2-sha256" || !int.TryParse(parts[1], out int iterations))
        {
            return false;
        }

        try
        {
            byte[] salt = Convert.FromBase64String(parts[2]);
            byte[] expected = Convert.FromBase64String(parts[3]);
            byte[] actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

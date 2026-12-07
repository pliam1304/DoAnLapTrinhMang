using Nega.Common.Models;

namespace Nega.Server.TcpServer;

/// <summary>
/// Kết quả đối chiếu một ACK với sổ lệnh đang chờ phía Server.
/// </summary>
public enum PendingAckOutcome
{
    /// <summary>ACK khớp lệnh đã phát tới đúng phiên này và loại ACK chưa từng được nhận.</summary>
    Accepted,

    /// <summary>Không có lệnh nào đang chờ với cặp (ClientId, CommandId): ID giả, đã hết hạn hoặc đã bị thu hồi.</summary>
    UnknownCommand,

    /// <summary>Có lệnh nhưng nó được phát tới một phiên khác — ví dụ phiên đã bị thay thế cùng ClientId.</summary>
    WrongSession,

    /// <summary>Loại ACK không thuộc lệnh này (LOCK gửi đi nhưng ACK về UNLOCK, …).</summary>
    WrongType,

    /// <summary>Loại ACK này đã được chấp nhận trước đó cho cùng lệnh.</summary>
    Duplicate
}

/// <summary>
/// Mô tả một lệnh vừa phát để sổ theo dõi ACK: ID trên wire, các loại ACK hợp lệ và hạn hiệu lực.
/// </summary>
public sealed class PendingCommandSpec
{
    public PendingCommandSpec(
        string commandId,
        IReadOnlyList<string> expectedAckTypes,
        TimeSpan ttl,
        string? isTerminal = null)
    {
        if (string.IsNullOrWhiteSpace(commandId))
        {
            throw new ArgumentException("ID lệnh không được rỗng.", nameof(commandId));
        }

        if (expectedAckTypes is null || expectedAckTypes.Count == 0)
        {
            throw new ArgumentException("Phải có ít nhất một loại ACK hợp lệ.", nameof(expectedAckTypes));
        }

        if (ttl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ttl), ttl, "Hạn hiệu lực phải lớn hơn 0.");
        }

        if (isTerminal is not null && !expectedAckTypes.Contains(isTerminal))
        {
            throw new ArgumentException("Loại ACK kết thúc phải nằm trong bộ loại hợp lệ.", nameof(isTerminal));
        }

        CommandId = commandId;
        ExpectedAckTypes = expectedAckTypes;
        Ttl = ttl;
        IsTerminal = isTerminal;
    }

    /// <summary>ID opaque lấy nguyên từ payload trên wire — không đổi casing.</summary>
    public string CommandId { get; }

    /// <summary>Các loại ACK được coi là thuộc lệnh này (ví dụ SHUTDOWN và SHUTDOWN_COMPLETED).</summary>
    public IReadOnlyList<string> ExpectedAckTypes { get; }

    public TimeSpan Ttl { get; }

    /// <summary>
    /// Loại ACK khép lại lệnh, sau đó không còn ACK hợp lệ nào nữa. Null nghĩa là chấp nhận nhiều
    /// nhánh song song (ví dụ ALERT chỉ có một loại, hoặc lệnh khoá có LOCK/UNLOCK độc lập).
    /// </summary>
    public string? IsTerminal { get; }
}

/// <summary>
/// Sổ lệnh đang chờ ACK phía Server (P2b1). Mục đích là gate ACK trước mọi side effect:
/// một ACK chỉ được chấp nhận khi khớp ID lệnh đã phát, đúng loại, đúng ClientId và đúng
/// <b>phiên TCP</b> đã nhận lệnh.
///
/// Bất biến:
/// * Sổ có trần cứng và mỗi entry có hạn riêng, nên không tăng vô hạn khi Agent không ACK.
/// * ClientId so không phân biệt hoa/thường (khớp quy tắc dictionary của server); CommandId so
///   phân biệt hoa/thường vì nó là opaque.
/// * Mỗi loại ACK mong đợi chỉ được chấp nhận một lần cho mỗi lệnh; đủ bộ loại thì entry bị gỡ.
/// * Sổ chỉ giữ tham chiếu phiên, không giữ trạng thái nghiệp vụ.
/// </summary>
public sealed class PendingCommandLedger
{
    /// <summary>Trần số lệnh đang chờ. 1 024 entry là lựa chọn thiết kế cho phòng ~30 máy, chưa đo tải.</summary>
    public const int DefaultCapacity = 1024;

    /// <summary>
    /// Cửa sổ chờ ACK mặc định sau khi lệnh đã tới Agent. Đây không phải tổng hạn của lệnh tắt máy:
    /// caller cộng thêm thời gian countdown (tối đa 300 s) trước khi tạo <see cref="PendingCommandSpec"/>.
    /// Lựa chọn thiết kế, không phải số đo độ trễ LAN.
    /// </summary>
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromSeconds(30);

    private readonly object _gate = new();
    private readonly Dictionary<Key, Entry> _entries = new();
    private readonly Func<DateTimeOffset> _now;

    public PendingCommandLedger(int capacity = DefaultCapacity, Func<DateTimeOffset>? now = null)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "Trần sổ lệnh phải lớn hơn 0.");
        }

        Capacity = capacity;
        _now = now ?? (() => DateTimeOffset.UtcNow);
    }

    public int Capacity { get; }

    /// <summary>Số lệnh đang chờ tại thời điểm đọc. Không purge — dùng cho test và log.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>
    /// Ghi nhận một lệnh vừa được phát tới <paramref name="session"/>. Trả false khi sổ đã đầy:
    /// caller phải <b>từ chối gửi</b> thay vì gửi mà không theo dõi được ACK.
    /// </summary>
    public bool TryRegister(ClientSession session, PendingCommandSpec spec)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(spec);

        string? clientId = session.ClientId;
        if (string.IsNullOrEmpty(clientId))
        {
            return false; // phiên chưa handshake thì không có danh tính để đối chiếu ACK
        }

        lock (_gate)
        {
            DateTimeOffset now = _now();
            PurgeExpired(now);

            var key = new Key(clientId, spec.CommandId);

            // Trùng key đang sống: giữ nguyên entry/ownership cũ. Ghi đè sẽ làm ACK của phiên cũ
            // rơi vào entry mới (hoặc ngược lại) và cleanup một phiên có thể xoá lệnh của phiên kia.
            if (_entries.ContainsKey(key))
            {
                return false;
            }

            if (_entries.Count >= Capacity)
            {
                return false;
            }

            _entries[key] = new Entry(session, spec, now + spec.Ttl);
            return true;
        }
    }

    /// <summary>
    /// Đối chiếu một ACK với sổ. Chỉ khi trả <see cref="PendingAckOutcome.Accepted"/> thì caller
    /// mới được cập nhật registry/telemetry.
    /// </summary>
    public PendingAckOutcome TryAccept(ClientSession session, AckResponsePayload ack)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(ack);

        string? clientId = session.ClientId;
        if (string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(ack.CommandId))
        {
            return PendingAckOutcome.UnknownCommand;
        }

        lock (_gate)
        {
            PurgeExpired(_now());

            var key = new Key(clientId, ack.CommandId);
            if (!_entries.TryGetValue(key, out Entry? entry))
            {
                return PendingAckOutcome.UnknownCommand;
            }

            // Phiên thay thế cùng ClientId không được thừa hưởng lệnh của phiên cũ.
            if (!ReferenceEquals(entry.Session, session))
            {
                return PendingAckOutcome.WrongSession;
            }

            if (!entry.Expected.Contains(ack.CommandType))
            {
                return PendingAckOutcome.WrongType;
            }

            if (!entry.Seen.Add(ack.CommandType))
            {
                return PendingAckOutcome.Duplicate;
            }

            // Lệnh tắt máy có nhiều ACK nhưng Agent chỉ gửi một nhánh (SHUTDOWN -> SHUTDOWN_COMPLETED
            // hoặc huỷ -> CANCEL_SHUTDOWN). Gỡ khi nhánh đó đã khép lại, không chờ mọi loại trong bộ.
            if (entry.Seen.Count == entry.Expected.Count ||
                (entry.Spec.IsTerminal != null && entry.Seen.Contains(entry.Spec.IsTerminal)))
            {
                _entries.Remove(key);
            }

            return PendingAckOutcome.Accepted;
        }
    }

    /// <summary>
    /// Thu hồi một lệnh khi ghi thất bại. Chỉ xoá entry thuộc đúng <paramref name="session"/>:
    /// thao tác dọn dẹp của phiên cũ cùng ClientId không được xoá lệnh của phiên mới.
    /// </summary>
    public void Remove(ClientSession session, string commandId)
    {
        if (session.ClientId is not { Length: > 0 } clientId || string.IsNullOrEmpty(commandId))
        {
            return;
        }

        lock (_gate)
        {
            var key = new Key(clientId, commandId);
            if (_entries.TryGetValue(key, out Entry? entry) && ReferenceEquals(entry.Session, session))
            {
                _entries.Remove(key);
            }
        }
    }

    /// <summary>Thu hồi mọi lệnh đã phát tới một phiên khi phiên đóng. Không đụng phiên mới cùng ClientId.</summary>
    public void RemoveForSession(ClientSession session)
    {
        lock (_gate)
        {
            if (_entries.Count == 0)
            {
                return;
            }

            List<Key>? stale = null;
            foreach (KeyValuePair<Key, Entry> pair in _entries)
            {
                if (ReferenceEquals(pair.Value.Session, session))
                {
                    (stale ??= new List<Key>()).Add(pair.Key);
                }
            }

            if (stale is null)
            {
                return;
            }

            foreach (Key key in stale)
            {
                _entries.Remove(key);
            }
        }
    }

    private void PurgeExpired(DateTimeOffset now)
    {
        if (_entries.Count == 0)
        {
            return;
        }

        List<Key>? expired = null;
        foreach (KeyValuePair<Key, Entry> pair in _entries)
        {
            if (pair.Value.ExpiresAt <= now)
            {
                (expired ??= new List<Key>()).Add(pair.Key);
            }
        }

        if (expired is null)
        {
            return;
        }

        foreach (Key key in expired)
        {
            _entries.Remove(key);
        }
    }

    /// <summary>Khoá sổ: ClientId không phân biệt hoa/thường, CommandId phân biệt (opaque).</summary>
    private readonly struct Key : IEquatable<Key>
    {
        public Key(string clientId, string commandId)
        {
            ClientId = clientId;
            CommandId = commandId;
        }

        public string ClientId { get; }

        public string CommandId { get; }

        public bool Equals(Key other) =>
            StringComparer.OrdinalIgnoreCase.Equals(ClientId, other.ClientId) &&
            StringComparer.Ordinal.Equals(CommandId, other.CommandId);

        public override bool Equals(object? obj) => obj is Key other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(
            StringComparer.OrdinalIgnoreCase.GetHashCode(ClientId),
            StringComparer.Ordinal.GetHashCode(CommandId));
    }

    private sealed class Entry
    {
        public Entry(ClientSession session, PendingCommandSpec spec, DateTimeOffset expiresAt)
        {
            Session = session;
            Spec = spec;
            Expected = new HashSet<string>(spec.ExpectedAckTypes, StringComparer.Ordinal);
            Seen = new HashSet<string>(StringComparer.Ordinal);
            ExpiresAt = expiresAt;
        }

        public ClientSession Session { get; }

        public PendingCommandSpec Spec { get; }

        public HashSet<string> Expected { get; }

        public HashSet<string> Seen { get; }

        public DateTimeOffset ExpiresAt { get; }
    }
}

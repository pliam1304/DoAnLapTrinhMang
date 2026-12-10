using Nega.Common.Protocol;

namespace Nega.Server.TcpServer;

/// <summary>
/// Phần mô tả lệnh dùng chung cho **mọi đích** của một lần phát (broadcast chia sẻ cùng một payload).
/// Tách khỏi <see cref="RetryDescriptor"/> vì danh tính descriptor là theo từng máy, còn các trường ở
/// đây thì giống nhau cho cả đợt.
/// </summary>
/// <param name="Family">Nhóm lệnh được phép retry: "LOCK" | "UNLOCK" | "ALERT".</param>
/// <param name="Fingerprint">Chuỗi canonical của các trường ảnh hưởng hành vi, **bỏ** ID/attempt/timestamp.</param>
/// <param name="Actor">Username của phiên API đã phát lệnh; không suy ra từ handshake Agent.</param>
public readonly record struct RetryDescriptorSeed(string Family, string Fingerprint, string Actor);

/// <summary>
/// Bản ghi bất biến của một lần phát lệnh, đủ để sau này quyết định và thực hiện retry (T4/T5).
///
/// Bất biến:
/// * Payload là **bản sao** của đúng byte đã ghi lên wire tại lần phát đầu; registry không giữ tham chiếu
///   tới mảng của <see cref="PacketEnvelope"/> và không ai sửa được bản trong registry.
/// * <see cref="Attempt"/> là lần gửi gần nhất đã đăng ký; kết quả chỉ được ghép khi cùng attempt, nên
///   thông tin tới muộn của lần gửi trước không ghi đè bản mới.
/// * Kết quả cuối chỉ ghi một lần: kết quả đầu tiên thắng, lần ghép sau bị từ chối.
/// * Descriptor **không** phải nguồn sự thật của lệnh đang chạy — sổ pending và lịch sử kết quả mới là.
///   Mất descriptor chỉ làm retry tương lai không khả dụng.
/// </summary>
public sealed class RetryDescriptor
{
    internal RetryDescriptor(
        ClientSession session,
        string commandId,
        PacketType packetType,
        RetryDescriptorSeed seed,
        int attempt,
        byte[] payload,
        DateTimeOffset firstSentAtUtc)
    {
        Session = session;
        ClientId = session.ClientId ?? string.Empty;
        CommandId = commandId;
        PacketType = packetType;
        Family = seed.Family;
        Fingerprint = seed.Fingerprint;
        Actor = seed.Actor;
        Attempt = attempt;
        Payload = payload;
        FirstSentAtUtc = firstSentAtUtc;
    }

    /// <summary>Phiên đã nhận lệnh. T4 dùng để biết còn phiên nào để retry tới; có thể đã đóng.</summary>
    public ClientSession Session { get; }

    public string ClientId { get; }

    public string CommandId { get; }

    public PacketType PacketType { get; }

    /// <summary>"LOCK" | "UNLOCK" | "ALERT" — nhóm quyết định policy retry ở T4.</summary>
    public string Family { get; }

    /// <summary>Canonical JSON của các trường ảnh hưởng hành vi; so bằng chuỗi là đủ để phát hiện payload khác.</summary>
    public string Fingerprint { get; }

    public string Actor { get; }

    /// <summary>Lần gửi gần nhất đã đăng ký cho descriptor này (0 = lần đầu).</summary>
    public int Attempt { get; }

    /// <summary>Mốc phát đầu tiên; tuổi descriptor tính từ đây và **không** gia hạn khi đọc.</summary>
    public DateTimeOffset FirstSentAtUtc { get; }

    /// <summary>Kết quả cuối đã ghép, null khi lệnh còn đang chờ. Ghi một lần dưới lock của registry.</summary>
    public PendingCommandResult? Terminal { get; internal set; }

    public PendingCommandResultKind? TerminalKind => Terminal?.Kind;

    /// <summary>
    /// Bản sao payload đã ghi lên wire ở lần phát đầu. Trả bản sao mỗi lần đọc để nơi tiêu thụ không thể
    /// sửa bản trong registry.
    /// </summary>
    public byte[] PayloadSnapshot => (byte[])Payload.Clone();

    internal byte[] Payload { get; }
}

/// <summary>
/// Sổ descriptor retry phía Server (P2d2/T3). Mục đích **duy nhất**: giữ bằng chứng của một lần phát
/// (payload, nhóm lệnh, attempt, kết quả cuối) để T4/T5 quyết định và thực hiện retry. Sổ này **không**
/// thay đổi hành vi phát lệnh, không gửi lại gì, và không phải nguồn sự thật của lệnh đang chạy.
///
/// Bất biến:
/// * Trần cứng và tuổi hữu hạn; tuổi tính từ lần phát đầu, đọc không gia hạn.
/// * Đầy thì đẩy entry **cũ nhất** ra; không bao giờ từ chối lệnh đang phát vì sổ đầy.
/// * Danh tính theo (ClientId, CommandId): broadcast tới nhiều máy tạo nhiều descriptor riêng, cùng
///   CommandId nhưng khác ClientId.
/// * Không giữ descriptor cho lệnh không được retry (SHUTDOWN/CANCEL_SHUTDOWN) — đường phát tự không tạo.
/// * <see cref="Clear"/> là một chiều: sau khi Server dừng, callback nền không tạo lại descriptor.
/// </summary>
public sealed class RetryDescriptorRegistry
{
    /// <summary>Trần descriptor. 128 là lựa chọn thiết kế khớp lịch sử kết quả, chưa đo tải.</summary>
    public const int DefaultCapacity = 128;

    /// <summary>
    /// Tuổi tối đa của descriptor, tính từ lần phát đầu. 10 phút khớp retention dedup của Agent: quá mốc
    /// đó Agent có thể đã quên lệnh nên retry sẽ thực thi lại — không còn là "cùng một lần thực thi".
    /// </summary>
    public static readonly TimeSpan DefaultRetention = TimeSpan.FromMinutes(10);

    private readonly object _gate = new();
    private readonly Dictionary<Key, RetryDescriptor> _entries = new();
    private readonly Func<DateTimeOffset> _clock;
    private readonly TimeSpan _retention;
    private bool _closed;

    /// <param name="now">
    /// Seam test: nguồn giờ cho tuổi descriptor. Null dùng <see cref="DateTimeOffset.UtcNow"/>.
    /// Không dùng đồng hồ đơn điệu vì descriptor cần mốc hiển thị/audit; seam cho phép kiểm biên 10 phút.
    /// </param>
    public RetryDescriptorRegistry(
        int capacity = DefaultCapacity,
        Func<DateTimeOffset>? now = null,
        TimeSpan? retention = null)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "Trần descriptor phải lớn hơn 0.");
        }

        TimeSpan effectiveRetention = retention ?? DefaultRetention;
        if (effectiveRetention <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(retention), effectiveRetention, "Tuổi descriptor phải lớn hơn 0.");
        }

        Capacity = capacity;
        _retention = effectiveRetention;
        _clock = now ?? (() => DateTimeOffset.UtcNow);
    }

    public int Capacity { get; }

    public TimeSpan Retention => _retention;

    /// <summary>Số descriptor còn hiệu lực tại thời điểm đọc (đã bỏ entry quá tuổi). Không gia hạn tuổi.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                PruneLocked(_clock());
                return _entries.Count;
            }
        }
    }

    /// <summary>
    /// Ghi descriptor cho một lần phát **đã đăng ký** trong sổ pending. Trả null khi registry đã đóng
    /// (Server đang/đã dừng) hoặc khi đã có descriptor cùng danh tính — cả hai đều không phải lỗi phát lệnh.
    /// Không bao giờ ném và không bao giờ chặn lệnh: mất descriptor chỉ làm retry tương lai không khả dụng.
    /// </summary>
    public RetryDescriptor? TryAdd(
        ClientSession session,
        PacketEnvelope packet,
        PendingCommandSpec spec,
        RetryDescriptorSeed seed)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(packet);
        ArgumentNullException.ThrowIfNull(spec);

        if (session.ClientId is not { Length: > 0 } clientId)
        {
            return null; // chưa handshake thì không có danh tính để retry tới
        }

        lock (_gate)
        {
            if (_closed)
            {
                return null;
            }

            DateTimeOffset now = _clock();
            PruneLocked(now);

            var key = new Key(clientId, spec.CommandId);
            if (_entries.TryGetValue(key, out RetryDescriptor? existing))
            {
                // Cùng danh tính: giữ bản ghi cũ. Tăng attempt là việc của T4 (retry), không phải phát mới.
                return existing;
            }

            if (_entries.Count >= Capacity)
            {
                EvictOldestLocked();
            }

            // Bản sao của đúng byte đã ghi lên wire: không giữ tham chiếu mảng của PacketEnvelope.
            var descriptor = new RetryDescriptor(
                session,
                spec.CommandId,
                packet.Type,
                seed,
                spec.Attempt,
                packet.Payload.ToArray(),
                now);

            _entries.Add(key, descriptor);
            return descriptor;
        }
    }

    /// <summary>
    /// Ghép kết quả cuối vào descriptor nếu nó thuộc đúng lần phát: cùng attempt và (khi còn giữ được phiên)
    /// đúng phiên. Kết quả của attempt cũ, của phiên khác, hoặc khi đã có kết quả cuối đều bị bỏ qua.
    /// </summary>
    /// <param name="session">
    /// Phiên đã sinh ra kết quả; null khi nguồn gọi không còn giữ phiên (vòng hết hạn chạy theo đồng hồ).
    /// </param>
    public bool TryAttachResult(ClientSession? session, PendingCommandResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.ClientId is not { Length: > 0 })
        {
            return false;
        }

        lock (_gate)
        {
            PruneLocked(_clock());

            if (!_entries.TryGetValue(new Key(result.ClientId, result.CommandId), out RetryDescriptor? descriptor))
            {
                return false;
            }

            // shortcut: vòng hết hạn không còn giữ phiên nên chỉ ghép theo danh tính + attempt; ledger đã
            // chặn ACK sai phiên trước khi sinh kết quả. Nâng cấp khi kết quả mang được định danh phiên.
            if (session is not null && !ReferenceEquals(descriptor.Session, session))
            {
                return false;
            }

            if (result.Attempt != descriptor.Attempt || descriptor.Terminal is not null)
            {
                return false;
            }

            descriptor.Terminal = result;
            return true;
        }
    }

    /// <summary>Tra descriptor theo danh tính. Không gia hạn tuổi và không tạo mới.</summary>
    public RetryDescriptor? TryGet(string clientId, string commandId)
    {
        if (clientId is not { Length: > 0 } || commandId is not { Length: > 0 })
        {
            return null;
        }

        lock (_gate)
        {
            PruneLocked(_clock());
            return _entries.TryGetValue(new Key(clientId, commandId), out RetryDescriptor? descriptor)
                ? descriptor
                : null;
        }
    }

    /// <summary>
    /// Dọn sạch và đóng sổ (gọi khi Server dừng). Một chiều: sau đó <see cref="TryAdd"/> luôn trả null nên
    /// callback/lần phát còn đang chạy không thể tạo lại descriptor cho instance đã dừng.
    /// </summary>
    public void Clear()
    {
        lock (_gate)
        {
            _closed = true;
            _entries.Clear();
        }
    }

    private void PruneLocked(DateTimeOffset now)
    {
        if (_entries.Count == 0)
        {
            return;
        }

        List<Key>? expired = null;
        foreach (KeyValuePair<Key, RetryDescriptor> pair in _entries)
        {
            if (now - pair.Value.FirstSentAtUtc >= _retention)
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

    /// <summary>Đẩy descriptor cũ nhất ra để lấy chỗ. Không đụng sổ pending hay kết quả lệnh.</summary>
    private void EvictOldestLocked()
    {
        Key? oldestKey = null;
        DateTimeOffset oldest = DateTimeOffset.MaxValue;
        foreach (KeyValuePair<Key, RetryDescriptor> pair in _entries)
        {
            if (pair.Value.FirstSentAtUtc < oldest)
            {
                oldest = pair.Value.FirstSentAtUtc;
                oldestKey = pair.Key;
            }
        }

        if (oldestKey is { } key)
        {
            _entries.Remove(key);
        }
    }

    /// <summary>Khoá sổ: ClientId không phân biệt hoa/thường (như ledger), CommandId phân biệt (opaque).</summary>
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
}

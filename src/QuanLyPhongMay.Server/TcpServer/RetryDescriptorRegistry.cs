using System.Diagnostics;
using QuanLyPhongMay.Common.Protocol;

namespace QuanLyPhongMay.Server.TcpServer;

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
/// * Kết quả chỉ được ghép khi cùng <see cref="Registration"/> — tức đúng **lần đăng ký** đã sinh ra
///   descriptor, không chỉ đúng ClientId/CommandId/attempt. Thông tin tới muộn của generation trước
///   không ghi đè bản mới, kể cả sau evict/reinsert cùng key.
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
        DateTimeOffset firstSentAtUtc,
        TimeSpan firstSentAtElapsed,
        PendingCommandRegistration registration)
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
        FirstSentAtElapsed = firstSentAtElapsed;
        Registration = registration;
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

    /// <summary>
    /// Mốc phát đầu theo **UTC** — chỉ để hiển thị/audit. Tuổi và thứ tự eviction **không** dùng mốc này
    /// vì UTC có thể nhảy (NTP chỉnh giờ); xem <see cref="FirstSentAtElapsed"/>.
    /// </summary>
    public DateTimeOffset FirstSentAtUtc { get; }

    /// <summary>
    /// Mốc phát đầu theo đồng hồ **đơn điệu** của registry. Tuổi descriptor và thứ tự "cũ nhất" tính từ
    /// đây, nên chỉnh UTC không làm descriptor sống lâu hơn hay chết sớm.
    /// </summary>
    internal TimeSpan FirstSentAtElapsed { get; }

    /// <summary>Registration của entry đã sinh ra descriptor; kết quả chỉ ghép khi trùng chính xác.</summary>
    internal PendingCommandRegistration Registration { get; }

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
/// * Tuổi và thứ tự eviction dùng **đồng hồ đơn điệu** (`Stopwatch` khi chạy production); UTC chỉ là mốc
///   audit. Chỉnh UTC lùi/tiến không đổi TTL hay thứ tự "cũ nhất".
/// * Đầy thì đẩy entry **cũ nhất**; không bao giờ từ chối lệnh đang phát vì sổ đầy.
/// * Danh tính theo (ClientId, CommandId): broadcast tới nhiều máy tạo nhiều descriptor riêng, cùng
///   CommandId nhưng khác ClientId.
/// * Kết quả cuối ghép theo <see cref="PendingCommandRegistration"/> của entry nguồn, không theo caller
///   đang ghi log — một lần log có thể chứa kết quả hết hạn của máy khác.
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
    private readonly Func<TimeSpan> _elapsed;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly TimeSpan _retention;
    private bool _closed;

    /// <param name="elapsed">
    /// Seam test: đồng hồ **đơn điệu** cho tuổi/thứ tự, tính bằng thời gian trôi từ mốc registry tạo.
    /// Null dùng <see cref="Stopwatch.GetElapsedTime(long)"/> từ mốc chụp trong constructor.
    /// </param>
    /// <param name="utcNow">
    /// Seam test: mốc UTC chỉ để audit/hiển thị. **Không** tham gia TTL hay eviction, nên đồng hồ này
    /// nhảy lùi/tiến cũng không đổi vòng đời descriptor.
    /// </param>
    public RetryDescriptorRegistry(
        int capacity = DefaultCapacity,
        Func<TimeSpan>? elapsed = null,
        TimeSpan? retention = null,
        Func<DateTimeOffset>? utcNow = null)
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

        if (elapsed is null)
        {
            long origin = Stopwatch.GetTimestamp();
            _elapsed = () => Stopwatch.GetElapsedTime(origin);
        }
        else
        {
            _elapsed = elapsed;
        }

        _utcNow = utcNow ?? (static () => DateTimeOffset.UtcNow);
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
                PruneLocked(_elapsed());
                return _entries.Count;
            }
        }
    }

    /// <summary>
    /// Ghi descriptor cho một lần phát **đã đăng ký** trong sổ pending. Trả null khi registry đã đóng
    /// (Server đang/đã dừng) hoặc khi đã có descriptor cùng danh tính — cả hai đều không phải lỗi phát lệnh.
    /// Không bao giờ ném và không bao giờ chặn lệnh: mất descriptor chỉ làm retry tương lai không khả dụng.
    /// </summary>
    /// <param name="registration">
    /// Registration của entry pending vừa đăng ký. Descriptor bám vào chính registration này, không phải
    /// (ClientId, CommandId): gửi lại cùng ID sau evict là generation khác và không được thừa hưởng kết quả cũ.
    /// </param>
    public RetryDescriptor? TryAdd(
        ClientSession session,
        PacketEnvelope packet,
        PendingCommandSpec spec,
        RetryDescriptorSeed seed,
        PendingCommandRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(packet);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(registration);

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

            TimeSpan elapsed = _elapsed();
            PruneLocked(elapsed);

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
                _utcNow(),
                elapsed,
                registration)
            {
                // Entry có thể đã kết thúc trong cửa sổ giữa TryRegister và TryAdd (close/expiry/write fail).
                // Kết quả cuối đã nằm trên registration, nên descriptor tạo muộn vẫn thấy terminal thay vì
                // treo "đang chờ" mãi. Trường hợp attach chạy sau khi descriptor tồn tại thì ghép bình thường.
                Terminal = registration.Terminal
            };

            _entries.Add(key, descriptor);
            return descriptor;
        }
    }

    /// <summary>
    /// Advances one descriptor generation after the ledger has reserved its new registration. The original
    /// first-sent horizon and payload identity fields are retained; only attempt/session/wire payload and
    /// registration change. Replacement is reference-checked so a stale reservation cannot overwrite a
    /// newer generation.
    /// </summary>
    internal bool TryAdvance(
        RetryDescriptor expected,
        ClientSession session,
        PacketEnvelope packet,
        PendingCommandSpec spec,
        PendingCommandRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(packet);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(registration);

        if (session.ClientId is not { Length: > 0 } clientId || registration.Terminal is not null)
        {
            return false;
        }

        lock (_gate)
        {
            if (_closed)
            {
                return false;
            }

            PruneLocked(_elapsed());
            var key = new Key(clientId, spec.CommandId);
            if (!_entries.TryGetValue(key, out RetryDescriptor? current)
                || !ReferenceEquals(current, expected)
                || !string.Equals(current.ClientId, clientId, StringComparison.OrdinalIgnoreCase)
                || (current.Terminal is not null
                    && current.Terminal.Kind is not (PendingCommandResultKind.Expired
                        or PendingCommandResultKind.SessionLost
                        or PendingCommandResultKind.WriteFailed)))
            {
                return false;
            }

            var advanced = new RetryDescriptor(
                session,
                current.CommandId,
                packet.Type,
                new RetryDescriptorSeed(current.Family, current.Fingerprint, current.Actor),
                spec.Attempt,
                packet.Payload.ToArray(),
                current.FirstSentAtUtc,
                current.FirstSentAtElapsed,
                registration)
            {
                Terminal = registration.Terminal
            };
            _entries[key] = advanced;
            return true;
        }
    }

    /// <summary>
    /// Ghép kết quả cuối vào descriptor nếu nó thuộc **đúng lần đăng ký** đã sinh ra descriptor. Kết quả
    /// của generation khác (kể cả cùng ClientId/CommandId/attempt sau evict/reinsert), kết quả không do sổ
    /// sinh ra, hoặc descriptor đã có kết quả cuối đều bị bỏ qua.
    /// </summary>
    /// <remarks>
    /// Không nhận tham số phiên: danh tính lấy từ <see cref="PendingCommandResult.Registration"/>, nên
    /// caller đang ghi log là ai không ảnh hưởng. Đây là điều kiện đủ cho "đúng attempt" vì mỗi entry
    /// mang đúng một attempt cố định.
    /// </remarks>
    public bool TryAttachResult(PendingCommandResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        PendingCommandRegistration? registration = result.Registration;
        if (registration is null || result.ClientId is not { Length: > 0 })
        {
            return false;
        }

        lock (_gate)
        {
            PruneLocked(_elapsed());

            if (!_entries.TryGetValue(new Key(result.ClientId, result.CommandId), out RetryDescriptor? descriptor))
            {
                return false;
            }

            if (!ReferenceEquals(descriptor.Registration, registration) || descriptor.Terminal is not null)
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
            PruneLocked(_elapsed());
            return _entries.TryGetValue(new Key(clientId, commandId), out RetryDescriptor? descriptor)
                ? descriptor
                : null;
        }
    }

    internal TimeSpan GetAge(RetryDescriptor descriptor)
    {
        lock (_gate)
        {
            return _elapsed() - descriptor.FirstSentAtElapsed;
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

    private void PruneLocked(TimeSpan now)
    {
        if (_entries.Count == 0)
        {
            return;
        }

        List<Key>? expired = null;
        foreach (KeyValuePair<Key, RetryDescriptor> pair in _entries)
        {
            // Đồng hồ đơn điệu: hiệu số không âm và không bị UTC nhảy làm sai.
            if (now - pair.Value.FirstSentAtElapsed >= _retention)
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
        TimeSpan oldest = TimeSpan.MaxValue;
        foreach (KeyValuePair<Key, RetryDescriptor> pair in _entries)
        {
            if (pair.Value.FirstSentAtElapsed < oldest)
            {
                oldest = pair.Value.FirstSentAtElapsed;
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

using System.Diagnostics;
using QuanLyPhongMay.Common.Models;

namespace QuanLyPhongMay.Server.TcpServer;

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

    /// <summary>
    /// ACK thuộc một lần gửi khác của cùng lệnh (attempt lệch, cũ hơn hoặc cao hơn). Đây là cổng chặn
    /// ACK đến muộn của attempt trước khi entry đã được đăng ký lại cho attempt mới.
    /// </summary>
    WrongAttempt,

    /// <summary>Loại ACK không thuộc lệnh này (LOCK gửi đi nhưng ACK về UNLOCK, …).</summary>
    WrongType,

    /// <summary>Loại ACK này đã được chấp nhận trước đó cho cùng lệnh.</summary>
    Duplicate
}

/// <summary>Snapshot classification for a future retry registration; it does not reserve capacity.</summary>
public enum PendingRegistrationAvailability
{
    Available,
    PendingExists,
    CapacityFull,
    InvalidSession
}

/// <summary>
/// Kết quả cuối cùng của một lệnh đã phát. Mỗi entry trong sổ kết thúc đúng một lần; kết quả
/// <see cref="Expired"/> chỉ nói Server không nhận được xác nhận cuối trong cửa sổ TTL, <b>không</b>
/// chứng minh Agent chưa thực thi.
/// </summary>
public enum PendingCommandResultKind
{
    /// <summary>ACK cuối cùng (hoặc ACK duy nhất) báo thực thi thành công.</summary>
    Acknowledged,

    /// <summary>ACK hợp lệ về danh tính nhưng Agent báo thực thi thất bại.</summary>
    AckFailed,

    /// <summary>Hết cửa sổ chờ ACK mà chưa có xác nhận cuối; không suy ra trạng thái OS hiện tại.</summary>
    Expired,

    /// <summary>Phiên TCP đóng/thay thế trước khi lệnh có xác nhận cuối.</summary>
    SessionLost,

    /// <summary>Không ghi được lệnh lên socket (lỗi ghi, caller huỷ trước khi ghi, hoặc hết hạn gửi).</summary>
    WriteFailed
}

/// <summary>
/// Bản ghi kết quả lệnh có giới hạn dung lượng, dùng cho API nội bộ/log vận hành.
/// </summary>
public sealed class PendingCommandResult
{
    public PendingCommandResult(
        string commandId,
        string clientId,
        PendingCommandResultKind kind,
        string? commandType,
        string? detail,
        IReadOnlyList<string> observedAckTypes,
        DateTimeOffset completedAtUtc,
        int attempt = 0)
    {
        CommandId = commandId;
        ClientId = clientId;
        Kind = kind;
        CommandType = commandType;
        Detail = detail;
        Attempt = attempt;
        ObservedAckTypes = observedAckTypes is { Count: > 0 }
            ? Array.AsReadOnly(observedAckTypes.ToArray())
            : Array.Empty<string>();
        CompletedAtUtc = completedAtUtc;
    }

    /// <summary>ID opaque lấy nguyên từ payload trên wire.</summary>
    public string CommandId { get; }

    /// <summary>
    /// Lần gửi đã tạo ra kết quả này. Hai bản ghi có thể cùng <see cref="CommandId"/> nếu lệnh được
    /// gửi lại, nên lịch sử không được coi CommandId là duy nhất.
    /// </summary>
    public int Attempt { get; }

    public string ClientId { get; }

    public PendingCommandResultKind Kind { get; }

    /// <summary>Loại ACK khép lại lệnh; null với <see cref="PendingCommandResultKind.Expired"/>/<see cref="PendingCommandResultKind.SessionLost"/>/<see cref="PendingCommandResultKind.WriteFailed"/>.</summary>
    public string? CommandType { get; }

    /// <summary>Chi tiết do Agent gửi trong ACK cuối; null nếu không có ACK cuối.</summary>
    public string? Detail { get; }

    /// <summary>Các loại ACK đã quan sát được trước khi entry kết thúc (kể cả ACK thất bại).</summary>
    public IReadOnlyList<string> ObservedAckTypes { get; }

    /// <summary>Thời điểm ghi kết quả, chỉ để hiển thị; deadline dùng đồng hồ đơn điệu bên dưới.</summary>
    public DateTimeOffset CompletedAtUtc { get; }

    /// <summary>
    /// Registration của đúng entry đã sinh kết quả — danh tính thật để ghép kết quả với descriptor.
    /// Không suy từ caller đang ghi log: một lần ghi log có thể nhận kết quả hết hạn của **máy khác**, và
    /// cùng (ClientId, CommandId, Attempt) vẫn có thể là hai lần đăng ký khác nhau sau evict/reinsert.
    /// Null với kết quả dựng tay ngoài sổ (test hợp đồng DTO).
    /// </summary>
    internal PendingCommandRegistration? Registration { get; init; }
}

/// <summary>
/// Định danh một **lần đăng ký** pending (một generation), không phải một lệnh và không phải một phiên.
/// Mỗi lần <see cref="PendingCommandLedger.TryRegister"/> thành công tạo một registration mới; gửi lại cùng
/// (ClientId, CommandId) sau khi entry cũ kết thúc là registration khác. Kết quả cuối mang registration của
/// entry nguồn, nên nơi ghép không phải suy danh tính từ caller.
/// </summary>
public sealed class PendingCommandRegistration
{
    private static long s_nextId;

    internal PendingCommandRegistration() => Id = Interlocked.Increment(ref s_nextId);

    /// <summary>Số thứ tự tăng dần, chỉ để phân biệt các generation trong log/test.</summary>
    public long Id { get; }

    /// <summary>Kết quả cuối của đúng generation này; ghi một lần dưới lock của sổ.</summary>
    internal PendingCommandResult? Terminal { get; set; }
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
        string? isTerminal = null,
        int attempt = 0)
    {
        if (string.IsNullOrWhiteSpace(commandId))
        {
            throw new ArgumentException("ID lệnh không được rỗng.", nameof(commandId));
        }

        if (attempt < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(attempt), attempt, "Attempt không được âm.");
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
        Attempt = attempt;
    }

    /// <summary>ID opaque lấy nguyên từ payload trên wire — không đổi casing.</summary>
    public string CommandId { get; }

    /// <summary>
    /// Lần gửi mà entry này đang chờ ACK. ACK có attempt khác bị từ chối trước khi được ghi nhận loại,
    /// nên ACK của lần gửi trước không thể "tiêu thụ" loại ACK hợp lệ của lần gửi hiện tại.
    /// </summary>
    public int Attempt { get; }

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
/// Sổ lệnh đang chờ ACK phía Server (P2b1/P2d1). Mục đích là gate ACK trước mọi side effect:
/// một ACK chỉ được chấp nhận khi khớp ID lệnh đã phát, đúng loại, đúng ClientId và đúng
/// <b>phiên TCP</b> đã nhận lệnh.
///
/// Bất biến:
/// * Sổ có trần cứng và mỗi entry có hạn riêng, nên không tăng vô hạn khi Agent không ACK.
/// * ClientId so không phân biệt hoa/thường (khớp quy tắc dictionary của server); CommandId so
///   phân biệt hoa/thường vì nó là opaque.
/// * Mỗi loại ACK mong đợi chỉ được chấp nhận một lần cho mỗi lệnh; đủ bộ loại thì entry bị gỡ.
/// * ACK chỉ khớp khi cùng attempt với entry; khóa sống vẫn là (ClientId, CommandId) nên không có
///   hai attempt cùng tồn tại cho một lệnh.
/// * Sổ chỉ giữ tham chiếu phiên, không giữ trạng thái nghiệp vụ.
/// * Mỗi entry có một <see cref="PendingCommandRegistration"/> riêng; kết quả cuối mang registration của
///   entry nguồn nên nơi ghép không phải suy danh tính từ caller đang ghi log.
/// * Deadline dùng đồng hồ đơn điệu khi chạy production; kết quả cuối được ghi đúng một lần và
///   lịch sử kết quả có trần dung lượng.
/// </summary>
public sealed class PendingCommandLedger
{
    /// <summary>Trần số lệnh đang chờ. 1 024 entry là lựa chọn thiết kế cho phòng ~30 máy, chưa đo tải.</summary>
    public const int DefaultCapacity = 1024;

    /// <summary>Trần lịch sử kết quả lệnh. 128 bản ghi là lựa chọn thiết kế, không phải số đo tải.</summary>
    public const int DefaultResultCapacity = 128;

    /// <summary>
    /// Tuổi tối đa của một bản ghi kết quả. 1 giờ là lựa chọn thiết kế để lịch sử không chỉ hữu hạn
    /// theo số lượng mà còn theo thời gian; chưa đo nhu cầu vận hành thật.
    /// </summary>
    public static readonly TimeSpan DefaultResultRetention = TimeSpan.FromHours(1);

    /// <summary>
    /// Cửa sổ chờ ACK mặc định sau khi lệnh đã tới Agent. Đây không phải tổng hạn của lệnh tắt máy:
    /// caller cộng thêm thời gian countdown (tối đa 300 s) trước khi tạo <see cref="PendingCommandSpec"/>.
    /// Lựa chọn thiết kế, không phải số đo độ trễ LAN.
    /// </summary>
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromSeconds(30);

    private readonly object _gate = new();
    private readonly Dictionary<Key, Entry> _entries = new();
    private readonly Queue<(PendingCommandResult Result, long CompletedAt)> _results = new();
    private readonly Func<long> _clock;
    private readonly Func<TimeSpan, long> _durationToClockUnits;
    private readonly bool _monotonic;
    private readonly int _resultCapacity;
    private readonly long _resultRetentionUnits;

    /// <summary>Test seam: invoked under the ledger gate after lifecycle check and before insertion.</summary>
    internal Action<ClientSession>? BeforeInsertOverride { get; set; }

    /// <param name="now">
    /// Seam test: nguồn giờ cho deadline. Null dùng <see cref="Stopwatch.GetTimestamp"/> đơn điệu;
    /// truyền vào thì deadline tính bằng UTC ticks của nguồn đó (dùng cho ManualClock trong test).
    /// </param>
    public PendingCommandLedger(
        int capacity = DefaultCapacity,
        Func<DateTimeOffset>? now = null,
        int resultCapacity = DefaultResultCapacity,
        TimeSpan? resultRetention = null)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "Trần sổ lệnh phải lớn hơn 0.");
        }

        if (resultCapacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(resultCapacity), resultCapacity, "Trần lịch sử kết quả phải lớn hơn 0.");
        }

        TimeSpan retention = resultRetention ?? DefaultResultRetention;
        if (retention <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(resultRetention), retention, "Tuổi lịch sử kết quả phải lớn hơn 0.");
        }

        Capacity = capacity;
        _resultCapacity = resultCapacity;

        if (now is null)
        {
            _clock = Stopwatch.GetTimestamp;
            _durationToClockUnits = ttl => Math.Max(1L, (long)(ttl.TotalSeconds * Stopwatch.Frequency));
            _monotonic = true;
        }
        else
        {
            _clock = () => now().UtcDateTime.Ticks;
            _durationToClockUnits = ttl => Math.Max(1L, ttl.Ticks);
            _monotonic = false;
        }

        _resultRetentionUnits = _durationToClockUnits(retention);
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
    /// Số bản ghi kết quả đang giữ sau khi bỏ bản ghi quá tuổi; luôn ≤ <see cref="ResultCapacity"/>.
    /// </summary>
    public int ResultCount
    {
        get
        {
            lock (_gate)
            {
                PruneResultsLocked(_clock());
                return _results.Count;
            }
        }
    }

    public int ResultCapacity => _resultCapacity;

    /// <summary>
    /// Classifies the current registration slot without consuming it. This is an observation only: callers
    /// must still perform registration under the ledger lock and handle a changed answer (TOCTOU).
    /// </summary>
    public PendingRegistrationAvailability ClassifyRegistration(ClientSession session, PendingCommandSpec spec)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(spec);

        if (string.IsNullOrEmpty(session.ClientId))
        {
            return PendingRegistrationAvailability.InvalidSession;
        }

        lock (_gate)
        {
            FinalizeExpiredLocked(_clock());
            var key = new Key(session.ClientId, spec.CommandId);
            if (_entries.ContainsKey(key))
            {
                return PendingRegistrationAvailability.PendingExists;
            }

            return _entries.Count >= Capacity
                ? PendingRegistrationAvailability.CapacityFull
                : PendingRegistrationAvailability.Available;
        }
    }

    /// <summary>
    /// Ghi nhận một lệnh vừa được phát tới <paramref name="session"/>. Trả false khi sổ đã đầy:
    /// caller phải <b>từ chối gửi</b> thay vì gửi mà không theo dõi được ACK.
    /// </summary>
    public bool TryRegister(ClientSession session, PendingCommandSpec spec)
        => TryRegister(session, spec, out PendingCommandRegistration? _, out IReadOnlyList<PendingCommandResult> _);

    /// <summary>
    /// Như <see cref="TryRegister(ClientSession, PendingCommandSpec)"/>; trả thêm registration của entry vừa
    /// tạo (danh tính để descriptor retry bám vào) và các entry đã hết hạn được dọn trong cùng lần khóa để
    /// caller ghi log ngoài lock.
    /// </summary>
    public bool TryRegister(
        ClientSession session,
        PendingCommandSpec spec,
        out PendingCommandRegistration? registration,
        out IReadOnlyList<PendingCommandResult> expired)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(spec);

        registration = null;

        string? clientId = session.ClientId;
        if (string.IsNullOrEmpty(clientId))
        {
            expired = Array.Empty<PendingCommandResult>();
            return false; // phiên chưa handshake thì không có danh tính để đối chiếu ACK
        }

        lock (_gate)
        {
            // Lifecycle check is part of the same linearization point as insertion. Close flips this
            // bit before cleanup takes this gate; a close after this check is owned by RemoveForSession.
            if (session.IsClosedForRetry)
            {
                expired = Array.Empty<PendingCommandResult>();
                return false;
            }

            long now = _clock();
            List<PendingCommandResult>? completed = FinalizeExpiredLocked(now);

            var key = new Key(clientId, spec.CommandId);

            // Trùng key đang sống: giữ nguyên entry/ownership cũ. Ghi đè sẽ làm ACK của phiên cũ
            // rơi vào entry mới (hoặc ngược lại) và cleanup một phiên có thể xoá lệnh của phiên kia.
            if (_entries.ContainsKey(key) || _entries.Count >= Capacity)
            {
                expired = completed is { Count: > 0 } ? completed : Array.Empty<PendingCommandResult>();
                return false;
            }

            BeforeInsertOverride?.Invoke(session);

            var entry = new Entry(session, spec, now + _durationToClockUnits(spec.Ttl));
            _entries[key] = entry;
            registration = entry.Registration;
            expired = completed is { Count: > 0 } ? completed : Array.Empty<PendingCommandResult>();
            return true;
        }
    }

    /// <summary>
    /// Đối chiếu một ACK với sổ. Chỉ khi trả <see cref="PendingAckOutcome.Accepted"/> thì caller
    /// mới được cập nhật registry/telemetry.
    /// </summary>
    public PendingAckOutcome TryAccept(ClientSession session, AckResponsePayload ack)
        => TryAccept(session, ack, out _);

    /// <summary>
    /// Như <see cref="TryAccept(ClientSession, AckResponsePayload)"/>; trả thêm các entry vừa kết thúc
    /// (ACK thất bại, đủ bộ ACK, hoặc bị dọn vì hết hạn) để caller ghi log ngoài lock.
    /// </summary>
    public PendingAckOutcome TryAccept(
        ClientSession session,
        AckResponsePayload ack,
        out IReadOnlyList<PendingCommandResult> finalized)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(ack);

        finalized = Array.Empty<PendingCommandResult>();

        string? clientId = session.ClientId;
        if (string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(ack.CommandId))
        {
            return PendingAckOutcome.UnknownCommand;
        }

        lock (_gate)
        {
            List<PendingCommandResult>? completed = FinalizeExpiredLocked(_clock());
            PendingAckOutcome outcome;

            var key = new Key(clientId, ack.CommandId);
            if (!_entries.TryGetValue(key, out Entry? entry))
            {
                outcome = PendingAckOutcome.UnknownCommand;
            }
            else if (!ReferenceEquals(entry.Session, session))
            {
                // Phiên thay thế cùng ClientId không được thừa hưởng lệnh của phiên cũ.
                outcome = PendingAckOutcome.WrongSession;
            }
            else if (ack.Attempt != entry.Spec.Attempt)
            {
                // ACK của lần gửi khác không thuộc entry này. Phải chặn **trước** khi ghi nhận loại ACK:
                // nếu không, ACK cũ sẽ chiếm mất loại hợp lệ và ACK thật của attempt đang sống bị coi là
                // Duplicate — tức là mất xác nhận đúng vì một gói lạc.
                outcome = PendingAckOutcome.WrongAttempt;
            }
            else if (!entry.Expected.Contains(ack.CommandType))
            {
                outcome = PendingAckOutcome.WrongType;
            }
            else if (!entry.Seen.Add(ack.CommandType))
            {
                outcome = PendingAckOutcome.Duplicate;
            }
            else
            {
                // ACK thất bại là kết quả cuối: Agent báo không thực thi được, không chờ nhánh hoàn tất.
                // ACK thành công khép lại khi đã đủ bộ loại hoặc chạm loại kết thúc.
                bool isFinal = !ack.Success ||
                    entry.Seen.Count == entry.Expected.Count ||
                    (entry.Spec.IsTerminal is not null && entry.Seen.Contains(entry.Spec.IsTerminal));

                if (isFinal)
                {
                    PendingCommandResult? result = FinalizeLocked(
                        key,
                        entry,
                        ack.Success ? PendingCommandResultKind.Acknowledged : PendingCommandResultKind.AckFailed,
                        ack.CommandType,
                        ack.Detail);

                    if (result is not null)
                    {
                        (completed ??= new List<PendingCommandResult>()).Add(result);
                    }
                }

                outcome = PendingAckOutcome.Accepted;
            }

            if (completed is { Count: > 0 })
            {
                finalized = completed;
            }

            return outcome;
        }
    }

    /// <summary>
    /// Thu hồi một lệnh khi ghi thất bại. Chỉ xoá entry thuộc đúng <paramref name="session"/>:
    /// thao tác dọn dẹp của phiên cũ cùng ClientId không được xoá lệnh của phiên mới.
    /// Trả kết quả <see cref="PendingCommandResultKind.WriteFailed"/> nếu entry còn thuộc phiên này.
    /// </summary>
    public PendingCommandResult? Remove(ClientSession session, string commandId, int? expectedAttempt = null)
    {
        if (session.ClientId is not { Length: > 0 } clientId || string.IsNullOrEmpty(commandId))
        {
            return null;
        }

        lock (_gate)
        {
            var key = new Key(clientId, commandId);
            if (_entries.TryGetValue(key, out Entry? entry)
                && ReferenceEquals(entry.Session, session)
                && (expectedAttempt is null || entry.Spec.Attempt == expectedAttempt.Value))
            {
                return FinalizeLocked(key, entry, PendingCommandResultKind.WriteFailed, null, null);
            }

            return null;
        }
    }

    /// <summary>Thu hồi mọi lệnh đã phát tới một phiên khi phiên đóng. Không đụng phiên mới cùng ClientId.</summary>
    public IReadOnlyList<PendingCommandResult> RemoveForSession(ClientSession session)
    {
        lock (_gate)
        {
            if (_entries.Count == 0)
            {
                return Array.Empty<PendingCommandResult>();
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
                return Array.Empty<PendingCommandResult>();
            }

            List<PendingCommandResult>? completed = null;
            foreach (Key key in stale)
            {
                if (_entries.TryGetValue(key, out Entry? entry) && ReferenceEquals(entry.Session, session))
                {
                    PendingCommandResult? result = FinalizeLocked(
                        key,
                        entry,
                        PendingCommandResultKind.SessionLost,
                        null,
                        null);
                    if (result is not null)
                    {
                        (completed ??= new List<PendingCommandResult>()).Add(result);
                    }
                }
            }

            return completed is { Count: > 0 } ? completed : Array.Empty<PendingCommandResult>();
        }
    }

    /// <summary>
    /// Kết thúc mọi entry đã quá hạn và trả các kết quả vừa ghi. Không callback dưới lock:
    /// caller (vòng hết hạn của Server) chịu trách nhiệm ghi log.
    /// </summary>
    public IReadOnlyList<PendingCommandResult> ExpireDue()
    {
        lock (_gate)
        {
            return (IReadOnlyList<PendingCommandResult>?)FinalizeExpiredLocked(_clock())
                ?? Array.Empty<PendingCommandResult>();
        }
    }

    /// <summary>
    /// Khoảng chờ tới deadline gần nhất theo đồng hồ của sổ; null khi không có entry.
    /// Dùng cho vòng hết hạn chủ động; không thay đổi trạng thái.
    /// </summary>
    internal TimeSpan? TimeUntilNextExpiry()
    {
        lock (_gate)
        {
            if (_entries.Count == 0)
            {
                return null;
            }

            long now = _clock();
            long earliest = long.MaxValue;
            foreach (Entry entry in _entries.Values)
            {
                if (entry.ExpiresAt < earliest)
                {
                    earliest = entry.ExpiresAt;
                }
            }

            long remaining = earliest - now;
            if (remaining < 0)
            {
                remaining = 0;
            }

            return _monotonic
                ? TimeSpan.FromSeconds(remaining / (double)Stopwatch.Frequency)
                : TimeSpan.FromTicks(remaining);
        }
    }

    /// <summary>Ảnh chụp mới nhất trước, tối đa <paramref name="maxCount"/> bản ghi kết quả.</summary>
    public IReadOnlyList<PendingCommandResult> GetRecentResults(int maxCount = 50)
    {
        if (maxCount <= 0)
        {
            return Array.Empty<PendingCommandResult>();
        }

        lock (_gate)
        {
            PruneResultsLocked(_clock());

            if (_results.Count == 0)
            {
                return Array.Empty<PendingCommandResult>();
            }

            (PendingCommandResult Result, long CompletedAt)[] snapshot = _results.ToArray();
            int take = Math.Min(maxCount, snapshot.Length);
            var recent = new List<PendingCommandResult>(take);
            for (int i = snapshot.Length - 1; i >= 0 && recent.Count < take; i--)
            {
                recent.Add(snapshot[i].Result);
            }

            return recent;
        }
    }

    private List<PendingCommandResult>? FinalizeExpiredLocked(long now)
    {
        if (_entries.Count == 0)
        {
            return null;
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
            return null;
        }

        List<PendingCommandResult>? completed = null;
        foreach (Key key in expired)
        {
            // Kiểm tra lại identity: entry có thể đã được ACK/close/write-failure kết thúc trước đó.
            if (_entries.TryGetValue(key, out Entry? entry) && entry.ExpiresAt <= now)
            {
                PendingCommandResult? result = FinalizeLocked(
                    key,
                    entry,
                    PendingCommandResultKind.Expired,
                    null,
                    null);
                if (result is not null)
                {
                    (completed ??= new List<PendingCommandResult>()).Add(result);
                }
            }
        }

        return completed;
    }

    /// <summary>
    /// Gỡ entry và ghi kết quả đúng một lần. Chỉ gỡ khi key vẫn trỏ tới đúng entry instance:
    /// timeout/cleanup của phiên cũ không được xoá entry mới cùng (ClientId, CommandId).
    /// </summary>
    private PendingCommandResult? FinalizeLocked(
        Key key,
        Entry entry,
        PendingCommandResultKind kind,
        string? commandType,
        string? detail)
    {
        if (!_entries.TryGetValue(key, out Entry? current) || !ReferenceEquals(current, entry))
        {
            return null;
        }

        _entries.Remove(key);

        string[] observed = entry.Seen.Count == 0
            ? Array.Empty<string>()
            : entry.Seen.OrderBy(x => x, StringComparer.Ordinal).ToArray();

        var result = new PendingCommandResult(
            key.CommandId,
            entry.Session.ClientId ?? key.ClientId,
            kind,
            commandType,
            detail,
            observed,
            DateTimeOffset.UtcNow,
            entry.Spec.Attempt)
        {
            Registration = entry.Registration
        };

        // Ghi terminal lên registration **trước** khi trả kết quả: descriptor retry có thể được tạo sau
        // thời điểm này (cửa sổ giữa TryRegister và TryAdd) và phải đọc được kết quả cuối, không mất.
        entry.Registration.Terminal = result;

        long completedAt = _clock();
        _results.Enqueue((result, completedAt));
        PruneResultsLocked(completedAt);

        return result;
    }

    /// <summary>
    /// Bỏ bản ghi quá tuổi hoặc vượt trần dung lượng, cũ nhất trước. Chạy dưới lock của sổ; chỉ
    /// thao tác trên queue, không gọi ra ngoài.
    /// </summary>
    private void PruneResultsLocked(long now)
    {
        while (_results.Count > _resultCapacity ||
               (_results.Count > 0 && now - _results.Peek().CompletedAt >= _resultRetentionUnits))
        {
            _results.Dequeue();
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
        public Entry(ClientSession session, PendingCommandSpec spec, long expiresAt)
        {
            Session = session;
            Spec = spec;
            Registration = new PendingCommandRegistration();
            Expected = new HashSet<string>(spec.ExpectedAckTypes, StringComparer.Ordinal);
            Seen = new HashSet<string>(StringComparer.Ordinal);
            ExpiresAt = expiresAt;
        }

        public ClientSession Session { get; }

        public PendingCommandSpec Spec { get; }

        /// <summary>Danh tính của đúng lần đăng ký này; kết quả cuối mang theo để ghép chính xác.</summary>
        public PendingCommandRegistration Registration { get; }

        public HashSet<string> Expected { get; }

        public HashSet<string> Seen { get; }

        public long ExpiresAt { get; }
    }
}

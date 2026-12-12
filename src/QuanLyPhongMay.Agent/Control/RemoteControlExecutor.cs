using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Security;

namespace QuanLyPhongMay.Agent.Control;

/// <summary>
/// Bộ thực thi các lệnh điều khiển từ xa trên máy trạm (Client Agent):
/// 1. Khóa / Mở khóa chuột và bàn phím (kèm cơ chế Fail-safe Auto-Unlock khi mất mạng > 30s).
/// 2. Hiển thị Thông báo khẩn cấp (AlwaysOnTop / Non-blocking) và trả gói xác nhận ACK khi người dùng đọc.
/// 3. Tắt máy từ xa có đếm ngược thời gian, hỗ trợ Hủy lệnh tắt máy và chế độ Safe/Dry-Run Mode khi Demo.
///
/// Từ P2b2, executor giữ một sổ chống thực thi lặp theo (loại gói lệnh, ID opaque) và fingerprint
/// nội dung. Sổ sống theo vòng đời executor — tức một tiến trình Agent, kể cả qua reconnect TCP —
/// nhưng không persist qua restart. Đây là chống lặp trong cửa sổ lưu, không phải exactly-once.
/// </summary>
public sealed class RemoteControlExecutor
{
    /// <summary>Trần số lệnh được ghi nhớ. 256 là lựa chọn thiết kế cho một Agent, chưa đo tải.</summary>
    public const int DefaultDedupCapacity = 256;

    /// <summary>
    /// Thời gian giữ một lệnh <b>đã hoàn tất</b> để nhận diện duplicate. Lựa chọn thiết kế, không phải
    /// số đo: phủ countdown tối đa 300 s và để duplicate đến muộn vẫn bị chặn. Entry đang chạy không
    /// hết hạn và không bị đẩy ra; hết hạn thì cùng ID có thể chạy lại (đã ra khỏi cửa sổ bảo đảm).
    /// </summary>
    public static readonly TimeSpan DefaultDedupRetention = TimeSpan.FromMinutes(10);

    private readonly string _clientId;
    private readonly string _hostname;
    private readonly bool _isSimulated;
    private readonly IInputLockAdapter _inputLockAdapter;
    private readonly IAlertAdapter _alertAdapter;
    private readonly Func<AckResponsePayload, Task> _sendAckCallback;
    private readonly Func<Func<AckResponsePayload, Task>>? _ackCallbackProvider;
    private readonly Func<long>? _ackOwnerGenerationProvider;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
    private readonly int _dedupCapacity;
    private readonly TimeSpan _dedupRetention;
    private readonly Action<LockInputPayload>? _onLockApplied;
    private readonly Func<bool>? _isLockedProvider;

    private readonly object _dedupGate = new();
    private readonly Dictionary<CommandKey, CommandRecord> _dedup = new();

    // Executor độc lập (test/không có Agent) dùng _isLocked. Khi Agent cung cấp _isLockedProvider,
    // IsLocked đọc thẳng FailSafeState.Locked của Agent: chỉ có MỘT nguồn trạng thái khóa, không còn
    // cửa sổ "snapshot đã khóa nhưng executor chưa khóa" (hoặc ngược lại).
    private volatile bool _isLocked;
    private string? _activeAlertId;
    private string? _activeAlertTitle;
    private string? _activeAlertMessage;

    private readonly object _shutdownGate = new();
    private DateTimeOffset? _shutdownTargetUtc;
    private CancellationTokenSource? _shutdownCts;

    public bool IsLocked => _isLockedProvider?.Invoke() ?? _isLocked;

    /// <summary>
    /// Seam test: điểm dừng ngay sau khi <c>onLockApplied</c> publish snapshot fail-safe và trước khi
    /// executor gán trạng thái khóa. Cho phép dựng interleaving tất định với watchdog mà không dựa vào
    /// sleep ngẫu nhiên. Null trong production.
    /// </summary>
    internal Action? AfterOnLockAppliedForTest { get; set; }

    public string? ActiveAlertTitle => _activeAlertTitle;
    public string? ActiveAlertMessage => _activeAlertMessage;

    public int? ShutdownRemainingSeconds
    {
        get
        {
            lock (_shutdownGate)
            {
                if (_shutdownTargetUtc is null) return null;
                int rem = (int)Math.Ceiling((_shutdownTargetUtc.Value - _now()).TotalSeconds);
                return rem > 0 ? rem : 0;
            }
        }
    }

    /// <summary>
    /// Các tham số sau <paramref name="sendAckCallback"/> là seam cho test (đồng hồ, scheduler, trần,
    /// cửa sổ lưu). Production dùng mặc định, nên caller cũ không phải sửa.
    /// <paramref name="onLockApplied"/> chạy ĐỒNG BỘ khi lệnh LOCK/UNLOCK được chấp nhận và TRƯỚC khi
    /// ACK đi — nơi Agent commit policy fail-safe + mốc an toàn + trạng thái khóa trong một snapshot.
    /// <paramref name="isLockedProvider"/> (tuỳ chọn) biến <see cref="IsLocked"/> thành view của nguồn
    /// trạng thái duy nhất do caller sở hữu; khi có provider, executor không giữ bản sao có thẩm quyền.
    /// </summary>
    public RemoteControlExecutor(
        string clientId,
        string hostname,
        bool isSimulated,
        Func<AckResponsePayload, Task> sendAckCallback,
        Func<DateTimeOffset>? now = null,
        int dedupCapacity = DefaultDedupCapacity,
        TimeSpan? dedupRetention = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        Action<LockInputPayload>? onLockApplied = null,
        Func<bool>? isLockedProvider = null,
        Func<Func<AckResponsePayload, Task>>? ackCallbackProvider = null,
        Func<long>? ackOwnerGenerationProvider = null,
        IInputLockAdapter? inputLockAdapter = null,
        IAlertAdapter? alertAdapter = null)
    {
        if (dedupCapacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(dedupCapacity), dedupCapacity, "Trần sổ chống lặp phải lớn hơn 0.");
        }

        TimeSpan retention = dedupRetention ?? DefaultDedupRetention;
        if (retention <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(dedupRetention), retention, "Cửa sổ lưu phải lớn hơn 0.");
        }

        _clientId = clientId;
        _hostname = hostname;
        _isSimulated = isSimulated;
        _inputLockAdapter = inputLockAdapter ?? (isSimulated
            ? new SimulatedInputLockAdapter()
            : OperatingSystem.IsWindows() ? new WindowsInputLockAdapter() : new UnsupportedInputLockAdapter());
        _alertAdapter = alertAdapter ?? (isSimulated
            ? new SimulatedAlertAdapter()
            : OperatingSystem.IsWindows() ? new WindowsAlertAdapter() : new UnsupportedAlertAdapter());
        _sendAckCallback = sendAckCallback;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _dedupCapacity = dedupCapacity;
        _dedupRetention = retention;
        _delayAsync = delayAsync ?? ((delay, ct) => Task.Delay(delay, ct));
        _onLockApplied = onLockApplied;
        _isLockedProvider = isLockedProvider;
        _ackCallbackProvider = ackCallbackProvider;
        _ackOwnerGenerationProvider = ackOwnerGenerationProvider;
    }

    private enum CommandFamily
    {
        Lock,
        Shutdown,
        Alert
    }

    private readonly record struct CommandKey(CommandFamily Family, string Id);

    private sealed class CommandRecord
    {
        public CommandRecord(string fingerprint, int attempt, Func<AckResponsePayload, Task> replyCallback, long ownerGeneration)
        {
            Fingerprint = fingerprint;
            ReplyAttempt = attempt;
            ReplyCallback = replyCallback;
            OwnerGeneration = ownerGeneration;
        }

        public string Fingerprint { get; }

        public bool Running { get; set; } = true;

        public DateTimeOffset? CompletedAt { get; set; }

        // Monotonic reply generation: stale duplicates must not relabel a newer ACK.
        public int ReplyAttempt { get; set; }

        public Func<AckResponsePayload, Task> ReplyCallback { get; set; }

        public long OwnerGeneration { get; set; }

        public string? FailureDetail { get; set; }
    }

    private enum DedupDecision
    {
        Execute,
        DuplicateRunning,
        DuplicateCompleted,
        Conflict,
        CapacityFull
    }

    public enum CommandDisposition
    {
        /// <summary>Lệnh mới được chấp nhận và đã áp dụng (trạng thái/popup/countdown mới).</summary>
        Applied,

        /// <summary>Duplicate hợp lệ cùng ID+nội dung: inbound hợp lệ nhưng không áp lại trạng thái.</summary>
        Duplicate,

        /// <summary>ID rỗng, cùng ID khác nội dung, hoặc sổ đầy: không thực thi gì.</summary>
        Rejected
    }

    /// <summary>
    /// Thực thi lệnh Khóa hoặc Mở khóa chuột &amp; bàn phím (0x03 CMD_LOCK_INPUT).
    /// Cùng một CommandId đi kèm nội dung khác bị từ chối; duplicate cùng nội dung không đổi trạng thái.
    /// </summary>
    public async Task<CommandDisposition> ExecuteLockCommandAsync(LockInputPayload cmd)
    {
        string actionName = cmd.Locked ? "LOCK" : "UNLOCK";
        if (!IsValidAttempt(cmd.Attempt))
        {
            await SendInvalidAttemptAsync(cmd.CommandId, actionName, "Lệnh khóa/mở khóa", IsLocked).ConfigureAwait(false);
            return CommandDisposition.Rejected;
        }

        if (string.IsNullOrWhiteSpace(cmd.CommandId))
        {
            // ID explicit-invalid không được thực thi ngoài sổ: không có khóa thì không thể chống lặp,
            // và tự sinh ID sẽ che mất payload lỗi của phía phát.
            await SendInvalidIdAsync(cmd.CommandId, actionName, "Lệnh khóa/mở khóa", cmd.Attempt, IsLocked).ConfigureAwait(false);
            return CommandDisposition.Rejected;
        }

        var key = new CommandKey(CommandFamily.Lock, cmd.CommandId);
        Func<AckResponsePayload, Task> replyCallback = GetAckCallback();
        DedupDecision decision = TryBegin(key, FingerprintLock(cmd), cmd.Attempt, replyCallback, GetAckOwnerGeneration(), out CommandRecord? record);
        switch (decision)
        {
            case DedupDecision.Conflict:
                await SendRejectionAsync(
                    cmd.CommandId,
                    actionName,
                    $"CommandId '{cmd.CommandId}' đã được dùng cho nội dung khác; không thực thi payload mới.",
                    cmd.Attempt,
                    IsLocked).ConfigureAwait(false);
                return CommandDisposition.Rejected;

            case DedupDecision.CapacityFull:
                await SendRejectionAsync(
                    cmd.CommandId,
                    actionName,
                    "Sổ chống lặp đã đầy; không thực thi lệnh mới để giữ đúng cửa sổ chống lặp.",
                    cmd.Attempt,
                    IsLocked).ConfigureAwait(false);
                return CommandDisposition.Rejected;

            case DedupDecision.Execute:
                InputLockResult lockResult = _inputLockAdapter.SetLocked(cmd.Locked);
                if (!lockResult.Applied)
                {
                    Complete(key, record!);
                    await SendRejectionAsync(
                        cmd.CommandId,
                        actionName,
                        $"Input lock adapter failed ({lockResult.FailureCode ?? "unknown"}); OS state was not changed.",
                        cmd.Attempt,
                        IsLocked).ConfigureAwait(false);
                    return CommandDisposition.Rejected;
                }

                try
                {
                    // Callback commit snapshot fail-safe (locked + policy + mốc) và, khi Agent dùng
                    // isLockedProvider, chính snapshot đó là nguồn trạng thái khóa duy nhất.
                    // Không còn bước gán _isLocked riêng sau callback trong production.
                    _onLockApplied?.Invoke(cmd);
                    AfterOnLockAppliedForTest?.Invoke();
                    if (_isLockedProvider is null)
                    {
                        _isLocked = cmd.Locked;
                    }
                }
                finally
                {
                    Complete(key, record!);
                }

                (int attempt2, Func<AckResponsePayload, Task> callback2) = GetReplySnapshot(record!);
                await SendAckSafeAsync(BuildLockAck(cmd, actionName, attempt2), callback2).ConfigureAwait(false);
                return CommandDisposition.Applied;

            case DedupDecision.DuplicateRunning:
                UpdateReplyAttempt(record!, cmd.Attempt, replyCallback, GetAckOwnerGeneration());
                return CommandDisposition.Duplicate;

            case DedupDecision.DuplicateCompleted:
                UpdateReplyAttempt(record!, cmd.Attempt, replyCallback, GetAckOwnerGeneration());
                (int attempt, Func<AckResponsePayload, Task> callback) = GetReplySnapshot(record!);
                await SendAckSafeAsync(BuildLockAck(cmd, actionName, attempt), callback).ConfigureAwait(false);
                return CommandDisposition.Duplicate;

            default:
                return CommandDisposition.Rejected;
        }
    }

    private AckResponsePayload BuildLockAck(LockInputPayload cmd, string actionName, int attempt) => new()
    {
        CommandId = cmd.CommandId,
        Attempt = attempt,
        ClientId = _clientId,
        Hostname = _hostname,
        CommandType = actionName,
        Success = IsLocked == cmd.Locked,
        // Duplicate trả snapshot hiện tại, không replay success lịch sử sau fail-safe.
        CurrentLocked = IsLocked,
        Detail = cmd.Locked
            ? $"Đã khóa chuột & bàn phím máy {_hostname} (Fail-safe: {cmd.FailSafeUnlockSeconds}s)"
            : $"Đã mở khóa chuột & bàn phím máy {_hostname}"
    };

    /// <summary>
    /// Cơ chế Fail-safe Auto-Unlock: Tự động mở khóa máy trạm nếu mất kết nối với Server quá 30 giây.
    /// Khi executor có <c>isLockedProvider</c>, caller sở hữu nguồn trạng thái duy nhất và phải hạ
    /// snapshot trước khi gọi; method không giữ bản sao khóa thứ hai để tự hạ.
    /// </summary>
    public InputLockResult TriggerFailSafeUnlockIfDisconnected()
    {
        if (!IsLocked)
        {
            return InputLockResult.Success;
        }

        InputLockResult result = _inputLockAdapter.SetLocked(false);
        if (!result.Applied)
        {
            return result;
        }

        if (_isLockedProvider is null)
        {
            _isLocked = false;
        }

        return result;
    }

    /// <summary>
    /// Thực thi lệnh Gửi thông báo khẩn cấp (0x05 CMD_ALERT) trên luồng bất đồng bộ (Non-blocking).
    /// Duplicate cùng AlertId/nội dung không tạo thêm popup hay task đọc; cùng ID khác nội dung bị từ chối.
    /// Trả về <see cref="CommandDisposition"/> để caller chỉ gia hạn liveness/fail-safe cho inbound hợp lệ.
    /// </summary>
    public CommandDisposition ExecuteEmergencyAlert(EmergencyAlertPayload alert)
    {
        if (!IsValidAttempt(alert.Attempt))
        {
            _ = SendInvalidAttemptAsync(alert.AlertId, "ALERT_READ", "Lệnh alert");
            return CommandDisposition.Rejected;
        }

        if (string.IsNullOrWhiteSpace(alert.AlertId))
        {
            _ = SendInvalidIdAsync(alert.AlertId, "ALERT_READ", "Lệnh alert", alert.Attempt);
            return CommandDisposition.Rejected;
        }

        var key = new CommandKey(CommandFamily.Alert, alert.AlertId);
        Func<AckResponsePayload, Task> replyCallback = GetAckCallback();
        DedupDecision decision = TryBegin(key, FingerprintAlert(alert), alert.Attempt, replyCallback, GetAckOwnerGeneration(), out CommandRecord? record);
        switch (decision)
        {
            case DedupDecision.Execute:
                AlertDisplayResult displayResult = _alertAdapter.Show(alert.Title, alert.Message);
                if (!displayResult.Applied)
                {
                    string failureDetail =
                        $"Alert adapter failed ({displayResult.FailureCode ?? "unknown"}); native UI was not shown.";
                    record!.FailureDetail = failureDetail;
                    Complete(key, record!);
                    if (alert.RequireAck)
                    {
                        _ = SendRejectionAsync(
                            alert.AlertId,
                            "ALERT_READ",
                            failureDetail,
                            alert.Attempt);
                    }

                    return CommandDisposition.Rejected;
                }

                StartAlert(alert, key, record);
                return CommandDisposition.Applied;

            case DedupDecision.DuplicateRunning:
                UpdateReplyAttempt(record!, alert.Attempt, replyCallback, GetAckOwnerGeneration());
                return CommandDisposition.Duplicate;

            case DedupDecision.DuplicateCompleted:
                UpdateReplyAttempt(record!, alert.Attempt, replyCallback, GetAckOwnerGeneration());
                if (alert.RequireAck)
                {
                    (int attempt, Func<AckResponsePayload, Task> snapshot) = GetReplySnapshot(record!);
                    AckResponsePayload ack = record!.FailureDetail is { } failure
                        ? BuildAlertFailureAck(alert, attempt, failure)
                        : BuildAlertAck(alert, attempt);
                    _ = SendAckSafeAsync(ack, snapshot);
                }
                return CommandDisposition.Duplicate;

            case DedupDecision.Conflict:
                if (alert.RequireAck)
                {
                    _ = SendRejectionAsync(
                        alert.AlertId,
                        "ALERT_READ",
                        $"AlertId '{alert.AlertId}' đã được dùng cho nội dung khác; không mở popup mới.",
                        alert.Attempt);
                }
                return CommandDisposition.Rejected;

            case DedupDecision.CapacityFull:
                if (alert.RequireAck)
                {
                    _ = SendRejectionAsync(
                        alert.AlertId,
                        "ALERT_READ",
                        "Sổ chống lặp đã đầy; không mở popup mới để giữ đúng cửa sổ chống lặp.",
                        alert.Attempt);
                }
                return CommandDisposition.Rejected;

            default:
                return CommandDisposition.Rejected;
        }
    }

    private void StartAlert(EmergencyAlertPayload alert, CommandKey? key, CommandRecord? record)
    {
        _activeAlertId = alert.AlertId;
        _activeAlertTitle = alert.Title;
        _activeAlertMessage = alert.Message;

        // Chạy bất đồng bộ để tuyệt đối không làm chặn luồng nhận gói tin TCP
        _ = Task.Run(async () =>
        {
            try
            {
                TimeSpan readDelay;
                if (!_isSimulated && RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                {
                    // Trên máy thật macOS: có thể hiển thị thông báo nổi hoặc tự xác nhận sau khi hiển thị
                    readDelay = TimeSpan.FromMilliseconds(2500);
                }
                else
                {
                    // Trên máy trạm giả lập: hiển thị popup trực quan trên luồng JPEG trong 2.5-4.5s rồi gửi ACK "Đã đọc"
                    int simulatedReadDelay = 2000 + Math.Abs(_hostname.GetHashCode() % 2500);
                    readDelay = TimeSpan.FromMilliseconds(simulatedReadDelay);
                }

                await _delayAsync(readDelay, CancellationToken.None).ConfigureAwait(false);

                if (string.Equals(_activeAlertId, alert.AlertId, StringComparison.Ordinal))
                {
                    _activeAlertTitle = null;
                    _activeAlertMessage = null;
                }

                if (alert.RequireAck)
                {
                    (int attempt, Func<AckResponsePayload, Task> callback) = GetReplySnapshot(record!);
                    await SendAckSafeAsync(new AckResponsePayload
                    {
                        CommandId = alert.AlertId,
                        Attempt = attempt,
                        ClientId = _clientId,
                        Hostname = _hostname,
                        CommandType = "ALERT_READ",
                        Success = true,
                        Detail = $"{_hostname} đã xác nhận đọc thông báo: \"{alert.Title}\""
                        }, callback).ConfigureAwait(false);
                }
            }
            catch
            {
                // Ignore background alert error; entry vẫn được đóng trong finally.
            }
            finally
            {
                if (key is { } completedKey && record is not null)
                {
                    Complete(completedKey, record);
                }
            }
        });
    }

    /// <summary>
    /// Thực thi lệnh Tắt máy từ xa hoặc Hủy lệnh tắt máy (0x04 CMD_SHUTDOWN).
    /// Duplicate cùng CommandId/nội dung không khởi động lại countdown; cùng ID khác nội dung bị chặn.
    /// </summary>
    public async Task<CommandDisposition> ExecuteShutdownCommandAsync(ShutdownCommandPayload cmd)
    {
        bool isCancel = string.Equals(cmd.Action, "cancel", StringComparison.OrdinalIgnoreCase);
        string commandType = isCancel ? "CANCEL_SHUTDOWN" : "SHUTDOWN";

        if (!IsValidAttempt(cmd.Attempt))
        {
            await SendInvalidAttemptAsync(cmd.CommandId, commandType, "Lệnh shutdown/cancel").ConfigureAwait(false);
            return CommandDisposition.Rejected;
        }

        if (string.IsNullOrWhiteSpace(cmd.CommandId))
        {
            await SendInvalidIdAsync(cmd.CommandId, commandType, "Lệnh shutdown/cancel", cmd.Attempt).ConfigureAwait(false);
            return CommandDisposition.Rejected;
        }

        var key = new CommandKey(CommandFamily.Shutdown, cmd.CommandId);
        Func<AckResponsePayload, Task> replyCallback = GetAckCallback();
        DedupDecision decision = TryBegin(key, FingerprintShutdown(cmd, isCancel), cmd.Attempt, replyCallback, GetAckOwnerGeneration(), out CommandRecord? record);
        switch (decision)
        {
            case DedupDecision.Conflict:
                await SendRejectionAsync(
                    cmd.CommandId,
                    commandType,
                    $"CommandId '{cmd.CommandId}' đã được dùng cho nội dung khác; không thực thi payload mới.",
                    cmd.Attempt).ConfigureAwait(false);
                return CommandDisposition.Rejected;

            case DedupDecision.CapacityFull:
                await SendRejectionAsync(
                    cmd.CommandId,
                    commandType,
                    "Sổ chống lặp đã đầy; không thực thi lệnh mới để giữ đúng cửa sổ chống lặp.",
                    cmd.Attempt).ConfigureAwait(false);
                return CommandDisposition.Rejected;

            case DedupDecision.Execute:
                if (isCancel)
                {
                    try
                    {
                        await CancelShutdownAsync(cmd, record!).ConfigureAwait(false);
                    }
                    finally
                    {
                        Complete(key, record!);
                    }
                }
                else
                {
                    await StartShutdownAsync(cmd, key, record!).ConfigureAwait(false);
                }
                return CommandDisposition.Applied;

            default:
                // Duplicate hợp lệ: không đổi countdown, không gửi ACK bịa.
                return CommandDisposition.Duplicate;
        }
    }

    private async Task StartShutdownAsync(ShutdownCommandPayload cmd, CommandKey? key, CommandRecord? record)
    {
        int delaySec = Math.Clamp(cmd.DelaySeconds, 5, 300);
        bool effectiveDryRun = cmd.DryRun || _isSimulated;
        if (!effectiveDryRun && (!OperatingSystem.IsWindows() || !QuanLyPhongMayRuntimeConfig.Current.AllowRealShutdown))
        {
            await SendRejectionAsync(cmd.CommandId, "SHUTDOWN",
                "Tắt thật yêu cầu Windows Agent với PHONGMAY_ALLOW_REAL_SHUTDOWN=true.", cmd.Attempt).ConfigureAwait(false);
            if (key is { } rejectedKey && record is not null) Complete(rejectedKey, record);
            return;
        }

        var cts = new CancellationTokenSource();

        CancellationTokenSource? previous;
        lock (_shutdownGate)
        {
            previous = _shutdownCts;
            _shutdownCts = cts;
            _shutdownTargetUtc = _now().AddSeconds(delaySec);
        }

        // Huỷ countdown cũ sau khi đã chuyển ownership sang CTS mới: task cũ sẽ thấy mình không còn
        // là chủ sở hữu nên không xoá target/không gửi SHUTDOWN_COMPLETED của lệnh mới.
        TryCancel(previous);

        string modeLabel = effectiveDryRun ? "Chế độ Demo An toàn (Dry-Run)" : "Tắt nguồn hệ thống";
        (int attempt, Func<AckResponsePayload, Task> callback) = GetReplySnapshot(record!);
        await SendAckSafeAsync(new AckResponsePayload
        {
            CommandId = cmd.CommandId,
            Attempt = attempt,
            ClientId = _clientId,
            Hostname = _hostname,
            CommandType = "SHUTDOWN",
            Success = true,
            Detail = $"{_hostname} bắt đầu đếm ngược tắt máy ({delaySec}s) - {modeLabel}"
        }, callback).ConfigureAwait(false);

        _ = Task.Run(async () =>
        {
            try
            {
                await _delayAsync(TimeSpan.FromSeconds(delaySec), cts.Token).ConfigureAwait(false);
                cts.Token.ThrowIfCancellationRequested();

                Process? shutdown = null;
                string? error = null;
                lock (_shutdownGate)
                {
                    if (!ReferenceEquals(_shutdownCts, cts)) return;
                    _shutdownTargetUtc = null;
                    if (!effectiveDryRun)
                    {
                        try
                        {
                            shutdown = StartWindowsShutdown(cmd.Reason);
                            if (shutdown is null) error = "Windows không khởi chạy được shutdown.exe.";
                        }
                        catch (System.ComponentModel.Win32Exception ex)
                        {
                            error = $"Không khởi chạy được shutdown.exe (mã {ex.NativeErrorCode}).";
                        }
                    }
                }

                using (shutdown)
                {
                    if (shutdown is not null)
                    {
                        await shutdown.WaitForExitAsync().ConfigureAwait(false);
                        if (shutdown.ExitCode != 0)
                        {
                            error = $"Windows từ chối tắt máy (shutdown.exe trả mã {shutdown.ExitCode}).";
                        }
                    }
                }

                (int finalAttempt, Func<AckResponsePayload, Task> finalCallback) = GetReplySnapshot(record!);
                await SendAckSafeAsync(new AckResponsePayload
                {
                    CommandId = cmd.CommandId,
                    Attempt = finalAttempt,
                    ClientId = _clientId,
                    Hostname = _hostname,
                    CommandType = "SHUTDOWN_COMPLETED",
                    Success = error is null,
                    Detail = error ?? (effectiveDryRun
                        ? $"{_hostname} đã hoàn tất đếm ngược tắt máy (Safe Mode - không tắt nguồn thật)"
                        : $"{_hostname}: Windows đã tiếp nhận yêu cầu tắt nguồn.")
                }, finalCallback).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Đã hủy hoặc bị lệnh shutdown mới thay thế.
            }
            finally
            {
                lock (_shutdownGate)
                {
                    if (ReferenceEquals(_shutdownCts, cts))
                    {
                        _shutdownCts = null;
                        _shutdownTargetUtc = null;
                    }
                }

                cts.Dispose();
                if (key is { } completedKey && record is not null)
                {
                    Complete(completedKey, record);
                }
            }
        });
    }

    private async Task CancelShutdownAsync(ShutdownCommandPayload cmd, CommandRecord record)
    {
        CancellationTokenSource? cts;
        lock (_shutdownGate)
        {
            cts = _shutdownTargetUtc is not null ? _shutdownCts : null;
            if (cts is not null)
            {
                _shutdownCts = null;
                _shutdownTargetUtc = null;
            }
        }

        if (cts is not null)
        {
            // Countdown có thể đã tự kết thúc và dispose trước khi lệnh huỷ tới.
            TryCancel(cts);
        }

        (int attempt, Func<AckResponsePayload, Task> callback) = GetReplySnapshot(record);
        await SendAckSafeAsync(new AckResponsePayload
        {
            CommandId = cmd.CommandId,
            Attempt = attempt,
            ClientId = _clientId,
            Hostname = _hostname,
            CommandType = "CANCEL_SHUTDOWN",
            Success = cts is not null,
            Detail = cts is not null
                ? $"Đã hủy lệnh tắt máy trên {_hostname}"
                : $"Không có đếm ngược tắt máy đang chờ trên {_hostname}."
        }, callback).ConfigureAwait(false);
    }

    /// <summary>
    /// Ghi nhận lệnh trước khi gây tác động. Entry đang chạy không bao giờ bị purge/đẩy ra; khi sổ đầy
    /// thì từ chối lệnh mới thay vì quên một lệnh cũ rồi để duplicate của nó chạy lại.
    /// </summary>
    private DedupDecision TryBegin(
        CommandKey key,
        string fingerprint,
        int attempt,
        Func<AckResponsePayload, Task> replyCallback,
        long ownerGeneration,
        out CommandRecord? record)
    {
        lock (_dedupGate)
        {
            PurgeExpiredLocked(_now());

            if (_dedup.TryGetValue(key, out CommandRecord? existing))
            {
                record = existing;
                if (!string.Equals(existing.Fingerprint, fingerprint, StringComparison.Ordinal))
                {
                    return DedupDecision.Conflict;
                }

                return existing.Running ? DedupDecision.DuplicateRunning : DedupDecision.DuplicateCompleted;
            }

            if (_dedup.Count >= _dedupCapacity)
            {
                record = null;
                return DedupDecision.CapacityFull;
            }

            record = new CommandRecord(fingerprint, attempt, replyCallback, ownerGeneration);
            _dedup.Add(key, record);
            return DedupDecision.Execute;
        }
    }

    private void Complete(CommandKey key, CommandRecord record)
    {
        lock (_dedupGate)
        {
            if (_dedup.TryGetValue(key, out CommandRecord? current) && ReferenceEquals(current, record))
            {
                record.Running = false;
                record.CompletedAt = _now();
            }
        }
    }

    private void PurgeExpiredLocked(DateTimeOffset now)
    {
        List<CommandKey>? expired = null;
        foreach (KeyValuePair<CommandKey, CommandRecord> pair in _dedup)
        {
            if (pair.Value.CompletedAt is { } completedAt && now - completedAt >= _dedupRetention)
            {
                (expired ??= new List<CommandKey>()).Add(pair.Key);
            }
        }

        if (expired is null)
        {
            return;
        }

        foreach (CommandKey key in expired)
        {
            _dedup.Remove(key);
        }
    }

    /// <summary>
    /// Lỗi gửi ACK không được làm mất ký ức đã thực thi: entry đã được ghi nhận/đóng trước hoặc trong
    /// finally, nên duplicate sau đó vẫn bị chặn. Callback production đã tự nuốt lỗi socket; seam test
    /// cũng được xử lý ở đây để executor không phụ thuộc vào hành vi đó.
    /// </summary>
    private async Task SendAckSafeAsync(
        AckResponsePayload ack,
        Func<AckResponsePayload, Task>? callback = null)
    {
        try
        {
            await (callback ?? _sendAckCallback)(ack).ConfigureAwait(false);
        }
        catch
        {
            // Không đổi trạng thái nghiệp vụ vì ACK chỉ là báo cáo.
        }
    }

    private Task SendRejectionAsync(string commandId, string commandType, string detail, int attempt) =>
        SendAckSafeAsync(new AckResponsePayload
        {
            CommandId = commandId,
            Attempt = attempt,
            ClientId = _clientId,
            Hostname = _hostname,
            CommandType = commandType,
            Success = false,
            Detail = detail
        });

    private Task SendRejectionAsync(
        string commandId,
        string commandType,
        string detail,
        int attempt,
        bool currentLocked) =>
        SendAckSafeAsync(new AckResponsePayload
        {
            CommandId = commandId,
            Attempt = attempt,
            ClientId = _clientId,
            Hostname = _hostname,
            CommandType = commandType,
            Success = false,
            CurrentLocked = currentLocked,
            Detail = detail
        });

    /// <summary>
    /// ID null/rỗng/whitespace là payload explicit-invalid, không phải lệnh thiếu field. Từ chối trước
    /// mọi tác động, không tự sinh ID thay thế và không ghi vào sổ. ACK thất bại mang ID gốc (rỗng nếu
    /// null) chỉ để chẩn đoán; Server không thể correlate nếu không có pending tương ứng.
    /// </summary>
    private Task SendInvalidIdAsync(
        string? commandId,
        string commandType,
        string commandLabel,
        int attempt,
        bool? currentLocked = null) =>
        currentLocked is { } snapshot
            ? SendRejectionAsync(
                commandId ?? string.Empty,
                commandType,
                $"{commandLabel} có ID rỗng/không hợp lệ; không thực thi và không tự sinh ID thay payload.",
                attempt,
                snapshot)
            : SendRejectionAsync(
                commandId ?? string.Empty,
                commandType,
                $"{commandLabel} có ID rỗng/không hợp lệ; không thực thi và không tự sinh ID thay payload.",
                attempt);

    private Task SendInvalidAttemptAsync(
        string? commandId,
        string commandType,
        string commandLabel,
        bool? currentLocked = null) =>
        currentLocked is { } snapshot
            ? SendRejectionAsync(
                commandId ?? string.Empty,
                commandType,
                $"{commandLabel} có Attempt âm/không hợp lệ; không thực thi.",
                0,
                snapshot)
            : SendRejectionAsync(
                commandId ?? string.Empty,
                commandType,
                $"{commandLabel} có Attempt âm/không hợp lệ; không thực thi.",
                0);

    private static bool IsValidAttempt(int attempt) => attempt >= 0;

    private void UpdateReplyAttempt(
        CommandRecord record,
        int attempt,
        Func<AckResponsePayload, Task> replyCallback,
        long ownerGeneration)
    {
        lock (_dedupGate)
        {
            if (ownerGeneration < record.OwnerGeneration)
            {
                return;
            }

            if (ownerGeneration > record.OwnerGeneration || attempt >= record.ReplyAttempt)
            {
                record.ReplyAttempt = Math.Max(record.ReplyAttempt, attempt);
                record.ReplyCallback = replyCallback;
                record.OwnerGeneration = ownerGeneration;
            }
        }
    }

    private (int Attempt, Func<AckResponsePayload, Task> Callback) GetReplySnapshot(CommandRecord record)
    {
        lock (_dedupGate)
        {
            return (record.ReplyAttempt, record.ReplyCallback);
        }
    }

    private Func<AckResponsePayload, Task> GetAckCallback() =>
        _ackCallbackProvider?.Invoke() ?? _sendAckCallback;

    private long GetAckOwnerGeneration() => _ackOwnerGenerationProvider?.Invoke() ?? 0;

    private AckResponsePayload BuildAlertAck(EmergencyAlertPayload alert, int attempt) => new()
    {
        CommandId = alert.AlertId,
        Attempt = attempt,
        ClientId = _clientId,
        Hostname = _hostname,
        CommandType = "ALERT_READ",
        Success = true,
        Detail = $"{_hostname} đã xác nhận đọc thông báo: \"{alert.Title}\""
    };

    private AckResponsePayload BuildAlertFailureAck(EmergencyAlertPayload alert, int attempt, string detail) => new()
    {
        CommandId = alert.AlertId,
        Attempt = attempt,
        ClientId = _clientId,
        Hostname = _hostname,
        CommandType = "ALERT_READ",
        Success = false,
        Detail = detail
    };

    private static string FingerprintLock(LockInputPayload cmd) =>
        JsonSerializer.Serialize(new
        {
            cmd.Locked,
            cmd.Message,
            cmd.FailSafeUnlockSeconds
        });

    private static string FingerprintShutdown(ShutdownCommandPayload cmd, bool isCancel) =>
        JsonSerializer.Serialize(new
        {
            Action = isCancel ? "cancel" : "shutdown",
            cmd.DelaySeconds,
            cmd.DryRun,
            cmd.Reason
        });

    private static string FingerprintAlert(EmergencyAlertPayload alert) =>
        JsonSerializer.Serialize(new
        {
            alert.Title,
            alert.Message,
            alert.Severity,
            alert.RequireAck
        });

    private static void TryCancel(CancellationTokenSource? cts)
    {
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Countdown đã kết thúc và dispose; không còn gì để huỷ.
        }
    }

    private static Process? StartWindowsShutdown(string? reason)
    {
        var info = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "shutdown.exe"),
            CreateNoWindow = true,
            UseShellExecute = false
        };
        // Windows tự bật chế độ buộc đóng ứng dụng nếu /t lớn hơn 0.
        info.ArgumentList.Add("/s");
        info.ArgumentList.Add("/t");
        info.ArgumentList.Add("0");
        if (!string.IsNullOrWhiteSpace(reason))
        {
            string comment = new(reason.Where(c => !char.IsControl(c)).Take(80).ToArray());
            if (!string.IsNullOrWhiteSpace(comment))
            {
                info.ArgumentList.Add("/c");
                info.ArgumentList.Add(comment);
            }
        }

        return Process.Start(info);
    }
}

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Nega.Common.Models;
using Nega.Common.Protocol;
using Nega.Common.Security;
using Nega.Server.State;

namespace Nega.Server.TcpServer;

/// <summary>
/// Máy chủ điều khiển TCP trung tâm của Nega (Port 8888):
/// - Chấp nhận kết nối đồng thời từ nhiều máy trạm trong phòng LAN.
/// - Quản lý danh sách phiên kết nối (ClientSession).
/// - Cung cấp các phương thức gửi lệnh điều khiển từ xa tới 1 máy hoặc toàn bộ phòng máy:
///   1) Khóa / Mở khóa chuột và bàn phím (0x03 CMD_LOCK_INPUT)
///   2) Tắt máy từ xa / Hủy tắt máy (0x04 CMD_SHUTDOWN)
///   3) Gửi thông báo khẩn cấp (0x05 CMD_ALERT)
///   4) Chuyển đổi chế độ luồng ảnh JPEG Grid / Zoom HD (0x06 CMD_STREAM_CONFIG)
/// </summary>
public sealed class TcpControlServer : BackgroundService
{
    private readonly WorkstationRegistry _registry;
    private readonly TelemetryService _telemetry;
    private readonly int _tcpPort;
    private readonly IPAddress _bindAddress;
    private readonly int _maxConnections;
    private readonly int _handshakeTimeoutMs;
    private readonly int _sendTimeoutMs;
    private readonly int _dispatchConcurrency;
    private readonly int _pingIntervalMs;
    private readonly int _pongTimeoutMs;

    // Sổ lệnh đang chờ ACK: cổng chặn ACK không ứng với lệnh đã phát tới đúng phiên (P2b1).
    private readonly PendingCommandLedger _ledger;

    // Cửa sổ chờ ACK của một lệnh trong sổ; lệnh shutdown cộng thêm thời gian countdown.
    // Test dùng giá trị ngắn để kiểm đường hết hạn.
    private readonly TimeSpan _pendingTtl;

    // Chỉ một phiên hiện hành cho mỗi ClientId; _sessionGate giữ dictionary phiên và trạng thái registry luôn khớp nhau.
    private readonly ConcurrentDictionary<string, ClientSession> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<ClientSession, Task> _runningSessions = new();
    private readonly object _sessionGate = new();

    // Số kết nối TCP đang sống, tính cả phiên chưa handshake. Tăng ngay sau accept, giảm đúng một lần ở OnSessionClosed.
    private int _liveConnections;

    /// <summary>Cổng thực tế listener đang giữ; hữu ích khi cấu hình cổng 0 để OS cấp cổng.</summary>
    public int BoundPort { get; private set; }

    public TcpControlServer(
        WorkstationRegistry registry,
        TelemetryService telemetry,
        int tcpPort = ProtocolConstants.DefaultTcpControlPort,
        IPAddress? bindAddress = null,
        int maxConnections = ProtocolConstants.MaxConcurrentTcpConnections,
        int handshakeTimeoutMs = ProtocolConstants.TcpHandshakeTimeoutMs,
        int sendTimeoutMs = ProtocolConstants.TcpSendTimeoutMs,
        int dispatchConcurrency = ProtocolConstants.MaxDispatchConcurrency,
        PendingCommandLedger? ledger = null,
        TimeSpan? pendingTtl = null,
        int pingIntervalMs = ProtocolConstants.TcpPingIntervalMs,
        int pongTimeoutMs = ProtocolConstants.TcpPongTimeoutMs)
    {
        if (maxConnections < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxConnections), maxConnections, "Trần kết nối TCP phải lớn hơn 0.");
        }

        if (handshakeTimeoutMs < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(handshakeTimeoutMs), handshakeTimeoutMs, "Hạn handshake phải lớn hơn 0 ms.");
        }

        if (sendTimeoutMs < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(sendTimeoutMs), sendTimeoutMs, "Hạn gửi phải lớn hơn 0 ms.");
        }

        if (dispatchConcurrency < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(dispatchConcurrency), dispatchConcurrency, "Số lần gửi song song phải lớn hơn 0.");
        }

        if (pingIntervalMs < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(pingIntervalMs), pingIntervalMs, "Chu kỳ PING phải lớn hơn 0 ms.");
        }

        if (pongTimeoutMs < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(pongTimeoutMs), pongTimeoutMs, "Hạn PONG phải lớn hơn 0 ms.");
        }

        _registry = registry;
        _telemetry = telemetry;
        _tcpPort = tcpPort;
        _bindAddress = bindAddress ?? IPAddress.Any;
        _maxConnections = maxConnections;
        _handshakeTimeoutMs = handshakeTimeoutMs;
        _sendTimeoutMs = sendTimeoutMs;
        _dispatchConcurrency = dispatchConcurrency;
        _pingIntervalMs = pingIntervalMs;
        _pongTimeoutMs = pongTimeoutMs;
        _ledger = ledger ?? new PendingCommandLedger();
        _pendingTtl = pendingTtl ?? PendingCommandLedger.DefaultTtl;
        if (_pendingTtl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(pendingTtl), _pendingTtl, "Hạn sổ lệnh phải lớn hơn 0.");
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var listener = new TcpListener(_bindAddress, _tcpPort);
        listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        listener.Start();
        BoundPort = ((IPEndPoint)listener.LocalEndpoint).Port;

        _telemetry.AddLog("TCP", $"Khởi động máy chủ TCP Control & JPEG Stream trên cổng :{BoundPort}");

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                System.Net.Sockets.TcpClient tcpClient = await listener.AcceptTcpClientAsync(stoppingToken).ConfigureAwait(false);

                // Trần kết nối đang sống, tính cả phiên chưa handshake: vượt trần thì đóng ngay kết nối mới,
                // không đụng tới các phiên đang chạy.
                if (Interlocked.Increment(ref _liveConnections) > _maxConnections)
                {
                    Interlocked.Decrement(ref _liveConnections);
                    string remote = (tcpClient.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "?";
                    _telemetry.AddLog("TCP", $"Từ chối kết nối TCP từ {remote}: đã đủ trần {_maxConnections} kết nối đang sống");
                    tcpClient.Close();
                    continue;
                }

                var session = new ClientSession(
                    tcpClient,
                    _registry,
                    _telemetry,
                    _ledger,
                    RegisterClientSessionAsync,
                    OnSessionClosed,
                    _handshakeTimeoutMs,
                    _sendTimeoutMs,
                    _pingIntervalMs,
                    _pongTimeoutMs);

                // Theo dõi cả phiên chưa handshake để dừng server không bỏ sót socket nào.
                Task run = session.RunSessionAsync(stoppingToken);
                _runningSessions[session] = run;
                if (run.IsCompleted)
                {
                    // Phiên lỗi ngay trước khi kịp theo dõi thì tự gỡ ở OnSessionClosed, không để lại mục rác.
                    _runningSessions.TryRemove(session, out _);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Server shutting down
        }
        finally
        {
            listener.Stop();

            KeyValuePair<ClientSession, Task>[] open = _runningSessions.ToArray();
            foreach (var pair in open)
            {
                pair.Key.Close();
            }

            foreach (var pair in open)
            {
                try
                {
                    await pair.Value.ConfigureAwait(false);
                }
                catch
                {
                    // Phiên đã được đóng; exception của vòng đọc/ghi không còn giá trị xử lý ở đây.
                }
            }
        }
    }

    /// <summary>
    /// Test seam: thay task của phiên cũ trong lúc chờ thay phiên, để kiểm chứng hạn handshake và dừng server
    /// bao phủ đúng lúc callback đang chờ. Null trong sản phẩm — không đổi hành vi khi không được đặt.
    /// </summary>
    internal Func<ClientSession, Task>? ReplacementWaitOverride { get; set; }

    /// <summary>Test seam: phiên hiện hành của ClientId, để test đặt <see cref="ClientSession.WriteOverride"/>.</summary>
    internal ClientSession? SessionForTest(string clientId)
        => _sessions.TryGetValue(clientId, out ClientSession? session) ? session : null;

    /// <summary>Test seam: sổ lệnh đang chờ ACK, để đặt trần/hạn nhỏ và kiểm số mục còn lại.</summary>
    internal PendingCommandLedger LedgerForTest => _ledger;

    /// <summary>
    /// Đăng ký phiên hiện hành cho ClientId. Phiên cũ cùng ClientId bị đóng và chờ kết thúc
    /// để không còn task/socket nào của phiên cũ chạm vào trạng thái của phiên mới.
    /// </summary>
    private async Task RegisterClientSessionAsync(HandshakePayload hs, ClientSession session, CancellationToken ct)
    {
        ClientSession? replaced;
        WorkstationState state;

        // OnWorkstationUpdated chạy trong lock này; handler không được gọi lại đăng ký/hủy phiên.
        lock (_sessionGate)
        {
            _sessions.TryGetValue(hs.ClientId, out replaced);
            _sessions[hs.ClientId] = session;
            state = _registry.UpsertFromTcpHandshake(hs, session.RemoteIp);
        }

        _telemetry.AddLog("TCP", $"Kết nối TCP thành công: {state.Hostname} ({state.IpAddress})");

        if (replaced is not null && !ReferenceEquals(replaced, session))
        {
            _telemetry.AddLog("TCP", $"Phiên TCP cũ của {hs.ClientId} bị thay thế, đã đóng kết nối cũ");
            replaced.Close();

            if (_runningSessions.TryGetValue(replaced, out Task? oldRun))
            {
                Task waitTarget = ReplacementWaitOverride?.Invoke(session) ?? oldRun;
                try
                {
                    // Chờ phiên cũ đóng nhưng không vượt hạn handshake của phiên mới hay lệnh dừng server.
                    // Chỉ cancel vòng đọc sẽ để task phiên kẹt ở đây vô hạn và giữ slot.
                    await waitTarget.WaitAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Hết hạn handshake hoặc dừng server khi đang chờ thay phiên: phiên mới tự đóng theo token.
                }
                catch
                {
                    // Phiên cũ đã đóng; lỗi của nó không ảnh hưởng phiên mới.
                }
            }
        }
    }

    /// <summary>
    /// Gỡ phiên khỏi danh sách chạy. Chỉ phiên đang là hiện hành của ClientId mới được đánh dấu ngắt,
    /// nên phiên cũ đóng muộn không xóa nhầm phiên mới.
    /// </summary>
    private void OnSessionClosed(ClientSession session)
    {
        // Trả slot đúng một lần: OnSessionClosed chạy một lần khi task phiên kết thúc
        // (EOF, lỗi, hết hạn handshake, dừng server hoặc bị thay phiên).
        Interlocked.Decrement(ref _liveConnections);

        _runningSessions.TryRemove(session, out _);

        string? clientId = session.ClientId;
        if (string.IsNullOrEmpty(clientId))
        {
            return;
        }

        bool removed = false;
        lock (_sessionGate)
        {
            if (_sessions.TryGetValue(clientId, out ClientSession? current) && ReferenceEquals(current, session))
            {
                _sessions.TryRemove(clientId, out _);
                _registry.MarkTcpDisconnected(clientId);
                removed = true;
            }
        }

        if (removed)
        {
            _telemetry.AddLog("TCP", $"Máy trạm {clientId} đã ngắt kết nối TCP");
        }
    }

    /// <summary>
    /// Gửi lệnh Khóa hoặc Mở khóa chuột &amp; bàn phím (0x03 CMD_LOCK_INPUT) tới 1 máy hoặc toàn bộ phòng ("ALL").
    /// </summary>
    public async Task<int> SendLockInputCommandAsync(
        string targetClientId,
        bool locked,
        string? customMessage = null,
        string actorUsername = "host",
        CancellationToken ct = default)
    {
        var payload = new LockInputPayload
        {
            Locked = locked,
            Message = string.IsNullOrWhiteSpace(customMessage)
                ? "MÁY TRẠM ĐANG BỊ KHÓA BỞI GIẢNG VIÊN / QUẢN TRỊ VIÊN"
                : customMessage,
            FailSafeUnlockSeconds = ProtocolConstants.FailSafeAutoUnlockSeconds
        };

        PacketEnvelope packet = PacketEnvelope.FromJson(PacketType.CmdLockInput, payload);

        // Agent ACK đúng loại theo đúng payload đã gửi: khóa đi thì chờ LOCK, mở khóa đi thì chờ UNLOCK.
        var spec = new PendingCommandSpec(
            payload.CommandId,
            new[] { locked ? "LOCK" : "UNLOCK" },
            _pendingTtl);

        int sentCount = await DispatchPacketAsync(targetClientId, packet, spec, ct).ConfigureAwait(false);

        string actionText = locked ? "Khóa chuột/bàn phím" : "Mở khóa chuột/bàn phím";
        _telemetry.AddLog("LOCK", $"[@{actorUsername}] Đã gửi lệnh {actionText} tới {(targetClientId == "ALL" ? $"toàn bộ ({sentCount} máy)" : targetClientId)}");
        return sentCount;
    }

    /// <summary>
    /// Gửi Thông báo khẩn cấp (0x05 CMD_ALERT) hiển thị cửa sổ AlwaysOnTop trên máy trạm.
    /// </summary>
    public async Task<(string AlertId, int SentCount)> SendEmergencyAlertCommandAsync(
        string targetClientId,
        string title,
        string message,
        string severity = "urgent",
        string actorUsername = "host",
        CancellationToken ct = default)
    {
        var payload = new EmergencyAlertPayload
        {
            Title = string.IsNullOrWhiteSpace(title) ? "THÔNG BÁO KHẨN TỪ GIẢNG VIÊN" : title.Trim(),
            Message = message.Trim(),
            Severity = severity,
            RequireAck = true
        };

        IReadOnlyList<ClientSession> targets = ResolveTargetSessions(targetClientId);
        _telemetry.RegisterAlertBroadcast(payload, targets.Count);

        PacketEnvelope packet = PacketEnvelope.FromJson(PacketType.CmdAlert, payload);
        var spec = new PendingCommandSpec(
            payload.AlertId,
            new[] { "ALERT_READ" },
            _pendingTtl);

        int sentCount = await DispatchToSessionsAsync(targets, packet, spec, ct).ConfigureAwait(false);

        _telemetry.AddLog("ALERT", $"[@{actorUsername}] Đã phát thông báo khẩn \"{payload.Title}\" tới {sentCount} máy trạm");
        return (payload.AlertId, sentCount);
    }

    /// <summary>
    /// Gửi lệnh Tắt máy từ xa hoặc Hủy lệnh tắt máy (0x04 CMD_SHUTDOWN).
    /// </summary>
    public async Task<int> SendShutdownCommandAsync(
        string targetClientId,
        string action,
        int delaySeconds,
        bool dryRun,
        string reason,
        string actorUsername = "host",
        CancellationToken ct = default)
    {
        bool effectiveDryRun = dryRun || !NegaRuntimeConfig.Current.AllowRealShutdown;
        var payload = new ShutdownCommandPayload
        {
            Action = action,
            DelaySeconds = Math.Clamp(delaySeconds, 5, 300),
            DryRun = effectiveDryRun,
            Reason = string.IsNullOrWhiteSpace(reason) ? "Kết thúc ca thực hành phòng máy" : reason.Trim()
        };

        PacketEnvelope packet = PacketEnvelope.FromJson(PacketType.CmdShutdown, payload);

        // Agent chỉ đi một nhánh: action cancel trả CANCEL_SHUTDOWN rồi kết thúc; action shutdown trả
        // SHUTDOWN ngay và SHUTDOWN_COMPLETED sau countdown. Vì vậy spec phải theo action, không dùng
        // chung một bộ loại cho cả hai (nếu không, ACK sai nghĩa vẫn qua cổng và bật cờ chờ tắt máy).
        bool isCancel = string.Equals(action, "cancel", StringComparison.OrdinalIgnoreCase);
        PendingCommandSpec spec = isCancel
            ? new PendingCommandSpec(
                payload.CommandId,
                new[] { "CANCEL_SHUTDOWN" },
                _pendingTtl,
                "CANCEL_SHUTDOWN")
            : new PendingCommandSpec(
                payload.CommandId,
                new[] { "SHUTDOWN", "SHUTDOWN_COMPLETED" },
                // Hạn hữu hạn nhưng phải bao phủ countdown 5..300 s cộng cửa sổ chờ ACK hoàn tất.
                _pendingTtl + TimeSpan.FromSeconds(payload.DelaySeconds),
                "SHUTDOWN_COMPLETED");

        int sentCount = await DispatchPacketAsync(targetClientId, packet, spec, ct).ConfigureAwait(false);

        string logDesc = isCancel
            ? $"[@{actorUsername}] Đã gửi lệnh HỦY TẮT MÁY tới {sentCount} máy trạm"
            : $"[@{actorUsername}] Đã gửi lệnh TẮT MÁY (trễ {payload.DelaySeconds}s, {(effectiveDryRun ? "Safe Mode" : "Tắt thật")}) tới {sentCount} máy trạm";
        _telemetry.AddLog("SHUTDOWN", logDesc);
        return sentCount;
    }

    /// <summary>
    /// Điều chỉnh chất lượng luồng JPEG (0x06 CMD_STREAM_CONFIG): chuyển giữa Grid View (480x270) và Zoom HD (960x540).
    /// </summary>
    public async Task<bool> SetClientStreamModeAsync(string clientId, string mode, CancellationToken ct = default)
    {
        bool isZoom = string.Equals(mode, "zoom", StringComparison.OrdinalIgnoreCase);
        StreamConfigPayload cfg = isZoom
            ? StreamConfigPayload.CreateZoomHd()
            : StreamConfigPayload.CreateGridDefault();

        _registry.SetStreamMode(clientId, cfg.Mode);

        if (_sessions.TryGetValue(clientId, out ClientSession? session))
        {
            PacketEnvelope packet = PacketEnvelope.FromJson(PacketType.CmdStreamConfig, cfg);
            bool ok = await session.SendPacketAsync(packet, ct).ConfigureAwait(false);
            if (ok)
            {
                _telemetry.IncrementCommandsSent();
                _telemetry.AddLog("TCP", $"Chuyển luồng {clientId} sang chế độ {(isZoom ? "ZOOM HD (960x540 @ 10 FPS)" : "GRID (480x270 @ 3 FPS)")}");
            }
            return ok;
        }
        return false;
    }

    private IReadOnlyList<ClientSession> ResolveTargetSessions(string targetClientId)
    {
        if (string.IsNullOrWhiteSpace(targetClientId) ||
            string.Equals(targetClientId, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            return _sessions.Values.ToList();
        }

        return _sessions.TryGetValue(targetClientId, out ClientSession? single)
            ? new List<ClientSession> { single }
            : Array.Empty<ClientSession>();
    }

    private async Task<int> DispatchPacketAsync(
        string targetClientId,
        PacketEnvelope packet,
        PendingCommandSpec spec,
        CancellationToken ct = default)
    {
        IReadOnlyList<ClientSession> targets = ResolveTargetSessions(targetClientId);
        return await DispatchToSessionsAsync(targets, packet, spec, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Gửi tới nhiều phiên với concurrency hữu hạn: một peer chậm chỉ giữ một slot trong hạn gửi của nó,
    /// không chặn các peer còn lại. Lỗi/huỷ của một phiên không làm hỏng cả đợt.
    /// sentCount là số lần ghi thành công lên socket, <b>không</b> phải số Agent đã thực thi.
    /// </summary>
    private async Task<int> DispatchToSessionsAsync(
        IReadOnlyList<ClientSession> targets,
        PacketEnvelope packet,
        PendingCommandSpec spec,
        CancellationToken ct = default)
    {
        if (targets.Count == 0)
        {
            return 0;
        }

        using var gate = new SemaphoreSlim(_dispatchConcurrency, _dispatchConcurrency);
        var sends = new Task<bool>[targets.Count];
        for (int i = 0; i < targets.Count; i++)
        {
            sends[i] = SendOneAsync(targets[i], packet, spec, gate, ct);
        }

        bool[] results = await Task.WhenAll(sends).ConfigureAwait(false);
        int count = 0;
        foreach (bool ok in results)
        {
            if (ok)
            {
                count++;
                _telemetry.IncrementCommandsSent();
            }
        }
        return count;
    }

    private async Task<bool> SendOneAsync(
        ClientSession session,
        PacketEnvelope packet,
        PendingCommandSpec spec,
        SemaphoreSlim gate,
        CancellationToken ct)
    {
        try
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false; // huỷ trước khi tới lượt: không gửi, không ảnh hưởng peer khác
        }


        bool registered = false;
        bool sent = false;
        try
        {
            // Đăng ký **trước** write và chỉ khi target đã tới lượt: ACK có thể về trước khi
            // await SendPacketAsync trả về, nên đăng ký sau sẽ làm mất ACK đến nhanh.
            if (!_ledger.TryRegister(session, spec))
            {
                _telemetry.AddLog(
                    "TCP",
                    $"Sổ lệnh đầy hoặc trùng lệnh đang chờ (trần {_ledger.Capacity}); không gửi lệnh {spec.CommandId} tới {session.ClientId}");
                return false;
            }

            registered = true;
            sent = await session.SendPacketAsync(packet, ct).ConfigureAwait(false);
            return sent;
        }
        catch
        {
            return false; // một peer lỗi không làm hỏng cả đợt
        }
        finally
        {
            // Chỉ thu hồi khi lệnh **không** được ghi trọn: Agent không nhận lệnh nên ACK lạc phải vô hiệu.
            // Ghi thành công thì phải giữ entry để ACK (kể cả ACK đến trước khi hàm này trả về) được chấp nhận;
            // entry đó tự hết hạn theo TTL. Thu hồi vô điều kiện sẽ làm mất đúng những ACK nhanh nhất.
            if (registered && !sent)
            {
                _ledger.Remove(session, spec.CommandId);
            }

            gate.Release();
        }
    }
}

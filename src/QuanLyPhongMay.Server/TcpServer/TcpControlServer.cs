using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Common.Security;
using QuanLyPhongMay.Server.State;

namespace QuanLyPhongMay.Server.TcpServer;

/// <summary>
/// Máy chủ điều khiển TCP trung tâm của QuanLyPhongMay (Port 8888):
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
    public sealed record RetrySendResult(RetryReservationOutcome Outcome, int Attempt, bool Sent, PendingCommandResult? CachedResult = null);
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
    private readonly TcpTlsServerOptions? _tlsOptions;

    // Sổ lệnh đang chờ ACK: cổng chặn ACK không ứng với lệnh đã phát tới đúng phiên (P2b1).
    private readonly PendingCommandLedger _ledger;

    // Sổ descriptor retry (P2d2/T3): chỉ giữ bằng chứng để retry sau này, không đổi hành vi phát lệnh.
    private readonly RetryDescriptorRegistry _retryDescriptors;
    private readonly RetryReservationCoordinator _retryReservations;

    // Cửa sổ chờ ACK của một lệnh trong sổ; lệnh shutdown cộng thêm thời gian countdown.
    // Test dùng giá trị ngắn để kiểm đường hết hạn.
    private readonly TimeSpan _pendingTtl;

    // Vòng hết hạn chủ động thuộc vòng đời Server: không phụ thuộc traffic mới. Poll 100 ms là
    // lựa chọn thiết kế cho quy mô phòng máy nhỏ, chưa đo tải; deadline trong ledger vẫn đơn điệu.
    // Là tham số constructor (không phải hằng) để test R2 hạ được tần suất vòng này và để vận hành chỉnh.
    private static readonly TimeSpan DefaultExpiryPollInterval = TimeSpan.FromMilliseconds(100);
    private readonly TimeSpan _expiryPollInterval;
    private Task? _expiryLoop;

    // Chỉ một phiên hiện hành cho mỗi ClientId; _sessionGate giữ dictionary phiên và trạng thái registry luôn khớp nhau.
    private readonly ConcurrentDictionary<string, ClientSession> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<ClientSession, Task> _runningSessions = new();
    private readonly object _sessionGate = new();

    // Số kết nối TCP đang sống, tính cả phiên chưa handshake. Tăng ngay sau accept, giảm đúng một lần ở OnSessionClosed.
    private int _liveConnections;

    /// <summary>Cổng thực tế listener đang giữ; hữu ích khi cấu hình cổng 0 để OS cấp cổng.</summary>
    public int BoundPort { get; private set; }

    internal LessonStore Lessons { get; init; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuanLyPhongMay", "Lessons"));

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
        int pongTimeoutMs = ProtocolConstants.TcpPongTimeoutMs,
        RetryDescriptorRegistry? retryDescriptors = null,
        TimeSpan? expiryPollInterval = null,
        TcpTlsServerOptions? tlsOptions = null)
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
        _retryDescriptors = retryDescriptors ?? new RetryDescriptorRegistry();
        _retryReservations = new RetryReservationCoordinator(_ledger, _retryDescriptors);
        if (tlsOptions is not null)
        {
            TcpTlsOptionsValidator.ValidateServer(tlsOptions);
        }
        _tlsOptions = tlsOptions;
        _pendingTtl = pendingTtl ?? PendingCommandLedger.DefaultTtl;
        if (_pendingTtl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(pendingTtl), _pendingTtl, "Hạn sổ lệnh phải lớn hơn 0.");
        }

        _expiryPollInterval = expiryPollInterval ?? DefaultExpiryPollInterval;
        if (_expiryPollInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(expiryPollInterval), _expiryPollInterval, "Chu kỳ vòng hết hạn phải lớn hơn 0.");
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var listener = new TcpListener(_bindAddress, _tcpPort);
        listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        listener.Start();
        BoundPort = ((IPEndPoint)listener.LocalEndpoint).Port;

        _telemetry.AddLog("TCP", $"Khởi động máy chủ TCP Control & JPEG Stream trên cổng :{BoundPort}");

        // Vòng hết hạn có lifetime riêng, linked với token dừng server. Finally luôn Cancel + await
        // trước khi đóng phiên, nên Stop không để lại vòng nền và pending được kết thúc bởi close.
        using var expiryCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        Task expiryLoop = CommandExpiryLoopAsync(expiryCts.Token);
        _expiryLoop = expiryLoop;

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
                    _retryDescriptors,
                    RegisterClientSessionAsync,
                    OnSessionClosed,
                    _handshakeTimeoutMs,
                    _sendTimeoutMs,
                    _pingIntervalMs,
                    _pongTimeoutMs,
                    OnSessionWriteFailure,
                    _tlsOptions) { Lessons = Lessons };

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

            // Dừng vòng hết hạn trước khi đóng phiên: sau khi Stop bắt đầu, pending chỉ được kết thúc
            // bởi close (SessionLost), không có timeout muộn chạy tiếp trong lúc/ sau shutdown.
            expiryCts.Cancel();
            try
            {
                await expiryLoop.ConfigureAwait(false);
            }
            catch
            {
                // Vòng hết hạn chỉ thoát bằng cancel; lỗi của nó không được che việc đóng phiên.
            }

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

            // Dọn descriptor sau khi phiên đã đóng: kết quả SessionLost kịp ghép vào descriptor, rồi sổ
            // đóng một chiều nên không callback/lần phát nào tạo lại được sau khi Server dừng.
            _retryDescriptors.Clear();
        }
    }

    /// <summary>
    /// Vòng hết hạn chủ động. Chạy dù không có traffic mới; mỗi vòng lấy deadline gần nhất từ ledger
    /// (đồng hồ đơn điệu) nhưng không ngủ quá <see cref="_expiryPollInterval"/> để entry mới có hạn
    /// ngắn vẫn được xử lý đúng lúc. Log được ghi ngoài lock của ledger.
    /// </summary>
    private async Task CommandExpiryLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                TimeSpan wait = _ledger.TimeUntilNextExpiry() ?? _expiryPollInterval;
                if (wait > _expiryPollInterval)
                {
                    wait = _expiryPollInterval;
                }
                else if (wait < TimeSpan.Zero)
                {
                    wait = TimeSpan.Zero;
                }

                await Task.Delay(wait, ct).ConfigureAwait(false);
                LogExpiredResults(_ledger.ExpireDue());
            }
        }
        catch (OperationCanceledException)
        {
            // Stop hoặc server kết thúc: vòng hết hạn thuộc lifetime của Server, không chạy tiếp.
        }
    }

    private void LogExpiredResults(IReadOnlyList<PendingCommandResult> results)
    {
        for (int i = 0; i < results.Count; i++)
        {
            PendingCommandResult result = results[i];

            // Danh sách này có thể chứa kết quả của **máy khác** (purge toàn cục của TryRegister), nên
            // ghép theo registration của chính result — không suy từ caller/phiên đang log.
            _retryDescriptors.TryAttachResult(result);

            if (result.Kind != PendingCommandResultKind.Expired)
            {
                continue;
            }

            string partial = result.ObservedAckTypes.Count == 0
                ? string.Empty
                : $" (đã nhận ACK: {string.Join(", ", result.ObservedAckTypes)})";
            _telemetry.AddLog(
                "ACK-TIMEOUT",
                $"Hết hạn chờ ACK cho lệnh {result.CommandId} của {result.ClientId}{partial}. " +
                "Đây là kết quả xử lý lệnh, KHÔNG đồng nghĩa Agent chưa thực thi.");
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

    /// <summary>Test seam: sổ descriptor retry, để đặt trần/tuổi nhỏ và kiểm nội dung đã lưu.</summary>
    internal RetryDescriptorRegistry RetryDescriptorsForTest => _retryDescriptors;
    internal RetryReservationCoordinator RetryReservationsForTest => _retryReservations;

    internal bool TryGetCurrentSession(string clientId, out ClientSession? session)
        => _sessions.TryGetValue(clientId, out session) && !session.IsClosedForRetry;

    public async Task<RetrySendResult> RetryCommandAsync(
        string clientId, string commandId, string actorUsername, CancellationToken ct = default)
    {
        RetryDescriptor? original = _retryDescriptors.TryGet(clientId, commandId);
        if (original is null)
        {
            // Preserve the distinction for a known live client while allowing the existing
            // SessionUnavailable result for a completely unknown/offline target.
            return TryGetCurrentSession(clientId, out _)
                ? new(RetryReservationOutcome.MissingDescriptor, 0, false)
                : new(RetryReservationOutcome.SessionUnavailable, 0, false);
        }

        if (original.Family is not ("LOCK" or "UNLOCK" or "ALERT"))
        {
            return new(RetryReservationOutcome.DeniedKind, original.Attempt, false);
        }

        // A terminal ACK is safe to read from the descriptor after the Agent disconnects:
        // auth/permission is enforced by the HTTP boundary, and this exact (clientId, commandId)
        // lookup prevents a caller from borrowing another client's cached result. Do not reserve,
        // increment attempt, or write a new frame for a cached final result.
        if (original.Terminal is { Kind: PendingCommandResultKind.Acknowledged or PendingCommandResultKind.AckFailed } terminal)
        {
            _telemetry.AddLog("RETRY", $"[@{actorUsername}] cached retry {commandId}/{clientId}: final {terminal.Kind}");
            return new(RetryReservationOutcome.CachedFinal, original.Attempt, false, terminal);
        }

        if (!TryGetCurrentSession(clientId, out ClientSession? session) || session is null)
        {
            return new(RetryReservationOutcome.SessionUnavailable, original.Attempt, false);
        }

        int nextAttempt = original.Attempt + 1;
        JsonNode? json = JsonNode.Parse(original.PayloadSnapshot);
        if (json is not JsonObject payload)
        {
            return new(RetryReservationOutcome.ReservationLost, nextAttempt, false);
        }

        payload["attempt"] = nextAttempt;
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        PacketEnvelope packet = new(original.PacketType, bytes);
        string ackType = original.Family == "ALERT" ? "ALERT_READ" : original.Family;
        var spec = new PendingCommandSpec(commandId, new[] { ackType }, _pendingTtl, attempt: nextAttempt);
        var seed = new RetryDescriptorSeed(original.Family, original.Fingerprint, original.Actor);

        RetryReservationOutcome outcome = _retryReservations.TryReserve(
            session, packet, spec, seed, out RetryDescriptor? advanced,
            out PendingCommandRegistration? registration, out IReadOnlyList<PendingCommandResult> finalized);
        LogExpiredResults(finalized);

        if (outcome != RetryReservationOutcome.Reserved || advanced is null || registration is null)
        {
            PendingCommandResult? cached = original.Terminal is { Kind: PendingCommandResultKind.Acknowledged or PendingCommandResultKind.AckFailed }
                ? original.Terminal : null;
            _telemetry.AddLog("RETRY", $"[@{actorUsername}] retry {commandId}/{clientId}: {outcome}");
            // Coalesced/cached/denied decisions do not consume an attempt. Report the
            // descriptor's current generation so the API cannot imply a frame was reserved.
            return new(outcome, original.Attempt, false, cached);
        }

        bool sent = await session.SendPacketAsync(packet, ct).ConfigureAwait(false);
        if (!sent)
        {
            PendingCommandResult? failed = _ledger.Remove(session, commandId, nextAttempt);
            if (failed is not null) _retryDescriptors.TryAttachResult(failed);
            _telemetry.AddLog("ACK-WRITE", $"[@{actorUsername}] retry {commandId}/{clientId}: write failed");
            return new(RetryReservationOutcome.WriteFailed, nextAttempt, false);
        }

        _telemetry.AddLog("RETRY", $"[@{actorUsername}] retry {commandId}/{clientId}: Reserved attempt {nextAttempt}");
        return new(RetryReservationOutcome.Reserved, nextAttempt, true);
    }

    /// <summary>Test seam: vòng hết hạn chủ động, để chứng minh Stop đã cancel + await nó.</summary>
    internal Task? ExpiryLoopForTest => _expiryLoop;

    /// <summary>
    /// Test seam: chạy **ngay sau** khi pending được đăng ký và **trước** khi descriptor retry được tạo.
    /// Cửa sổ này là thật trong sản phẩm (close/expiry/write-fail của luồng khác có thể chen vào), nhưng
    /// không thể tái hiện tất định bằng sleep. Null trong sản phẩm — không đổi hành vi khi không đặt.
    /// </summary>
    internal Action<ClientSession, PendingCommandSpec>? AfterRegisterOverride { get; set; }

    /// <summary>
    /// Ảnh chụp kết quả lệnh gần nhất (mới nhất trước), tối đa <paramref name="maxCount"/>.
    /// Đây là kết quả xử lý lệnh, không phải trạng thái OS hiện tại sau fail-safe.
    /// </summary>
    public IReadOnlyList<PendingCommandResult> GetRecentCommandResults(int maxCount = 50)
        => _ledger.GetRecentResults(maxCount);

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
        await _screenModeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await ApplyScreenModeAsync(session).ConfigureAwait(false);
        }
        finally
        {
            _screenModeGate.Release();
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
        session.Journal?.Finish();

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

    private void OnSessionWriteFailure(ClientSession session, PacketEnvelope packet)
    {
        (string? commandId, int? attempt) = packet.Type switch
        {
            PacketType.CmdLockInput => packet.DeserializeJson<LockInputPayload>() is { } lockPayload
                ? ((string?)lockPayload.CommandId, (int?)lockPayload.Attempt)
                : (null, (int?)null),
            PacketType.CmdAlert => packet.DeserializeJson<EmergencyAlertPayload>() is { } alertPayload
                ? ((string?)alertPayload.AlertId, (int?)alertPayload.Attempt)
                : (null, (int?)null),
            PacketType.CmdShutdown => packet.DeserializeJson<ShutdownCommandPayload>() is { } shutdownPayload
                ? ((string?)shutdownPayload.CommandId, (int?)shutdownPayload.Attempt)
                : (null, (int?)null),
            _ => (null, (int?)null)
        };
        if (string.IsNullOrEmpty(commandId) || attempt is null)
        {
            return;
        }

        // Match the exact wire generation. An expired write can finish after a retry has
        // registered the same command ID at a newer attempt; it must not consume that entry.
        PendingCommandResult? failed = _ledger.Remove(session, commandId, attempt);
        if (failed is not null)
        {
            _retryDescriptors.TryAttachResult(failed);
        }
    }

    /// <summary>
    /// Gửi lệnh Khóa hoặc Mở khóa chuột &amp; bàn phím (0x03 CMD_LOCK_INPUT) tới 1 máy hoặc toàn bộ phòng ("ALL").
    /// </summary>
    /// <returns>
    /// Số lần ghi lệnh lên socket thành công tại thời điểm trả về — <b>không</b> phải số Agent đã thực thi
    /// hay số ACK thành công. Kết quả thực thi xem <see cref="GetRecentCommandResults"/>.
    /// </returns>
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
        // Attempt lấy từ chính payload để entry và frame không bao giờ lệch số lần gửi.
        var spec = new PendingCommandSpec(
            payload.CommandId,
            new[] { locked ? "LOCK" : "UNLOCK" },
            _pendingTtl,
            attempt: payload.Attempt);

        // LOCK/UNLOCK được phép retry (T4); descriptor giữ payload gốc để retry không nhận payload mới.
        var seed = new RetryDescriptorSeed(
            locked ? "LOCK" : "UNLOCK",
            FingerprintLock(payload),
            actorUsername);

        int sentCount = await DispatchPacketAsync(targetClientId, packet, spec, seed, ct).ConfigureAwait(false);

        string actionText = locked ? "Khóa chuột/bàn phím" : "Mở khóa chuột/bàn phím";
        _telemetry.AddLog("LOCK", $"[@{actorUsername}] Đã gửi lệnh {actionText} tới {(targetClientId == "ALL" ? $"toàn bộ ({sentCount} máy)" : targetClientId)}");
        return sentCount;
    }

    /// <summary>
    /// Gửi Thông báo khẩn cấp (0x05 CMD_ALERT) hiển thị cửa sổ AlwaysOnTop trên máy trạm.
    /// </summary>
    /// <returns>
    /// AlertId để đối chiếu và SentCount là số lần ghi lên socket — không phải số Agent đã hiển thị
    /// hay số ACK thành công. Kết quả thực thi xem <see cref="GetRecentCommandResults"/>.
    /// </returns>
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
            _pendingTtl,
            attempt: payload.Attempt);

        // ALERT được phép retry; mỗi máy nhận một descriptor riêng vì danh tính là (ClientId, AlertId).
        var seed = new RetryDescriptorSeed("ALERT", FingerprintAlert(payload), actorUsername);

        int sentCount = await DispatchToSessionsAsync(targets, packet, spec, seed, ct).ConfigureAwait(false);

        _telemetry.AddLog("ALERT", $"[@{actorUsername}] Đã phát thông báo khẩn \"{payload.Title}\" tới {sentCount} máy trạm");
        return (payload.AlertId, sentCount);
    }

    /// <summary>
    /// Gửi lệnh Tắt máy từ xa hoặc Hủy lệnh tắt máy (0x04 CMD_SHUTDOWN).
    /// </summary>
    /// <returns>
    /// Số lần ghi lệnh lên socket thành công — <b>không</b> phải số Agent đã bắt đầu tắt máy hay
    /// số ACK thành công. Kết quả thực thi xem <see cref="GetRecentCommandResults"/>.
    /// </returns>
    public async Task<int> SendShutdownCommandAsync(
        string targetClientId,
        string action,
        int delaySeconds,
        bool dryRun,
        string reason,
        string actorUsername = "host",
        CancellationToken ct = default)
    {
        bool effectiveDryRun = dryRun || !QuanLyPhongMayRuntimeConfig.Current.AllowRealShutdown;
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
                "CANCEL_SHUTDOWN",
                payload.Attempt)
            : new PendingCommandSpec(
                payload.CommandId,
                new[] { "SHUTDOWN", "SHUTDOWN_COMPLETED" },
                // Hạn hữu hạn nhưng phải bao phủ countdown 5..300 s cộng cửa sổ chờ ACK hoàn tất.
                _pendingTtl + TimeSpan.FromSeconds(payload.DelaySeconds),
                "SHUTDOWN_COMPLETED",
                payload.Attempt);

        // SHUTDOWN/CANCEL không được retry: không có cách phân biệt "ACK mất" với "máy đã tắt/đang đếm
        // ngược", nên đường phát không tạo descriptor (seed null) — không phải lưu rồi từ chối ở T4.
        int sentCount = await DispatchPacketAsync(targetClientId, packet, spec, seed: null, ct).ConfigureAwait(false);

        string logDesc = isCancel
            ? $"[@{actorUsername}] Đã gửi lệnh HỦY TẮT MÁY tới {sentCount} máy trạm"
            : $"[@{actorUsername}] Đã gửi lệnh TẮT MÁY (trễ {payload.DelaySeconds}s, {(effectiveDryRun ? "Safe Mode" : "Tắt thật")}) tới {sentCount} máy trạm";
        _telemetry.AddLog("SHUTDOWN", logDesc);
        return sentCount;
    }

    private readonly SemaphoreSlim _screenModeGate = new(1, 1);
    private ClientSession? _focusedSession;

    /// <summary>Giữ một luồng Zoom cho cả phòng trong vòng đời kết nối HTTP theo dõi.</summary>
    internal async Task<ClientSession?> TryStartScreenFocusAsync(string clientId, CancellationToken ct)
    {
        await _screenModeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_focusedSession is not null ||
                !_sessions.TryGetValue(clientId, out ClientSession? session))
            {
                return null;
            }

            _focusedSession = session;
            await ApplyRoomScreenModeAsync().ConfigureAwait(false);
            return session;
        }
        finally
        {
            _screenModeGate.Release();
        }
    }

    internal async Task StopScreenFocusAsync(ClientSession session)
    {
        await _screenModeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(_focusedSession, session))
            {
                return;
            }
            _focusedSession = null;
            await ApplyRoomScreenModeAsync().ConfigureAwait(false);
        }
        finally
        {
            _screenModeGate.Release();
        }
    }

    private Task ApplyRoomScreenModeAsync() => Parallel.ForEachAsync(
        _sessions.Values,
        new ParallelOptions { MaxDegreeOfParallelism = _dispatchConcurrency },
        async (session, _) => await ApplyScreenModeAsync(session).ConfigureAwait(false));

    private async Task ApplyScreenModeAsync(ClientSession session)
    {
        if (session.ClientId is not { } clientId ||
            !_sessions.TryGetValue(clientId, out ClientSession? current) || !ReferenceEquals(current, session))
        {
            return;
        }

        StreamConfigPayload cfg = _focusedSession switch
        {
            null => StreamConfigPayload.CreateGridDefault(),
            var focused when ReferenceEquals(focused, session) => StreamConfigPayload.CreateZoomHd(),
            _ => new StreamConfigPayload { Mode = "paused", Fps = 0 }
        };

        if (_registry.GetById(clientId)?.StreamMode == cfg.Mode)
        {
            return;
        }

        bool sent = await session.SendPacketAsync(
            PacketEnvelope.FromJson(PacketType.CmdStreamConfig, cfg)).ConfigureAwait(false);
        if (sent)
        {
            lock (_sessionGate)
            {
                if (_sessions.TryGetValue(clientId, out current) && ReferenceEquals(current, session))
                {
                    _registry.SetStreamMode(clientId, cfg.Mode);
                }
            }
        }
        else
        {
            session.Close();
        }
    }

    internal async Task<DeliveryStatus[]> BroadcastClassroomFileAsync(PacketEnvelope file,
        FileDestination destination, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var packet = FileDelivery.Encode(id, destination, file);
        var results = new ConcurrentBag<DeliveryStatus>();
        var targets = _sessions.Values.Where(session => session.AcceptsClassroomFiles).ToArray();
        await Parallel.ForEachAsync(targets, new ParallelOptions
        {
            MaxDegreeOfParallelism = _dispatchConcurrency,
            CancellationToken = ct
        }, async (session, token) =>
        {
            string client = session.ClientId ?? session.RemoteIp;
            if (session.SupportsFileDestinations)
                results.Add(await session.DeliverFileAsync(id, packet, token).ConfigureAwait(false));
            else if (destination != FileDestination.Inbox)
                results.Add(new(client, "Cần cập nhật Agent để lưu trên Z:"));
            else if (await session.SendPacketAsync(file, token).ConfigureAwait(false))
                results.Add(new(client, "Đã gửi · Agent cũ không xác nhận lưu", Legacy: true));
            else results.Add(new(client, "Gửi thất bại"));
        }).ConfigureAwait(false);
        return results.OrderBy(x => x.Client).ToArray();
    }

    internal async Task<int> SendTeacherScreenAsync(byte[] jpeg)
    {
        var packet = new PacketEnvelope(PacketType.TeacherScreenFrame, jpeg);
        int sent = 0;
        await Parallel.ForEachAsync(
            _sessions.Values.Where(session => session.SupportsTeacherScreen),
            new ParallelOptions { MaxDegreeOfParallelism = _dispatchConcurrency },
            async (session, _) =>
            {
                if (await session.SendPacketAsync(packet).ConfigureAwait(false))
                {
                    Interlocked.Increment(ref sent);
                }
            }).ConfigureAwait(false);
        return sent;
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
        RetryDescriptorSeed? seed,
        CancellationToken ct = default)
    {
        IReadOnlyList<ClientSession> targets = ResolveTargetSessions(targetClientId);
        return await DispatchToSessionsAsync(targets, packet, spec, seed, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Gửi tới nhiều phiên với concurrency hữu hạn: một peer chậm chỉ giữ một slot trong hạn gửi của nó,
    /// không chặn các peer còn lại. Lỗi/huỷ của một phiên không làm hỏng cả đợt.
    /// sentCount là số lần ghi thành công lên socket, <b>không</b> phải số Agent đã thực thi.
    /// <paramref name="seed"/> null nghĩa là lệnh này không được retry nên không giữ descriptor.
    /// </summary>
    private async Task<int> DispatchToSessionsAsync(
        IReadOnlyList<ClientSession> targets,
        PacketEnvelope packet,
        PendingCommandSpec spec,
        RetryDescriptorSeed? seed,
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
            sends[i] = SendOneAsync(targets[i], packet, spec, seed, gate, ct);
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
        RetryDescriptorSeed? seed,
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
            if (!_ledger.TryRegister(
                session,
                spec,
                out PendingCommandRegistration? registration,
                out IReadOnlyList<PendingCommandResult> expired))
            {
                LogExpiredResults(expired);
                _telemetry.AddLog(
                    "TCP",
                    $"Sổ lệnh đầy hoặc trùng lệnh đang chờ (trần {_ledger.Capacity}); không gửi lệnh {spec.CommandId} tới {session.ClientId}");
                return false;
            }

            LogExpiredResults(expired);
            registered = true;

            // Cửa sổ thật giữa đăng ký pending và tạo descriptor: close/expiry/write-fail của luồng khác
            // có thể kết thúc entry ngay tại đây. Descriptor tạo sau vẫn phải thấy terminal (đọc từ
            // registration), nếu không nó treo "đang chờ" dù ledger đã kết thúc.
            AfterRegisterOverride?.Invoke(session, spec);

            // Descriptor tạo sau khi pending đã đăng ký và **trước** khi ghi: lệnh ghi hỏng vẫn có bản ghi
            // để retry (WriteFailed là kết quả được phép retry), còn lệnh bị từ chối đăng ký thì không có
            // descriptor vì nó chưa từng được phát. Sổ descriptor đầy/đóng không bao giờ chặn lệnh.
            if (seed is { } descriptorSeed)
            {
                _retryDescriptors.TryAdd(session, packet, spec, descriptorSeed, registration!);
            }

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
                PendingCommandResult? failed = _ledger.Remove(session, spec.CommandId, spec.Attempt);
                if (failed is not null)
                {
                    // Kết quả WriteFailed là kết quả của attempt này; ghép vào descriptor để T4 biết
                    // trạng thái cuối mà không phải suy từ log. Danh tính lấy từ result (registration).
                    _retryDescriptors.TryAttachResult(failed);
                    _telemetry.AddLog(
                        "ACK-WRITE",
                        $"Không ghi được lệnh {failed.CommandId} tới {failed.ClientId}; chưa có xác nhận thực thi.");
                }
            }

            gate.Release();
        }
    }

    /// <summary>
    /// Canonical JSON của các trường ảnh hưởng hành vi; **bỏ** CommandId/Attempt/timestamp theo hợp đồng §2.5.
    /// So bằng chuỗi là đủ để phát hiện "cùng ID nhưng payload khác"; hash chỉ cần nếu muốn rút gọn.
    /// </summary>
    private static string FingerprintLock(LockInputPayload payload) =>
        JsonSerializer.Serialize(new { payload.Locked, payload.Message, payload.FailSafeUnlockSeconds });

    private static string FingerprintAlert(EmergencyAlertPayload payload) =>
        JsonSerializer.Serialize(new { payload.Title, payload.Message, payload.Severity, payload.RequireAck });
}

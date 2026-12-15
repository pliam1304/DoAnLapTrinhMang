using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Common.Security;
using QuanLyPhongMay.Server.State;

namespace QuanLyPhongMay.Server.TcpServer;

/// <summary>
/// Quản lý phiên kết nối TCP song công (Full-Duplex) với một máy trạm cụ thể tại QuanLyPhongMay Server.
/// - Luồng Đọc (ReceiveLoop): Giải mã khung nhị phân PacketFramer (0x01 HANDSHAKE, 0x02 SCREEN_FRAME, 0x07 ACK, 0x08 PONG).
/// - Luồng Ghi (SendPacketAsync): Đồng bộ hóa bằng SemaphoreSlim để tránh trộn byte giữa gói Ping và gói lệnh điều khiển.
/// Vòng đời: mọi nhánh kết thúc (EOF, lỗi, cancel) đều đóng socket, chờ hai vòng lặp dừng rồi mới báo phiên đã đóng.
/// </summary>
public sealed partial class ClientSession : IAsyncDisposable
{
    private readonly System.Net.Sockets.TcpClient _tcpClient;
    private readonly WorkstationRegistry _registry;
    private readonly TelemetryService _telemetry;
    private readonly PendingCommandLedger _ledger;
    private readonly RetryDescriptorRegistry _retryDescriptors;
    private readonly Func<HandshakePayload, ClientSession, CancellationToken, Task> _onHandshake;
    private readonly Action<ClientSession> _onClosed;
    private readonly Action<ClientSession, PacketEnvelope>? _onWriteFailure;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly object _retryLifecycleGate = new();
    private readonly int _sendTimeoutMs;
    private readonly int _pingIntervalMs;
    private readonly int _pongTimeoutMs;

    // Deadline handshake: một hạn duy nhất tính từ lúc accept, không gia hạn theo từng byte nhận được.
    private readonly CancellationTokenSource _handshakeCts = new();

    // Báo handshake đã xong để vòng PING không gửi probe trước khi phiên có danh tính.
    private readonly TaskCompletionSource _handshakeCompleted =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Chỉ một probe đang chờ tại một thời điểm. SentAtUnixMs trên wire mang token tăng dần,
    // không mang giờ peer; RTT và hạn dùng elapsed đơn điệu của máy chủ.
    private readonly object _probeGate = new();
    private TaskCompletionSource<long>? _probeWaiter;
    private long _pendingProbeId;
    private long _pendingProbeStartedTimestamp;
    private long _nextProbeId;
    private long _lastAcceptedProbeId;

    // Token vòng đời phiên (hạn handshake + dừng server), dùng để huỷ lần gửi đang chờ.
    private CancellationToken _lifetime = CancellationToken.None;

    private Stream? _stream;
    private X509Certificate2? _peerCertificate;
    private readonly TcpTlsServerOptions? _tlsOptions;
    private int _closed;

    public string? ClientId { get; private set; }
    internal bool AcceptsClassroomFiles { get; private set; }
    public string RemoteIp { get; }
    internal bool SupportsTeacherScreen { get; private set; }
    internal MonitorJournal? Journal { get; private set; }

    internal bool IsClosedForRetry => Volatile.Read(ref _closed) != 0;

    /// <summary>
    /// Serializes retry callers while the reservation point is evaluated. Close flips the lifecycle bit
    /// without waiting, so a close during policy evaluation is observed before registration; a close
    /// after the final check means the reservation linearized first and normal SessionLost cleanup owns it.
    /// </summary>
    internal IDisposable? TryEnterRetryReservation()
    {
        Monitor.Enter(_retryLifecycleGate);
        if (Volatile.Read(ref _closed) != 0)
        {
            Monitor.Exit(_retryLifecycleGate);
            return null;
        }

        return new RetryLifecycleLease(_retryLifecycleGate);
    }

    private sealed class RetryLifecycleLease : IDisposable
    {
        private object? _gate;

        public RetryLifecycleLease(object gate) => _gate = gate;

        public void Dispose()
        {
            object? gate = Interlocked.Exchange(ref _gate, null);
            if (gate is not null) Monitor.Exit(gate);
        }
    }

    /// <summary>
    /// Test seam: thay bước ghi frame (đang giữ write lock) để kiểm chứng hạn gửi, lỗi ghi và peer chậm
    /// mà không phải làm đầy buffer socket. Null trong sản phẩm.
    /// </summary>
    internal Func<PacketEnvelope, CancellationToken, Task>? WriteOverride { get; set; }

    /// <summary>Test seam: token của probe PONG gần nhất đã được chấp nhận trên phiên này.</summary>
    internal long LastAcceptedProbeId => Volatile.Read(ref _lastAcceptedProbeId);

    public ClientSession(
        System.Net.Sockets.TcpClient tcpClient,
        WorkstationRegistry registry,
        TelemetryService telemetry,
        PendingCommandLedger ledger,
        RetryDescriptorRegistry retryDescriptors,
        Func<HandshakePayload, ClientSession, CancellationToken, Task> onHandshake,
        Action<ClientSession> onClosed,
        int handshakeTimeoutMs = ProtocolConstants.TcpHandshakeTimeoutMs,
        int sendTimeoutMs = ProtocolConstants.TcpSendTimeoutMs,
        int pingIntervalMs = ProtocolConstants.TcpPingIntervalMs,
        int pongTimeoutMs = ProtocolConstants.TcpPongTimeoutMs,
        Action<ClientSession, PacketEnvelope>? onWriteFailure = null,
        TcpTlsServerOptions? tlsOptions = null)
    {
        ArgumentNullException.ThrowIfNull(ledger);

        if (handshakeTimeoutMs < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(handshakeTimeoutMs), handshakeTimeoutMs, "Hạn handshake phải lớn hơn 0 ms.");
        }

        if (sendTimeoutMs < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(sendTimeoutMs), sendTimeoutMs, "Hạn gửi phải lớn hơn 0 ms.");
        }

        if (pingIntervalMs < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(pingIntervalMs), pingIntervalMs, "Chu kỳ PING phải lớn hơn 0 ms.");
        }

        if (pongTimeoutMs < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(pongTimeoutMs), pongTimeoutMs, "Hạn PONG phải lớn hơn 0 ms.");
        }

        _tcpClient = tcpClient;
        _tcpClient.NoDelay = true;
        _registry = registry;
        _telemetry = telemetry;
        _ledger = ledger;
        _retryDescriptors = retryDescriptors;
        _onHandshake = onHandshake;
        _onClosed = onClosed;
        _onWriteFailure = onWriteFailure;
        _tlsOptions = tlsOptions;
        _sendTimeoutMs = sendTimeoutMs;
        _pingIntervalMs = pingIntervalMs;
        _pongTimeoutMs = pongTimeoutMs;
        RemoteIp = (_tcpClient.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "127.0.0.1";

        // Arm ngay trong constructor: server tạo phiên liền sau AcceptTcpClientAsync nên mốc này là lúc accept.
        _handshakeCts.CancelAfter(handshakeTimeoutMs);
    }

    public async Task RunSessionAsync(CancellationToken ct)
    {
        _telemetry.Trace("TCP", $"Session accepted peer={RemoteIp} tls={_tlsOptions is not null}");
        CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _handshakeCts.Token);
        _lifetime = linkedCts.Token;

        // Hết hạn handshake hoặc dừng server phải đóng socket ngay. Không dựa vào việc ReadAsync có tôn trọng
        // token hay không (chưa kiểm chứng trên Windows), và cần cho lúc vòng đọc đang kẹt trong callback đăng ký.
        CancellationTokenRegistration closeOnCancel = linkedCts.Token.Register(Close);

        Task? readTask = null;
        Task? pingTask = null;

        try
        {
            _stream = _tcpClient.GetStream();
            if (_tlsOptions is not null)
            {
                var ssl = new SslStream(
                    _stream,
                    leaveInnerStreamOpen: false,
                    ValidateClientCertificate);
                using var tlsCts = CancellationTokenSource.CreateLinkedTokenSource(linkedCts.Token);
                tlsCts.CancelAfter(_tlsOptions.HandshakeTimeout);
                await ssl.AuthenticateAsServerAsync(
                    new SslServerAuthenticationOptions
                    {
                        ServerCertificate = _tlsOptions.ServerCertificate,
                        ClientCertificateRequired = true,
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                        CertificateRevocationCheckMode = X509RevocationMode.NoCheck
                    },
                    tlsCts.Token).ConfigureAwait(false);
                _stream = ssl;
                _telemetry.Trace("TLS", $"TLS authenticated peer={RemoteIp} protocol={ssl.SslProtocol}; awaiting application identity mapping");
                _peerCertificate = ssl.RemoteCertificate as X509Certificate2;
                if (_peerCertificate is null)
                {
                    throw new AuthenticationException("A client certificate is required for the TLS session.");
                }
            }

            readTask = ReceiveLoopAsync(_stream, linkedCts.Token);
            pingTask = PingLoopAsync(linkedCts.Token);

            // Vòng nào kết thúc trước cũng kết thúc phiên; vòng còn lại được cancel và chờ ở finally.
            await Task.WhenAny(readTask, pingTask).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Keep the failure reason in the grouped diagnostic log. The previous generic message made
            // a real Windows/UTM mTLS failure indistinguishable from a normal disconnect.
            string detail = ex is OperationCanceledException
                ? "cancelled/timeout"
                : $"{ex.GetType().Name}: {SanitizeDiagnostic(ex.Message)}";
            _telemetry.Trace("AUTH", $"Session failed peer={RemoteIp}; {detail}");
            _telemetry.Trace("TCP", $"Session interrupted peer={RemoteIp}; {detail}");
        }
        finally
        {
            linkedCts.Cancel();
            Close(); // đóng socket trước để bỏ chặn read/write đang chờ

            if (readTask is not null && pingTask is not null)
            {
                try
                {
                    await Task.WhenAll(readTask, pingTask).ConfigureAwait(false);
                }
                catch
                {
                    // Hai vòng lặp chỉ thoát bằng cancel hoặc socket đã đóng; đã quan sát exception tại đây.
                }
            }

            // Phiên đóng thì mọi lệnh đang chờ của nó không thể được ACK nữa: thu hồi để sổ không phình.
            // Kết quả được trả ra ngoài lock; log ở đây không giữ lock của ledger.
            LogCommandResults(_ledger.RemoveForSession(this));

            _onClosed(this);
            _telemetry.Trace("TCP", $"Session closed peer={RemoteIp}; pending commands removed");

            // Giải phóng theo thứ tự phụ thuộc: bỏ đăng ký → linked token → nguồn hạn. Làm sau WhenAll và
            // _onClosed nên không còn callback/token nào đang dùng; đóng trước Run vẫn đi qua đây.
            closeOnCancel.Dispose();
            linkedCts.Dispose();
            _handshakeCts.Dispose();
            try
            {
                _stream?.Dispose();
            }
            catch
            {
                // Stream ownership ends only after both session tasks have joined.
            }
        }
    }

    private static string SanitizeDiagnostic(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "no message";
        }

        string compact = string.Join(' ', message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return compact.Length <= 300 ? compact : compact[..300] + "...";
    }

    private bool ValidateClientCertificate(
        object sender,
        X509Certificate? certificate,
        X509Chain? chain,
        SslPolicyErrors errors)
    {
        return _tlsOptions is not null
            && certificate is X509Certificate2 peer
            && CertificateLoader.IsTrustedBy(peer, _tlsOptions.TrustAnchor);
    }

    /// <summary>
    /// Đóng socket của phiên. Idempotent: gọi được từ server khi thay phiên/dừng server và từ chính phiên.
    /// </summary>
    public void Close()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return;
        }

        try
        {
            // Shutdown đánh thức read đang chờ trên mọi nền tảng trước khi dispose.
            _tcpClient.Client.Shutdown(SocketShutdown.Both);
        }
        catch
        {
            // Socket đã đóng hoặc chưa kết nối
        }

        try
        {
            _tcpClient.Close();
        }
        catch
        {
            // Ignore
        }
    }

    /// <summary>
    /// Ghi log các kết quả vừa được ledger trả ra ngoài lock. ACK thành công/thất bại đã có log riêng
    /// ở nhánh ACK; ở đây chỉ bổ sung timeout/mất phiên để không báo trùng.
    /// </summary>
    private void LogCommandResults(IReadOnlyList<PendingCommandResult> results)
    {
        for (int i = 0; i < results.Count; i++)
        {
            PendingCommandResult result = results[i];

            // Ghép kết quả cuối vào descriptor retry (nếu có) trước khi log: descriptor chỉ là bằng chứng
            // cho retry tương lai, không thay đổi kết quả hay trạng thái nghiệp vụ. Danh tính lấy từ chính
            // result (registration của entry nguồn) — danh sách `finalized` của TryAccept có thể chứa kết
            // quả hết hạn của **máy khác**, nên không được suy từ `this`.
            _retryDescriptors.TryAttachResult(result);

            switch (result.Kind)
            {
                case PendingCommandResultKind.Expired:
                {
                    string partial = result.ObservedAckTypes.Count == 0
                        ? string.Empty
                        : $" (đã nhận ACK: {string.Join(", ", result.ObservedAckTypes)})";
                    _telemetry.AddLog(
                        "ACK-TIMEOUT",
                        $"Hết hạn chờ ACK cho lệnh {result.CommandId} của {result.ClientId}{partial}. " +
                        "Đây là kết quả xử lý lệnh, KHÔNG đồng nghĩa Agent chưa thực thi.");
                    break;
                }

                case PendingCommandResultKind.SessionLost:
                {
                    string partial = result.ObservedAckTypes.Count == 0
                        ? string.Empty
                        : $" (đã nhận ACK: {string.Join(", ", result.ObservedAckTypes)})";
                    _telemetry.AddLog(
                        "ACK-LOST",
                        $"Mất phiên {result.ClientId} trước khi xác nhận lệnh {result.CommandId}{partial}; chưa có kết quả cuối.");
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Ghi một gói tin lên phiên. Trả false nghĩa là <b>không gửi được</b>: phiên đã đóng, hết hạn chờ
    /// write lock, hoặc caller huỷ trước khi ghi. Huỷ/lỗi sau khi đã vào vùng ghi sẽ đóng phiên vì khung
    /// có thể dở dang và stream không còn đồng bộ.
    /// </summary>
    public async Task<bool> SendPacketAsync(PacketEnvelope envelope, CancellationToken ct = default)
    {
        Stream? stream = _stream;
        if (stream is null || Volatile.Read(ref _closed) != 0)
        {
            return false;
        }

        // Một hạn duy nhất cho cả chờ write lock lẫn ghi frame; huỷ theo caller và vòng đời phiên.
        CancellationTokenSource sendCts;
        try
        {
            sendCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime);
        }
        catch (ObjectDisposedException)
        {
            return false; // phiên đã dọn token vòng đời
        }

        using (sendCts)
        {
            sendCts.CancelAfter(_sendTimeoutMs);

            try
            {
                // Huỷ khi còn chờ lock: chưa ghi byte nào nên chỉ trả false, không đóng phiên.
                await _writeLock.WaitAsync(sendCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return false;
            }

            try
            {
                if (WriteOverride is not null)
                {
                    await WriteOverride(envelope, sendCts.Token).ConfigureAwait(false);
                }
                else
                {
                    await PacketFramer.WriteFrameAsync(stream, envelope.Type, envelope.Payload, sendCts.Token)
                        .ConfigureAwait(false);
                    string detail = "";
                    string? commandId = null;
                    if (envelope.Type == PacketType.CmdLockInput)
                    {
                        try
                        {
                            var cmd = envelope.DeserializeJson<LockInputPayload>();
                            if (cmd != null)
                            {
                                detail = (cmd.Locked ? "Khóa" : "Mở khóa") + $" · lượt {cmd.Attempt + 1}";
                                commandId = cmd.CommandId;
                            }
                        }
                        catch (System.Text.Json.JsonException) { /* Do not affect a completed write. */ }
                    }
                    _telemetry.Network.Tcp("TX", RemoteIp, envelope, detail, commandId);
                }
                if (envelope.Type is not (PacketType.PingPong or PacketType.TeacherScreenFrame))
                    _telemetry.Trace("COMMAND", $"TX peer={RemoteIp} type={envelope.Type} bytes={envelope.Payload.Length}; write complete, awaiting ACK if required");
                return true;
            }
            catch
            {
                // Finalize the pending command before closing the socket. Otherwise the session's
                // asynchronous close cleanup can win the race and misclassify a known write error
                // as SessionLost, losing the retryable WriteFailed descriptor.
                try
                {
                    _onWriteFailure?.Invoke(this, envelope);
                }
                catch
                {
                    // Failure bookkeeping must never prevent the socket from being closed.
                }

                // Đã vào vùng ghi: khung có thể dở dang, không được tái sử dụng stream cho lần gửi sau.
                Close();
                return false;
            }
            finally
            {
                _writeLock.Release();
            }
        }
    }

    private async Task ReceiveLoopAsync(Stream stream, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            PacketEnvelope? packet = await PacketFramer.ReadPacketAsync(stream, ct).ConfigureAwait(false);
            if (packet is null)
            {
                break; // Client đóng kết nối
            }

            if (packet.Type != PacketType.Ack || ClientId is null)
                _telemetry.Network.Tcp("RX", RemoteIp, packet);

            // Cổng handshake: phiên chỉ nhận gói nghiệp vụ sau khi handshake đầu tiên hợp lệ.
            if (ClientId is null)
            {
                if (!await TryAcceptHandshakeAsync(packet, ct).ConfigureAwait(false))
                {
                    return;
                }
                continue;
            }

            switch (packet.Type)
            {
                case PacketType.Handshake:
                    // Danh tính phiên bất biến sau handshake đầu: nhận handshake lặp sẽ để lại identity mồ côi
                    // trong registry vì OnSessionClosed chỉ gỡ được ClientId cuối cùng.
                    _telemetry.AddLog("TCP", $"Từ chối Handshake lặp từ {RemoteIp}: phiên đã đăng ký là {ClientId}");
                    return;

                case PacketType.ScreenFrame:
                {
                    if (!string.IsNullOrEmpty(ClientId) && packet.Payload.Length > 0)
                    {
                        _registry.UpdateScreenFrame(ClientId, packet.Payload);
                        _telemetry.IncrementTcpFrames();
                    }
                    break;
                }

                case PacketType.LessonRequest or PacketType.LessonChunk when _supportsLessons && Lessons is not null:
                    await HandleLessonAsync(packet, ct).ConfigureAwait(false);
                    break;

                case PacketType.MonitorReport when Journal is not null && packet.Payload.Length <= 8192:
                    if (packet.DeserializeJson<MonitorReport>() is { } report)
                        Journal.Accept(report);
                    break;

                case PacketType.FileReceipt when SupportsFileDestinations:
                    CompleteFileDelivery(packet.Payload);
                    break;
                case PacketType.ClassroomFile when AcceptsClassroomFiles:
                {
                    if (ClassroomFile.TryDecode(packet.Payload, out string name, out var content))
                    {
                        try
                        {
                            await ClassroomFileInbox.SaveAsync(ClientId, name, content, ct).ConfigureAwait(false);
                            _telemetry.AddLog("FILE", $"Đã nhận tệp {name} từ {ClientId}");
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            _telemetry.AddLog("FILE", $"Không lưu được tệp {name} từ {ClientId}");
                        }
                    }
                    break;
                }

                case PacketType.Ack:
                {
                    AckResponsePayload? ack;
                    try { ack = packet.DeserializeJson<AckResponsePayload>(); }
                    catch (System.Text.Json.JsonException)
                    {
                        _telemetry.Network.Tcp("RX", RemoteIp, packet, "ACK sai định dạng");
                        throw;
                    }
                    if (ack is null)
                    {
                        _telemetry.Network.Tcp("RX", RemoteIp, packet, "ACK rỗng");
                        break;
                    }

                    // ACK phải thuộc đúng phiên đã handshake; so khớp như dictionary (OrdinalIgnoreCase).
                    // Từ chối trước mọi cập nhật registry/telemetry để máy này không đổi trạng thái máy khác.
                    if (!string.Equals(ack.ClientId, ClientId, StringComparison.OrdinalIgnoreCase))
                    {
                        _telemetry.Network.Tcp("RX", RemoteIp, packet, "Sai máy trạm");
                        _telemetry.AddLog("TCP", $"Từ chối ACK từ {RemoteIp}: ClientId '{ack.ClientId}' không khớp phiên '{ClientId}'");
                        break;
                    }

                    // Chuẩn hóa về ClientId của phiên để nơi tiêu thụ phía sau không tái tạo khác biệt hoa/thường.
                    ack.ClientId = ClientId!;

                    // Cổng thứ hai: ACK phải ứng với một lệnh đã gửi tới đúng phiên này (đúng ID, loại, ClientId).
                    // Chạy sau khi kiểm danh tính phiên nhưng trước mọi side effect registry/telemetry.
                    PendingAckOutcome outcome = _ledger.TryAccept(
                        this,
                        ack,
                        out IReadOnlyList<PendingCommandResult> finalized);
                    _telemetry.Network.Tcp("RX", RemoteIp, packet,
                        outcome != PendingAckOutcome.Accepted ? $"Từ chối · {outcome}" :
                        (ack.Success ? "Agent báo thành công" : "Agent báo lỗi") + $" · lượt {ack.Attempt + 1}",
                        ack.CommandId is { Length: <= 64 } ? ack.CommandId : null);
                    LogCommandResults(finalized);
                    _telemetry.Trace("ACK", $"RX peer={RemoteIp} attempt={ack.Attempt} accepted={outcome} success={ack.Success}; detail omitted");
                    if (outcome != PendingAckOutcome.Accepted)
                    {
                        string reason = outcome switch
                        {
                            PendingAckOutcome.WrongSession => "lệnh thuộc phiên khác",
                            PendingAckOutcome.WrongAttempt => "ACK thuộc lần gửi khác",
                            PendingAckOutcome.WrongType => "loại ACK không thuộc lệnh",
                            PendingAckOutcome.Duplicate => "ACK lặp cho cùng lệnh",
                            _ => "không có lệnh nào đang chờ tương ứng"
                        };
                        _telemetry.AddLog(
                            "TCP",
                            $"Từ chối ACK từ {ClientId}: {reason} (CommandId '{ack.CommandId}', loại '{ack.CommandType}', attempt {ack.Attempt})");
                        break;
                    }

                    _registry.UpdateAckState(ack);
                    _telemetry.RecordAlertAck(ack);

                    // Success=false là Agent báo thất thi: ghi log riêng để không lẫn với ACK thành công
                    // trong nhật ký vận hành, dù trạng thái registry đã từ chối suy ra thành công.
                    _telemetry.AddLog(
                        ack.Success ? ack.CommandType : "ACK-FAIL",
                        $"[ACK] {ack.Detail}");
                    break;
                }

                case PacketType.PingPong:
                {
                    var pong = packet.DeserializeJson<PingPongPayload>();
                    if (pong is { IsPong: true })
                    {
                        AcceptPong(pong.SentAtUnixMs);
                    }
                    break;
                }
            }
        }
    }

    /// <summary>
    /// Cổng handshake: gói đầu tiên của phiên phải là Handshake hợp lệ (đúng loại, có ClientId, JSON đọc được,
    /// đúng HMAC). Trả false nghĩa là phiên phải đóng; không có cập nhật registry/telemetry nghiệp vụ nào xảy ra.
    /// </summary>
    private async Task<bool> TryAcceptHandshakeAsync(PacketEnvelope packet, CancellationToken ct)
    {
        if (packet.Type != PacketType.Handshake)
        {
            _telemetry.AddLog("TCP", $"Đóng phiên {RemoteIp}: gói đầu tiên phải là Handshake, nhận 0x{(byte)packet.Type:X2}");
            return false;
        }

        HandshakePayload? hs;
        try
        {
            hs = packet.DeserializeJson<HandshakePayload>();
        }
        catch (JsonException)
        {
            _telemetry.AddLog("TCP", $"Đóng phiên {RemoteIp}: Handshake không phải JSON hợp lệ");
            return false;
        }

        if (hs is null || string.IsNullOrWhiteSpace(hs.ClientId))
        {
            _telemetry.AddLog("TCP", $"Đóng phiên {RemoteIp}: Handshake thiếu ClientId");
            return false;
        }

        if (!PacketAuthHelper.VerifyTag(
            QuanLyPhongMayRuntimeConfig.Current.ClusterKey,
            hs.AuthTag,
            hs.TimestampUnixMs,
            hs.ClientId,
            hs.Hostname,
            hs.TimestampUnixMs.ToString()))
        {
            _telemetry.AddLog("TCP", $"Từ chối Handshake từ {RemoteIp} ({hs.Hostname}): Sai khóa xác thực PHONGMAY_CLUSTER_KEY");
            return false;
        }

        if (_tlsOptions is not null)
        {
            CertificateIdentity? expectedIdentity = _tlsOptions.ExpectedClientIdentity(hs.ClientId);
            if (_peerCertificate is null || expectedIdentity is null)
            {
                _telemetry.AddLog("TLS", $"Đóng phiên {RemoteIp}: thiếu certificate hoặc identity Agent cho {hs.ClientId}");
                return false;
            }

            CertificateValidationResult validation = CertificateLoader.ValidatePeerCertificate(
                _peerCertificate,
                CertificateRole.Agent,
                expectedIdentity.Value);
            if (!validation.IsValid || !CertificateLoader.IsTrustedBy(_peerCertificate, _tlsOptions.TrustAnchor))
            {
                _telemetry.AddLog("TLS", $"Đóng phiên {RemoteIp}: certificate Agent không khớp {hs.ClientId} ({string.Join("; ", validation.Errors)})");
                return false;
            }
        }

        AcceptsClassroomFiles = _tlsOptions is not null && !hs.IsSimulated && hs.SupportsClassroomFiles;
        SupportsFileDestinations = AcceptsClassroomFiles && hs.SupportsFileDestinations;
        _supportsLessons = AcceptsClassroomFiles && hs.SupportsLessons;
        if (_tlsOptions is not null && !hs.IsSimulated && hs.SupportsMonitoring)
            Journal = new MonitorJournal(hs.ClientId);
        ClientId = hs.ClientId;
        SupportsTeacherScreen = hs.SupportsTeacherScreen && !hs.IsSimulated
            && (_tlsOptions is not null ||
                (IPAddress.TryParse(RemoteIp, out IPAddress? address) && IPAddress.IsLoopback(address)));
        // Server đăng ký phiên và cập nhật registry trong cùng một mục; chờ tại đây để phiên cũ kịp đóng.
        // Token truyền xuống là token liên kết (hạn handshake + dừng server) để callback không chờ vô hạn.
        await _onHandshake(hs, this, ct).ConfigureAwait(false);

        // Handshake xong mới tắt hạn: phiên hợp lệ không bị cắt về sau, và byte đến sau không gia hạn gì thêm.
        _handshakeCts.CancelAfter(Timeout.InfiniteTimeSpan);

        // Chỉ sau khi callback đăng ký (kể cả chờ phiên cũ đóng) trả về mới cho phép gửi probe.
        _handshakeCompleted.TrySetResult();
        return true;
    }

    /// <summary>
    /// Gửi probe PING sau handshake và chờ đúng PONG của probe đó. Một probe đang chờ tại một thời điểm;
    /// traffic khác (ACK/JPEG/PONG sai/cũ/lặp) không làm mới hạn. Hết hạn thì đóng phiên để vòng đọc kết thúc
    /// và RunSession thu hồi slot/pending.
    /// </summary>
    private async Task PingLoopAsync(CancellationToken ct)
    {
        try
        {
            await _handshakeCompleted.Task.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_pingIntervalMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            var waiter = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
            long probeId;
            lock (_probeGate)
            {
                probeId = ++_nextProbeId;
                _pendingProbeId = probeId;
                _pendingProbeStartedTimestamp = Stopwatch.GetTimestamp();
                _probeWaiter = waiter;
            }

            var ping = PacketEnvelope.FromJson(PacketType.PingPong, new PingPongPayload
            {
                IsPong = false,

                // Token đối chiếu, không phải giờ peer. Tăng dần trong một phiên nên không trùng do clock.
                SentAtUnixMs = probeId
            });

            bool sent = await SendPacketAsync(ping, ct).ConfigureAwait(false);
            _telemetry.Trace("HEARTBEAT", $"PING peer={RemoteIp} probe={probeId} sent={sent} timeoutMs={_pongTimeoutMs}");
            if (!sent)
            {
                ClearProbe(waiter);
                return;
            }

            try
            {
                await waiter.Task
                    .WaitAsync(TimeSpan.FromMilliseconds(_pongTimeoutMs), ct)
                    .ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // PONG có thể thắng sát hạn; chỉ đóng khi probe thật sự chưa được trả.
                if (!waiter.Task.IsCompletedSuccessfully)
                {
                    _telemetry.Trace("HEARTBEAT", $"TIMEOUT peer={RemoteIp} probe={probeId}; closing session");
                    _telemetry.AddLog(
                        "TCP",
                        $"Phiên {ClientId ?? RemoteIp} không trả PONG cho probe {probeId} trong {_pongTimeoutMs} ms; đóng phiên");
                    Close();
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                ClearProbe(waiter);
            }
        }
    }

    /// <summary>
    /// Chỉ PONG khớp đúng token của probe đang chờ mới được chấp nhận. PONG không có probe, sai token,
    /// cũ hoặc lặp bị bỏ qua và không cập nhật RTT. RTT tính bằng elapsed đơn điệu của máy chủ.
    /// </summary>
    private void AcceptPong(long probeId)
    {
        TaskCompletionSource<long>? waiter;
        long rttMs;
        lock (_probeGate)
        {
            if (_probeWaiter is null || probeId != _pendingProbeId)
            {
                return;
            }

            waiter = _probeWaiter;
            _probeWaiter = null;
            _pendingProbeId = 0;
            rttMs = (long)Stopwatch.GetElapsedTime(_pendingProbeStartedTimestamp).TotalMilliseconds;
        }

        string? clientId = ClientId;
        if (string.IsNullOrEmpty(clientId))
        {
            return;
        }

        _registry.UpdatePing(clientId, Math.Max(1, rttMs));
        _telemetry.Trace("HEARTBEAT", $"PONG accepted peer={RemoteIp} probe={probeId} rttMs={rttMs}");
        Volatile.Write(ref _lastAcceptedProbeId, probeId);
        waiter.TrySetResult(rttMs);
    }

    private void ClearProbe(TaskCompletionSource<long> waiter)
    {
        lock (_probeGate)
        {
            if (!ReferenceEquals(_probeWaiter, waiter))
            {
                return;
            }

            _probeWaiter = null;
            _pendingProbeId = 0;
        }
    }

    public ValueTask DisposeAsync()
    {
        Close();
        return ValueTask.CompletedTask;
    }
}

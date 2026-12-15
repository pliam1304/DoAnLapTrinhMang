using System.Diagnostics;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using QuanLyPhongMay.Agent.Capture;
using QuanLyPhongMay.Agent.Control;
using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Common.Security;

namespace QuanLyPhongMay.Agent.TcpClient;

/// <summary>
/// Tác nhân kết nối TCP thời gian thực phía máy trạm (Client Agent):
/// - Tự động kết nối tới Server (Port 8888) ngay khi nhận diện qua UDP Broadcast.
/// - Gửi gói 0x01 HANDSHAKE định danh máy trạm.
/// - Duy trì 2 luồng bất đồng bộ tách biệt:
///   1) Luồng Chụp &amp; Gửi ảnh JPEG nén (0x02 SCREEN_FRAME) qua LatestFrameSlot (chống trễ tích tụ).
///   2) Luồng Nhận &amp; Thực thi lệnh điều khiển (0x03 LOCK, 0x04 SHUTDOWN, 0x05 ALERT, 0x06 STREAM_CONFIG, 0x08 PING).
/// - Mỗi phiên TCP có socket/stream/write lock riêng. Khi một vòng kết thúc, phiên bị huỷ và đóng
///   socket, cả hai vòng được await trước khi kết nối lại; ACK của lệnh phiên cũ chỉ đi qua phiên cũ.
/// - Tự động kết nối lại (Auto-Reconnect, exponential backoff có trần + jitter) và tự mở khóa
///   Fail-safe nếu mất kết nối Server quá 30 giây.
/// </summary>
public sealed partial class TcpClientAgent
{
    private readonly string _clientId;
    private readonly string _hostname;
    private readonly string _osDescription;
    private readonly string _ipAddress;
    private readonly bool _isSimulated;
    private readonly int _sendTimeoutMs;
    private readonly int _inboundLivenessTimeoutMs;
    private readonly int _sessionInboundGraceMs;
    private readonly TcpTlsClientOptions? _tlsOptions;
    private readonly ScreenCaptureService _captureService;
    private readonly RemoteControlExecutor _controlExecutor;
    private readonly LatestFrameSlot _frameSlot = new();

    // AsyncLocal cung cấp callback + owner-generation cho packet đang xử lý. Executor giữ snapshot đó
    // trên command record và chỉ handoff khi generation/attempt hợp lệ; task nền không dùng stream mù.
    private readonly AsyncLocal<TcpConnection?> _ackConnection = new();
    private long _nextConnectionGeneration;

    private readonly SemaphoreSlim _captureChanged = new(0, 1);
    private StreamConfigPayload _streamConfig = StreamConfigPayload.CreateGridDefault();
    // Endpoint là MỘT reference bất biến: discovery đổi IP/port luôn publish cặp mới cùng lúc,
    // lần thử kế tiếp đọc đúng một cặp, không thể ghép IP mới với port cũ.
    private ServerEndpoint _targetEndpoint = new("127.0.0.1", ProtocolConstants.DefaultTcpControlPort);
    private volatile bool _isConnected;

    private TcpConnection? _activeConnection;
    private int _connectionAttempts;
    private int _liveSessionTasks;
    private int _captureLoopRunning;

    // OC-05R3: trạng thái fail-safe là MỘT snapshot bất biến (locked + policy + mốc inbound toàn Agent).
    // Watchdog đọc một reference duy nhất, không đọc rời timestamp/policy/locked ở ba thời điểm.
    // _failSafeGate chỉ bảo vệ vài phép đọc/ghi bộ nhớ, không bao giờ giữ qua await.
    private readonly object _failSafeGate = new();
    private FailSafeState _failSafeState = new(
        false,
        ProtocolConstants.FailSafeAutoUnlockSeconds,
        Stopwatch.GetTimestamp());

    // Trạng thái liveness của riêng phiên active. Được khởi tạo TRƯỚC khi publish _activeConnection
    // để watchdog không đọc mốc của phiên cũ trong lúc handshake/frame đầu của phiên mới còn chạy.
    private long _activeSessionActivatedTicks = Stopwatch.GetTimestamp();
    private long _activeSessionLastInboundTicks = Stopwatch.GetTimestamp();
    private int _activeSessionHasInbound;
    private int _pongCount;
    private int _watchdogLoopRunning;

    public bool IsConnected => _isConnected;
    public bool SupportsClassroomFiles => OperatingSystem.IsWindows() && !_isSimulated && _tlsOptions is not null;

    public async Task<bool> SubmitClassroomFileAsync(string path, CancellationToken ct)
    {
        TcpConnection? connection = Volatile.Read(ref _activeConnection);
        if (!SupportsClassroomFiles || !_isConnected || connection is null)
        {
            return false;
        }

        using var file = File.OpenRead(path);
        string name = Path.GetFileName(path);
        if (file.Length > ClassroomFile.MaxBytes || !ClassroomFile.IsSafeName(name))
        {
            throw new ArgumentException("Tên tệp không hợp lệ hoặc tệp lớn hơn 5 MiB.");
        }

        byte[] data = new byte[file.Length];
        await file.ReadExactlyAsync(data, ct).ConfigureAwait(false);
        if (file.ReadByte() != -1)
        {
            throw new IOException("Tệp đã thay đổi trong khi đọc.");
        }

        PacketEnvelope packet = ClassroomFile.Encode(name, data);
        return await TryWriteAsync(connection, packet.Type, packet.Payload, ct).ConfigureAwait(false);
    }
    public RemoteControlExecutor ControlExecutor => _controlExecutor;

    /// <summary>Seam test: thay bước ghi đang giữ write lock của phiên để kiểm chứng deadline/ghi dở.</summary>
    internal Func<Stream, PacketType, ReadOnlyMemory<byte>, CancellationToken, Task>? WriteOverride { get; set; }

    // Chính sách reconnect mặc định cho phòng ~30 Agent: cơ số 1 s, trần 30 s, jitter giảm 0–25%.
    // Đây là quyết định thiết kế, chưa đo LAN. Test được phép thay các giá trị này trước RunAsync.
    internal TimeSpan ReconnectBaseDelay { get; set; } = TimeSpan.FromSeconds(1);
    internal TimeSpan ReconnectMaxDelay { get; set; } = TimeSpan.FromSeconds(30);
    internal double ReconnectJitterFraction { get; set; } = 0.25;

    // Phiên chỉ được coi là khỏe khi traffic inbound hợp lệ THỰC SỰ TRẢI QUA 10 s: mốc inbound cuối
    // trừ mốc inbound đầu >= 10 s (hai chu kỳ PING mặc định 5 s). Một packet rồi im tới watchdog
    // không đủ. Connect/handshake/ghi JPEG/accept-rồi-đóng càng không đủ.
    internal TimeSpan HealthySessionMinDuration { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Seam test: nguồn random jitter trong [0,1); production dùng <see cref="Random.Shared"/>.</summary>
    internal Func<double>? ReconnectJitterForTest { get; set; }

    /// <summary>Seam test: thay <see cref="Task.Delay(TimeSpan, CancellationToken)"/> để quan sát/điều khiển backoff.</summary>
    internal Func<TimeSpan, CancellationToken, Task>? ReconnectDelayForTest { get; set; }

    /// <summary>
    /// Seam test: đo khoảng traffic giữa inbound đầu/cuối bằng đồng hồ đơn điệu giả;
    /// null dùng <see cref="Stopwatch.GetElapsedTime(long, long)"/>.
    /// </summary>
    internal Func<long, long, TimeSpan>? SessionSpanForTest { get; set; }

    internal TimeSpan ComputeReconnectDelayForTest(int consecutiveFailures) =>
        ComputeReconnectDelay(consecutiveFailures);

    internal int ConnectionAttemptsForTest => Volatile.Read(ref _connectionAttempts);
    internal int LiveSessionTaskCountForTest => Volatile.Read(ref _liveSessionTasks);
    internal bool HasActiveConnectionForTest => Volatile.Read(ref _activeConnection) is not null;
    internal bool CaptureLoopRunningForTest => Volatile.Read(ref _captureLoopRunning) != 0;
    internal bool WatchdogLoopRunningForTest => Volatile.Read(ref _watchdogLoopRunning) != 0;
    internal SemaphoreSlim? ActiveWriteLockForTest => Volatile.Read(ref _activeConnection)?.WriteLock;
    internal int EffectiveFailSafeUnlockSecondsForTest
    {
        get
        {
            lock (_failSafeGate)
            {
                return _failSafeState.FailSafeSeconds;
            }
        }
    }

    /// <summary>
    /// Trạng thái khóa theo nguồn fail-safe duy nhất, dùng cho regression interleaving. Không phải
    /// nguồn quyết định thứ hai: đọc cùng <c>_failSafeState</c> dưới gate.
    /// </summary>
    internal bool FailSafeLockedForTest => GetFailSafeLocked();

    /// <summary>
    /// Nguồn trạng thái khóa duy nhất cho executor của Agent: đọc cùng snapshot fail-safe dưới gate.
    /// Không có bản sao <c>_isLocked</c> thứ hai để lệch pha với watchdog.
    /// </summary>
    private bool GetFailSafeLocked()
    {
        lock (_failSafeGate)
        {
            return _failSafeState.Locked;
        }
    }

    /// <summary>
    /// Đếm PONG đã ghi thành công. Dùng cho integration với Server thật: chứng minh Agent trả lời
    /// PING thật nhiều lần trên cùng phiên, thay vì test tự bịa PONG.
    /// </summary>
    internal int PongCountForTest => Volatile.Read(ref _pongCount);

    /// <summary>
    /// Seam test: điểm dừng sau khi watchdog đọc trạng thái fail-safe và trước khi ra quyết định.
    /// Cho phép dựng interleaving tất định "LOCK mới commit giữa lúc watchdog đã đọc bộ cũ".
    /// Null trong production nên không thêm nhánh chờ.
    /// </summary>
    internal Func<CancellationToken, Task>? WatchdogBeforeDecisionForTest { get; set; }

    public TcpClientAgent(
        string clientId,
        string hostname,
        string osDescription,
        string ipAddress,
        bool isSimulated,
        int themeSeed = 0,
        int sendTimeoutMs = ProtocolConstants.TcpSendTimeoutMs,
        int inboundLivenessTimeoutMs = ProtocolConstants.TcpInboundLivenessTimeoutMs,
        TcpTlsClientOptions? tlsOptions = null)
    {
        if (sendTimeoutMs < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(sendTimeoutMs), sendTimeoutMs, "Hạn gửi phải lớn hơn 0 ms.");
        }

        if (inboundLivenessTimeoutMs < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(inboundLivenessTimeoutMs), inboundLivenessTimeoutMs, "Hạn liveness inbound phải lớn hơn 0 ms.");
        }

        _clientId = clientId;
        _hostname = hostname;
        _osDescription = osDescription;
        _ipAddress = ipAddress;
        _isSimulated = isSimulated;
        _sendTimeoutMs = sendTimeoutMs;
        _inboundLivenessTimeoutMs = inboundLivenessTimeoutMs;
        if (tlsOptions is not null)
        {
            TcpTlsOptionsValidator.ValidateClient(tlsOptions);
        }
        _tlsOptions = tlsOptions;
        // Grace inbound đầu của một phiên = hạn liveness + biên độ cho chu kỳ PING của Server
        // (mặc định 15 s + 15 s = 30 s > interval 5 s + send budget 2 s + pong timeout 5 s).
        // Clamp để không tràn int cũng như không kéo dài vô hạn.
        _sessionInboundGraceMs = inboundLivenessTimeoutMs > int.MaxValue - inboundLivenessTimeoutMs
            ? int.MaxValue
            : inboundLivenessTimeoutMs * 2;
        _captureService = new ScreenCaptureService(hostname, ipAddress, isSimulated, themeSeed);
        _controlExecutor = new RemoteControlExecutor(
            clientId, hostname, isSimulated, SendAckAsync,
            onLockApplied: OnLockAppliedByExecutor,
            isLockedProvider: GetFailSafeLocked,
            ackCallbackProvider: () => CreateAckCallback(_ackConnection.Value),
            ackOwnerGenerationProvider: () => _ackConnection.Value?.Generation ?? 0);
    }

    public void UpdateDiscoveredServer(string serverIp, int tcpPort)
    {
        // Chỉ đổi endpoint. Lặp discovery cùng endpoint (hoặc endpoint mới) không reset chuỗi lỗi:
        // backoff thuộc về Agent, không thuộc về một địa chỉ cụ thể.
        Volatile.Write(ref _targetEndpoint, new ServerEndpoint(serverIp, tcpPort));
    }

    public async Task RunAsync(CancellationToken ct)
    {
        using var runCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task captureLoop = CaptureProducerLoopAsync(runCts.Token);
        Task connectionLoop = ConnectionLifecycleLoopAsync(runCts.Token);
        Task watchdogLoop = LivenessWatchdogLoopAsync(runCts.Token);

        try
        {
            await Task.WhenAny(captureLoop, connectionLoop, watchdogLoop).ConfigureAwait(false);
        }
        finally
        {
            // Một vòng dừng (Stop hoặc lỗi bất ngờ) phải dừng và await cả vòng còn lại.
            runCts.Cancel();
            try
            {
                await Task.WhenAll(captureLoop, connectionLoop, watchdogLoop).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch
            {
                // Đã quan sát lỗi của cả vòng; không bỏ mặc task nền.
            }

            // Stop chủ động: không để khóa mô phỏng bị kẹt chỉ vì watchdog/connection đã dừng.
            if (ct.IsCancellationRequested)
            {
                lock (_failSafeGate)
                {
                    if (_controlExecutor.TriggerFailSafeUnlockIfDisconnected().Applied)
                    {
                        _failSafeState = _failSafeState with { Locked = false };
                    }
                }
            }
        }
    }

    private async Task ConnectionLifecycleLoopAsync(CancellationToken ct)
    {
        int consecutiveFailures = 0;

        while (!ct.IsCancellationRequested)
        {
            Interlocked.Increment(ref _connectionAttempts);
            TcpConnection? connection = null;
            bool sessionHealthy = false;

            try
            {
                // Đọc MỘT reference endpoint: lần thử này dùng đúng cặp IP/port đã publish,
                // kể cả khi discovery đổi endpoint trong lúc connect/handshake.
                ServerEndpoint endpoint = Volatile.Read(ref _targetEndpoint);

                var tcpClient = new System.Net.Sockets.TcpClient { NoDelay = true };
                try
                {
                    using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    connectCts.CancelAfter(TimeSpan.FromSeconds(4));
                    await tcpClient.ConnectAsync(endpoint.Ip, endpoint.Port, connectCts.Token).ConfigureAwait(false);
                }
                catch
                {
                    tcpClient.Dispose();
                    throw;
                }

                Stream? transport = null;
                try
                {
                    transport = tcpClient.GetStream();
                    if (_tlsOptions is not null)
                    {
                        var ssl = new SslStream(transport, leaveInnerStreamOpen: false, ValidateServerCertificate);
                        using var tlsCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        tlsCts.CancelAfter(_tlsOptions.HandshakeTimeout);
                        await ssl.AuthenticateAsClientAsync(
                            new SslClientAuthenticationOptions
                            {
                                TargetHost = _tlsOptions.TargetHost,
                                ClientCertificates = new X509CertificateCollection { _tlsOptions.ClientCertificate },
                                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                                RemoteCertificateValidationCallback = ValidateServerCertificate
                            },
                            tlsCts.Token).ConfigureAwait(false);
                        transport = ssl;
                    }

                    connection = new TcpConnection(
                        tcpClient,
                        endpoint,
                        Interlocked.Increment(ref _nextConnectionGeneration),
                        transport);
                }
                catch
                {
                    transport?.Dispose();
                    tcpClient.Dispose();
                    throw;
                }
                // Khởi tạo trạng thái phiên TRƯỚC khi publish: watchdog có thể chạy bất kỳ lúc nào
                // sau Volatile.Write, kể cả khi handshake/frame đầu chưa xong. Dùng mốc của phiên cũ
                // ở đây sẽ abort phiên mới ngay sau một lần idle/reconnect.
                long sessionActivatedTicks = Stopwatch.GetTimestamp();
                Volatile.Write(ref _activeSessionActivatedTicks, sessionActivatedTicks);
                Volatile.Write(ref _activeSessionLastInboundTicks, sessionActivatedTicks);
                Volatile.Write(ref _activeSessionHasInbound, 0);
                Volatile.Write(ref _activeConnection, connection);
                await RunConnectionAsync(connection, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Stop: finally dọn phiên rồi thoát khỏi vòng.
            }
            catch (Exception ex)
            {
                // TLS failures used to be silent on the Agent, leaving only an EOF on the Server.
                // Report the type and a bounded, single-line message without certificate/key contents.
                string detail = string.Join(' ', ex.Message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                if (detail.Length > 300) detail = detail[..300] + "...";
                Console.Error.WriteLine($"[TCP Reconnect] {ex.GetType().Name}: {detail}");
            }
            finally
            {
                // Chỉ phiên có traffic inbound hợp lệ TRẢI QUA khoảng ổn định mới phá chuỗi lỗi:
                // mốc inbound cuối trừ mốc đầu >= ngưỡng. Một packet rồi im tới watchdog có tuổi
                // phiên lớn nhưng khoảng traffic bằng 0, nên không reset. TCP connect/handshake/
                // ghi JPEG/accept-rồi-đóng cũng không đủ.
                sessionHealthy = connection is not null
                    && connection.HasValidInbound
                    && GetSessionSpan(
                        connection.FirstValidInboundTicks,
                        connection.LastValidInboundTicks) >= HealthySessionMinDuration;

                _isConnected = false;
                _lesson = null;
                if (ReferenceEquals(Volatile.Read(ref _activeConnection), connection))
                {
                    Volatile.Write(ref _activeConnection, null);
                }
                connection?.Abort();
                connection?.Dispose();
                // Không reset mốc liveness/fail-safe tại đây: connect/reconnect fail không phải bằng
                // chứng Server sống, và backoff không được gia hạn đồng hồ của watchdog.
            }

            if (sessionHealthy)
            {
                consecutiveFailures = 0;
            }
            else
            {
                // Bão hòa để không overflow sau rất nhiều lỗi; ComputeReconnectDelay cũng chặn số mũ.
                consecutiveFailures = Math.Min(consecutiveFailures + 1, 64);
            }

            if (ct.IsCancellationRequested)
            {
                break;
            }

            TimeSpan delay = ComputeReconnectDelay(consecutiveFailures);
            try
            {
                if (ReconnectDelayForTest is { } testDelay)
                {
                    await testDelay(delay, ct).ConfigureAwait(false);
                }
                else
                {
                    await Task.Delay(delay, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private bool ValidateServerCertificate(
        object sender,
        X509Certificate? certificate,
        X509Chain? chain,
        SslPolicyErrors errors)
    {
        if (_tlsOptions is null || certificate is not X509Certificate2 peer)
        {
            return false;
        }

        CertificateValidationResult validation = CertificateLoader.ValidatePeerCertificate(
            peer,
            CertificateRole.Server,
            _tlsOptions.ExpectedServerIdentity);
        return validation.IsValid && CertificateLoader.IsTrustedBy(peer, _tlsOptions.TrustAnchor);
    }

    /// <summary>
    /// Exponential backoff có trần, jitter giảm trong [1 - fraction, 1] để delay luôn dương và
    /// không vượt trần. Số mũ bị chặn trước khi lũy thừa nên lỗi kéo dài không overflow.
    /// </summary>
    private TimeSpan ComputeReconnectDelay(int consecutiveFailures)
    {
        double baseMs = Math.Max(1.0, ReconnectBaseDelay.TotalMilliseconds);
        double capMs = Math.Max(baseMs, ReconnectMaxDelay.TotalMilliseconds);
        int exponent = Math.Clamp(consecutiveFailures - 1, 0, 30);

        double rawMs = baseMs * Math.Pow(2.0, exponent);
        if (double.IsNaN(rawMs) || double.IsInfinity(rawMs) || rawMs > capMs)
        {
            rawMs = capMs;
        }

        double jitter = ReconnectJitterForTest?.Invoke() ?? Random.Shared.NextDouble();
        if (double.IsNaN(jitter))
        {
            jitter = 0.0;
        }

        jitter = Math.Clamp(jitter, 0.0, 1.0);
        double fraction = double.IsNaN(ReconnectJitterFraction)
            ? 0.0
            : Math.Clamp(ReconnectJitterFraction, 0.0, 1.0);
        double delayMs = Math.Clamp(rawMs * (1.0 - fraction * jitter), 1.0, capMs);

        return TimeSpan.FromMilliseconds(delayMs);
    }

    private TimeSpan GetSessionSpan(long firstInboundTicks, long lastInboundTicks) =>
        SessionSpanForTest?.Invoke(firstInboundTicks, lastInboundTicks)
        ?? Stopwatch.GetElapsedTime(firstInboundTicks, lastInboundTicks);

    private async Task RunConnectionAsync(TcpConnection connection, CancellationToken ct)
    {
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct, connection.Lifetime.Token);
        Task? senderTask = null;
        Task? receiverTask = null;
        Task? lessonTask = null;

        try
        {
            SetCaptureConfig(StreamConfigPayload.CreateGridDefault());

            // 1. Gửi gói 0x01 HANDSHAKE ngay khi kết nối thành công
            long hsTs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var cfgSec = QuanLyPhongMayRuntimeConfig.Current;
            string displayUser = cfgSec.MaskHostIdentity ? "Lab-Student" : Environment.UserName;
            var handshake = PacketEnvelope.FromJson(PacketType.Handshake, new HandshakePayload
            {
                ClientId = _clientId,
                Hostname = _hostname,
                OsDescription = _osDescription,
                Username = displayUser,
                IpAddress = _ipAddress,
                ScreenWidth = 1920,
                ScreenHeight = 1080,
                IsSimulated = _isSimulated,
                SupportsTeacherScreen = OperatingSystem.IsWindows() && !_isSimulated,
                SupportsClassroomFiles = SupportsClassroomFiles,
                SupportsFileDestinations = SupportsClassroomFiles,
                SupportsMonitoring = SupportsClassroomFiles,
                SupportsLessons = SupportsClassroomFiles,
                TimestampUnixMs = hsTs,
                AuthTag = PacketAuthHelper.ComputeTag(cfgSec.ClusterKey, _clientId, _hostname, hsTs.ToString())
            });

            if (!await TryWriteAsync(connection, PacketType.Handshake, handshake.Payload, sessionCts.Token).ConfigureAwait(false))
            {
                return;
            }

            Console.WriteLine($"[TCP Connected] {_hostname} ({_ipAddress}) đã kết nối tới Server {connection.Endpoint.Ip}:{connection.Endpoint.Port}");

            // Gửi ngay frame JPEG đầu tiên để Server hiển thị tức thì không phải đợi chu kỳ kế tiếp
            byte[] initialJpeg = await _captureService.CaptureJpegFrameAsync(
                _streamConfig,
                _controlExecutor.IsLocked,
                _controlExecutor.ActiveAlertTitle,
                _controlExecutor.ActiveAlertMessage,
                _controlExecutor.ShutdownRemainingSeconds,
                sessionCts.Token).ConfigureAwait(false);

            if (!await TryWriteAsync(connection, PacketType.ScreenFrame, initialJpeg, sessionCts.Token).ConfigureAwait(false))
            {
                return;
            }

            _isConnected = true;
            WakeCapture();

            // 2. Chạy song song luồng Gửi JPEG Frame và luồng Nhận Lệnh Điều khiển
            Interlocked.Increment(ref _liveSessionTasks);
            senderTask = FrameSenderLoopAsync(connection, sessionCts.Token);
            Interlocked.Increment(ref _liveSessionTasks);
            receiverTask = CommandReceiverLoopAsync(connection, sessionCts.Token);

            if (SupportsClassroomFiles) lessonTask = PollLessonsAsync(connection, sessionCts.Token);
            await Task.WhenAny(senderTask, receiverTask).ConfigureAwait(false);
        }
        finally
        {
            // Một vòng đã thoát: huỷ token phiên, đóng socket để bỏ chặn I/O, rồi await/quan sát
            // cả hai vòng trước khi caller được phép kết nối lại.
            sessionCts.Cancel();
            connection.Abort();

            if (lessonTask is not null) await ObserveCompletionAsync(lessonTask).ConfigureAwait(false);
            if (senderTask is not null)
            {
                await ObserveCompletionAsync(senderTask).ConfigureAwait(false);
                Interlocked.Decrement(ref _liveSessionTasks);
            }

            if (receiverTask is not null)
            {
                await ObserveCompletionAsync(receiverTask).ConfigureAwait(false);
                Interlocked.Decrement(ref _liveSessionTasks);
            }
        }
    }

    /// <summary>
    /// Ghi một frame dưới write lock riêng của phiên, với một hạn duy nhất cho cả chờ lock lẫn ghi.
    /// Token phiên được liên kết để Stop/EOF/Abort huỷ cả ACK nền đang chờ lock hoặc đang ghi.
    /// Chờ lock hết hạn thì chưa ghi byte nào, chỉ trả false. Đã vào vùng ghi mà lỗi/hết hạn thì khung
    /// có thể dở dang nên đóng đúng phiên này; new session dùng socket/stream mới.
    /// </summary>
    private async Task<bool> TryWriteAsync(
        TcpConnection connection,
        PacketType type,
        ReadOnlyMemory<byte> payload,
        CancellationToken ct)
    {
        if (connection.IsClosed)
        {
            return false;
        }

        CancellationTokenSource sendCts;
        try
        {
            sendCts = CancellationTokenSource.CreateLinkedTokenSource(ct, connection.Lifetime.Token);
        }
        catch (ObjectDisposedException)
        {
            return false; // token phiên đã bị dispose sau khi kết nối cũ bị thu hồi
        }

        using (sendCts)
        {
            sendCts.CancelAfter(_sendTimeoutMs);

        try
        {
            await connection.WriteLock.WaitAsync(sendCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (ObjectDisposedException)
        {
            // Phiên đã đóng/huỷ trong khi callback cũ còn giữ reference.
            return false;
        }

            try
            {
                if (connection.IsClosed)
                {
                    return false;
                }

                if (WriteOverride is not null)
                {
                    await WriteOverride(connection.Stream, type, payload, sendCts.Token).ConfigureAwait(false);
                }
                else
                {
                    await PacketFramer.WriteFrameAsync(connection.Stream, type, payload, sendCts.Token).ConfigureAwait(false);
                }

                return true;
            }
            catch
            {
                // Đã vào vùng ghi: không được tái sử dụng framing của phiên này.
                connection.Abort();
                return false;
            }
            finally
            {
                connection.WriteLock.Release();
            }
        }
    }

    private static async Task ObserveCompletionAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // Lỗi của một vòng phiên không được làm rò task; reconnect do lifecycle quyết định.
        }
    }

    private void SetCaptureConfig(StreamConfigPayload config)
    {
        Volatile.Write(ref _streamConfig, config);
        _frameSlot.Clear();
        WakeCapture();
    }

    private void WakeCapture()
    {
        try { _captureChanged.Release(); }
        catch (SemaphoreFullException) { }
    }

    private async Task CaptureProducerLoopAsync(CancellationToken ct)
    {
        Interlocked.Exchange(ref _captureLoopRunning, 1);
        // 1,000 stable slots work without redistributing schedules every time a client joins.
        int phaseMs = (int)(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(_clientId))) % 1000);
        long nextTick = 0;
        StreamConfigPayload? previousConfig = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    StreamConfigPayload cfg = Volatile.Read(ref _streamConfig);
                    if (!_isConnected || cfg.Fps <= 0)
                    {
                        await _captureChanged.WaitAsync(ct).ConfigureAwait(false);
                        previousConfig = null;
                        continue;
                    }

                    int fps = Math.Clamp(cfg.Fps, 1, 24);
                    long now = Environment.TickCount64;
                    if (!ReferenceEquals(cfg, previousConfig))
                    {
                        long secondPosition = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() % 1000;
                        long gridDelayMs = (phaseMs - secondPosition + 1500) % 1000 + 500;
                        nextTick = now + (fps == 1 ? gridDelayMs : 0);
                        previousConfig = cfg;
                    }

                    int waitMs = (int)Math.Max(0, nextTick - now);
                    if (waitMs > 0 && await _captureChanged.WaitAsync(waitMs, ct).ConfigureAwait(false))
                    {
                        continue;
                    }

                    if (!_isConnected || !ReferenceEquals(cfg, Volatile.Read(ref _streamConfig)))
                    {
                        continue;
                    }

                    now = Environment.TickCount64;
                    byte[] jpeg = await _captureService.CaptureJpegFrameAsync(
                        cfg,
                        _controlExecutor.IsLocked,
                        _controlExecutor.ActiveAlertTitle,
                        _controlExecutor.ActiveAlertMessage,
                        _controlExecutor.ShutdownRemainingSeconds,
                        ct).ConfigureAwait(false);

                    if (_isConnected && ReferenceEquals(cfg, Volatile.Read(ref _streamConfig)))
                    {
                        _frameSlot.PublishFrame(jpeg);
                    }

                    // Missed slots are dropped rather than queued under load.
                    long end = Environment.TickCount64;
                    if (fps == 1)
                    {
                        nextTick += (Math.Max(0, end - nextTick) / 1000 + 1) * 1000;
                    }
                    else
                    {
                        nextTick = now + 1000 / fps;
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(500, ct).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _captureLoopRunning, 0);
        }
    }

    private async Task FrameSenderLoopAsync(TcpConnection connection, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            byte[]? jpegBytes = await _frameSlot.WaitAndTakeFrameAsync(ct).ConfigureAwait(false);
            if (jpegBytes is { Length: > 0 } && Volatile.Read(ref _streamConfig).Fps > 0)
            {
                if (!await TryWriteAsync(connection, PacketType.ScreenFrame, jpegBytes, ct).ConfigureAwait(false))
                {
                    return; // deadline/ghi dở đã đóng đúng phiên
                }
            }
        }
    }

    // A slow SMB write must not block pings or control commands on this connection.
    internal volatile string? LastDeliveryPath;
    private Task _savingFile = Task.CompletedTask;

    private async Task SaveDeliveryAsync(TcpConnection connection, Guid id, FileDestination destination,
        string name, ReadOnlyMemory<byte> bytes, CancellationToken ct)
    {
        try
        {
            var result = await FileReceiver.SaveAsync(destination, name, bytes, ct, path => LastDeliveryPath = path).ConfigureAwait(false);
            var response = FileDelivery.Receipt(id, result);
            await TryWriteAsync(connection, response.Type, response.Payload, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { Console.WriteLine($"[Tệp lớp học] Lỗi nhận tệp: {ex.Message}"); }
    }

    private async Task CommandReceiverLoopAsync(TcpConnection connection, CancellationToken ct)
    {
        var prompt = new LessonTransfer();
        await using var monitoring = SupportsClassroomFiles
            ? new MonitorRelay(packet => TryWriteAsync(connection, packet.Type, packet.Payload, ct))
            : null;
        await using var teacherScreen = OperatingSystem.IsWindows() && !_isSimulated
            && (_tlsOptions is not null || (System.Net.IPAddress.TryParse(connection.Endpoint.Ip, out var address)
                && System.Net.IPAddress.IsLoopback(address)))
            ? new TeacherScreenViewer()
            : null;

        while (!ct.IsCancellationRequested)
        {
            PacketEnvelope? packet = await PacketFramer.ReadPacketAsync(connection.Stream, ct).ConfigureAwait(false);
            if (packet is null)
            {
                break; // Server đóng kết nối
            }

            // Mọi ACK phát sinh từ gói này (kể cả task nền alert/shutdown) gắn với phiên nguồn.
            TcpConnection? previousAckConnection = _ackConnection.Value;
            _ackConnection.Value = connection;
            try
            {
                switch (packet.Type)
                {
                    case PacketType.CmdLockInput:
                    {
                        var cmd = packet.DeserializeJson<LockInputPayload>();
                        if (cmd is not null)
                        {
                            // Policy fail-safe + mốc an toàn đã được đặt ĐỒNG BỘ trong executor, trước khi
                            // ACK được ghi (OnLockAppliedByExecutor). Ở đây chỉ còn gia hạn liveness, và
                            // vẫn phải đặt SAU await để watchdog không thấy snapshot cũ trong lúc ACK chậm.
                            RemoteControlExecutor.CommandDisposition disposition =
                                await _controlExecutor.ExecuteLockCommandAsync(cmd).ConfigureAwait(false);

                            // Rejected (ID rỗng/conflict/sổ đầy) không phải bằng chứng Server đang phục vụ.
                            MarkInboundLiveness(connection, disposition);
                        }
                        break;
                    }

                    case PacketType.CmdAlert:
                    {
                        var alert = packet.DeserializeJson<EmergencyAlertPayload>();
                        if (alert is not null)
                        {
                            RemoteControlExecutor.CommandDisposition disposition =
                                _controlExecutor.ExecuteEmergencyAlert(alert);
                            MarkInboundLiveness(connection, disposition);
                        }
                        break;
                    }

                    case PacketType.CmdShutdown:
                    {
                        var shutdown = packet.DeserializeJson<ShutdownCommandPayload>();
                        if (shutdown is not null)
                        {
                            RemoteControlExecutor.CommandDisposition disposition =
                                await _controlExecutor.ExecuteShutdownCommandAsync(shutdown).ConfigureAwait(false);
                            MarkInboundLiveness(connection, disposition);
                        }
                        break;
                    }

                    case PacketType.CmdStreamConfig:
                    {
                        var cfg = packet.DeserializeJson<StreamConfigPayload>();
                        if (cfg is not null)
                        {
                            // Không có sổ chống lặp cho cấu hình: payload parse được là inbound hợp lệ.
                            SetCaptureConfig(cfg);
                            MarkInboundLiveness(connection, RemoteControlExecutor.CommandDisposition.Applied);
                        }
                        break;
                    }

                    case PacketType.LessonView when SupportsClassroomFiles:
                        _lesson = packet.DeserializeJson<LessonView>();
                        break;
                    case PacketType.LessonChunk when SupportsClassroomFiles && packet.Payload.Length <= 100_000:
                        await ReceivePromptAsync(connection, prompt, packet, ct).ConfigureAwait(false);
                        break;
                    case PacketType.MonitorCommand when monitoring is not null && packet.Payload.Length <= 512:
                        if (packet.DeserializeJson<MonitorCommand>() is { } command)
                            monitoring.Configure(command);
                        break;
                    case PacketType.FileDelivery when SupportsClassroomFiles:
                    {
                        if (!FileDelivery.TryDecode(packet.Payload, out var id, out var destination,
                                out var fileName, out var bytes)) break;
                        MarkInboundLiveness(connection, RemoteControlExecutor.CommandDisposition.Applied);
                        if (_savingFile.IsCompleted)
                            _savingFile = Task.Run(() => SaveDeliveryAsync(connection, id, destination, fileName, bytes, ct));
                        else
                            await TryWriteAsync(connection, PacketType.FileReceipt,
                                FileDelivery.Receipt(id, FileSaveResult.Busy).Payload, ct).ConfigureAwait(false);
                        break;
                    }

                    case PacketType.ClassroomFile when SupportsClassroomFiles:
                    {
                        if (!ClassroomFile.TryDecode(packet.Payload, out string name, out var content))
                        {
                            break;
                        }

                        MarkInboundLiveness(connection, RemoteControlExecutor.CommandDisposition.Applied);
                        try
                        {
                            string folder = Path.Combine(Environment.GetFolderPath(
                                Environment.SpecialFolder.LocalApplicationData), "QuanLyPhongMay", "ReceivedFiles");
                            string path = await ClassroomFile.SaveAsync(folder, name, content, ct).ConfigureAwait(false);
                            Console.WriteLine($"[Tệp lớp học] Đã lưu: {path}");
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            Console.WriteLine($"[Tệp lớp học] Không lưu được {name}: {ex.Message}");
                        }
                        break;
                    }

                    case PacketType.TeacherScreenFrame when teacherScreen is not null:
                    {
                        if (packet.Payload.Length == 0)
                        {
                            await teacherScreen.StopAsync().ConfigureAwait(false);
                        }
                        else if (packet.Payload.Length <= ProtocolConstants.MaxTeacherScreenBytes)
                        {
                            teacherScreen.Show(packet.Payload);
                        }
                        break;
                    }

                    case PacketType.PingPong:
                    {
                        var ping = packet.DeserializeJson<PingPongPayload>();
                        if (ping is { IsPong: false })
                        {
                            MarkInboundLiveness(connection, RemoteControlExecutor.CommandDisposition.Applied);
                            var pong = PacketEnvelope.FromJson(PacketType.PingPong, new PingPongPayload
                            {
                                IsPong = true,
                                SentAtUnixMs = ping.SentAtUnixMs
                            });
                            if (!await TryWriteAsync(connection, pong.Type, pong.Payload, ct).ConfigureAwait(false))
                            {
                                return;
                            }

                            Interlocked.Increment(ref _pongCount);
                        }
                        break;
                    }
                }
            }
            finally
            {
                _ackConnection.Value = previousAckConnection;
            }
        }
    }

    private async Task SendAckAsync(AckResponsePayload ack)
    {
        await SendAckOnConnectionAsync(_ackConnection.Value, ack).ConfigureAwait(false);
    }

    private Func<AckResponsePayload, Task> CreateAckCallback(TcpConnection? connection) =>
        ack => SendAckOnConnectionAsync(connection, ack);

    private async Task SendAckOnConnectionAsync(TcpConnection? connection, AckResponsePayload ack)
    {
        if (connection is null || connection.IsClosed)
        {
            return;
        }

        try
        {
            var packet = PacketEnvelope.FromJson(PacketType.Ack, ack);
            await TryWriteAsync(connection, packet.Type, packet.Payload, CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // ACK chỉ là báo cáo; lỗi ghi đã được TryWriteAsync xử lý đúng phiên.
        }
    }

    /// <summary>
    /// Chỉ inbound đã được executor chấp nhận (kể cả duplicate hợp lệ) mới gia hạn liveness và mốc fail-safe.
    /// Lệnh bị từ chối (ID rỗng, cùng ID khác nội dung, sổ chống lặp đầy) không chứng minh Server đang phục vụ,
    /// nên không được kéo dài đồng hồ. Chỉ phiên đang active mới được mark; callback/packet cũ không "cứu" phiên mới.
    /// </summary>
    private void MarkInboundLiveness(TcpConnection? connection, RemoteControlExecutor.CommandDisposition disposition)
    {
        if (disposition == RemoteControlExecutor.CommandDisposition.Rejected)
        {
            return;
        }

        if (connection is null || !ReferenceEquals(Volatile.Read(ref _activeConnection), connection) || connection.IsClosed)
        {
            return;
        }

        long now = Stopwatch.GetTimestamp();
        connection.MarkValidInbound(now);
        lock (_failSafeGate)
        {
            _failSafeState = _failSafeState with { LastInboundTicks = now };
        }

        // Mốc liveness của riêng phiên: callback/lệnh của phiên cũ không được kéo dài phiên mới.
        Volatile.Write(ref _activeSessionLastInboundTicks, now);
        Volatile.Write(ref _activeSessionHasInbound, 1);
    }

    /// <summary>
    /// Chạy ĐỒNG BỘ bởi executor ngay sau khi lệnh LOCK/UNLOCK được chấp nhận và TRƯỚC khi ACK được ghi.
    /// Mục đích: trạng thái khóa, policy fail-safe và mốc an toàn phải được commit trong MỘT lần ghi
    /// (một snapshot bất biến), để watchdog không đọc được LOCK mới đi kèm policy/mốc cũ.
    /// Executor của Agent đọc chính snapshot này qua <c>isLockedProvider</c>; không còn bản sao cờ khóa
    /// thứ hai để lệch pha khi thread bị dừng giữa callback và bước gán cũ.
    /// Liveness của phiên dùng đúng connection nguồn của lệnh (<see cref="_ackConnection"/>), không dùng
    /// <see cref="_activeConnection"/>: lệnh của phiên cũ không được gia hạn phiên mới.
    /// </summary>
    private void OnLockAppliedByExecutor(LockInputPayload cmd)
    {
        TcpConnection? source = _ackConnection.Value;
        bool sourceIsActive = source is not null
            && ReferenceEquals(Volatile.Read(ref _activeConnection), source)
            && !source.IsClosed;

        long now = Stopwatch.GetTimestamp();
        int clamped = Math.Clamp(
            cmd.FailSafeUnlockSeconds,
            ProtocolConstants.MinFailSafeAutoUnlockSeconds,
            ProtocolConstants.MaxFailSafeAutoUnlockSeconds);

        lock (_failSafeGate)
        {
            _failSafeState = new FailSafeState(cmd.Locked, clamped, now);
        }

        if (sourceIsActive)
        {
            source!.MarkValidInbound(now);
            Volatile.Write(ref _activeSessionLastInboundTicks, now);
            Volatile.Write(ref _activeSessionHasInbound, 1);
        }
    }

    private async Task LivenessWatchdogLoopAsync(CancellationToken ct)
    {
        Interlocked.Exchange(ref _watchdogLoopRunning, 1);
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                TcpConnection? connection = Volatile.Read(ref _activeConnection);

                FailSafeState state;
                lock (_failSafeGate)
                {
                    state = _failSafeState;
                }

                if (WatchdogBeforeDecisionForTest is { } pauseBeforeDecision)
                {
                    await pauseBeforeDecision(ct).ConfigureAwait(false);
                }

                // Quyết định trên MỘT snapshot bất biến: locked, policy và mốc inbound đến từ cùng
                // một lần ghi. Nếu LOCK mới commit trong lúc chờ seam, reference đã đổi -> không được
                // dùng snapshot cũ để mở khóa; bỏ qua tick này và để tick sau đánh giá state mới.
                if (state.Locked
                    && Stopwatch.GetElapsedTime(state.LastInboundTicks).TotalSeconds >= state.FailSafeSeconds)
                {
                    lock (_failSafeGate)
                    {
                        if (ReferenceEquals(_failSafeState, state))
                        {
                            // Gọi trong cùng gate: LOCK mới (publish state dưới gate này) không thể
                            // chen giữa quyết định và việc hạ cờ khóa của executor. Chỉ hạ snapshot
                            // khi adapter xác nhận side effect; unsupported OS không ACK Applied giả.
                            if (_controlExecutor.TriggerFailSafeUnlockIfDisconnected().Applied)
                            {
                                _failSafeState = state with { Locked = false };
                            }
                        }
                    }
                }

                if (connection is null || connection.IsClosed)
                {
                    continue;
                }

                // Liveness của phiên active dùng mốc RIÊNG của phiên, không dùng mốc fail-safe toàn Agent:
                // callback/lệnh của phiên cũ không được gia hạn phiên mới. Mốc activation đã được khởi tạo
                // trước khi publish _activeConnection nên không còn khoảng hở handshake/frame đầu.
                bool hasInbound = Volatile.Read(ref _activeSessionHasInbound) == 1;
                long livenessBaseTicks = hasInbound
                    ? Volatile.Read(ref _activeSessionLastInboundTicks)
                    : Volatile.Read(ref _activeSessionActivatedTicks);
                double noSessionInboundMs = Stopwatch.GetElapsedTime(livenessBaseTicks).TotalMilliseconds;
                double sessionGraceMs = hasInbound
                    ? _inboundLivenessTimeoutMs
                    : _sessionInboundGraceMs;

                if (noSessionInboundMs >= sessionGraceMs)
                {
                    // Server im inbound quá hạn liveness: abort đúng phiên active để sender/receiver
                    // thoát và vòng reconnect dọn phiên rồi thử lại. Không tác động phiên đã thay.
                    TcpConnection? current = Volatile.Read(ref _activeConnection);
                    if (current is not null && ReferenceEquals(current, connection) && !current.IsClosed)
                    {
                        current.Abort();
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        finally
        {
            Interlocked.Exchange(ref _watchdogLoopRunning, 0);
        }
    }

    /// <summary>
    /// Snapshot fail-safe bất biến: trạng thái khóa, policy và mốc inbound toàn Agent. Mọi cập nhật
    /// tạo một instance mới dưới <see cref="_failSafeGate"/>; watchdog đọc một reference nên không thể
    /// thấy policy/mốc/locked lai giữa hai lần cập nhật.
    /// </summary>
    private sealed record FailSafeState(bool Locked, int FailSafeSeconds, long LastInboundTicks);

    /// <summary>Cặp IP/port bất biến để discovery đổi endpoint nguyên khối.</summary>
    private sealed record ServerEndpoint(string Ip, int Port);

    /// <summary>
    /// Ownership của một phiên TCP: socket, stream, write lock và token vòng đời. Không tái sử dụng sau lỗi.
    /// </summary>
    private sealed class TcpConnection
    {
        private readonly System.Net.Sockets.TcpClient _client;
        private int _closed;
        private int _validInbound;
        private long _firstValidInboundTicks;
        private long _lastValidInboundTicks;

        public TcpConnection(
            System.Net.Sockets.TcpClient client,
            ServerEndpoint endpoint,
            long generation,
            Stream stream)
        {
            _client = client;
            Endpoint = endpoint;
            Generation = generation;
            Stream = stream;
            Lifetime = new CancellationTokenSource();
        }

        public ServerEndpoint Endpoint { get; }
        public long Generation { get; }
        public Stream Stream { get; }
        public SemaphoreSlim WriteLock { get; } = new(1, 1);
        public CancellationTokenSource Lifetime { get; }
        public bool IsClosed => Volatile.Read(ref _closed) != 0;
        public bool HasValidInbound => Volatile.Read(ref _validInbound) != 0;
        public long FirstValidInboundTicks => Volatile.Read(ref _firstValidInboundTicks);
        public long LastValidInboundTicks => Volatile.Read(ref _lastValidInboundTicks);

        /// <summary>
        /// Ghi nhận inbound đã được chấp nhận. Giữ mốc đầu và mốc cuối của chính phiên để đo
        /// traffic có thực sự trải qua khoảng ổn định hay chỉ là một packet rồi im.
        /// </summary>
        public void MarkValidInbound(long nowTicks)
        {
            if (Volatile.Read(ref _firstValidInboundTicks) == 0)
            {
                Interlocked.CompareExchange(ref _firstValidInboundTicks, nowTicks, 0);
            }

            Volatile.Write(ref _lastValidInboundTicks, nowTicks);
            Volatile.Write(ref _validInbound, 1);
        }

        /// <summary>Huỷ token phiên rồi đóng socket; idempotent.</summary>
        public void Abort()
        {
            if (Interlocked.Exchange(ref _closed, 1) != 0)
            {
                return;
            }

            try
            {
                Lifetime.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            try
            {
                _client.Close();
            }
            catch
            {
            }
        }

        /// <summary>
        /// Close the transport after the session tasks have joined. Do not dispose Lifetime or WriteLock:
        /// executor ACK callbacks can outlive CommandReceiverLoopAsync while waiting for that lock, and
        /// their finally block must still be able to release it and read the cancellation token. These
        /// managed coordination objects have no OS handle; they become collectible with the connection
        /// after the last callback drops its reference.
        /// </summary>
        public void Dispose()
        {
            Stream.Dispose();
        }
    }
}

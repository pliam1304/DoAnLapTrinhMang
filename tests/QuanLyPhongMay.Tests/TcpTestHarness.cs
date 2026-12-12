using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Common.Security;
using QuanLyPhongMay.Server.State;
using QuanLyPhongMay.Server.TcpServer;

namespace QuanLyPhongMay.Tests;

/// <summary>
/// Hạ tầng dùng chung cho các test TCP loopback: dựng server ở cổng 0, chờ có điều kiện và một
/// đầu cuối máy trạm nói đúng <see cref="PacketFramer"/> của sản phẩm. Tách khỏi file lifecycle
/// để test ACK/ledger không phải sao chép lại logic đóng khung.
/// </summary>
internal static class TcpTestHarness
{
    public static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);

    public static async Task<(TcpControlServer Server, int Port)> StartServerAsync(
        WorkstationRegistry registry,
        TelemetryService telemetry,
        int maxConnections = ProtocolConstants.MaxConcurrentTcpConnections,
        int handshakeTimeoutMs = ProtocolConstants.TcpHandshakeTimeoutMs,
        int sendTimeoutMs = ProtocolConstants.TcpSendTimeoutMs,
        int dispatchConcurrency = ProtocolConstants.MaxDispatchConcurrency,
        int pendingCapacity = PendingCommandLedger.DefaultCapacity,
        int resultCapacity = PendingCommandLedger.DefaultResultCapacity,
        TimeSpan? resultRetention = null,
        TimeSpan? pendingTtl = null,
        Func<DateTimeOffset>? ledgerClock = null,
        int pingIntervalMs = 60_000,
        int pongTimeoutMs = 60_000,
        int port = 0,
        Func<TimeSpan>? retryElapsed = null,
        int retryCapacity = RetryDescriptorRegistry.DefaultCapacity,
        TimeSpan? retryRetention = null,
        Func<DateTimeOffset>? retryUtcNow = null,
        TimeSpan? expiryPollInterval = null)
    {
        // Cổng 0: server giữ cổng OS cấp suốt thời gian test, không có khoảng trống như probe-rồi-đóng.
        // pendingTtl chỉ dùng ở test cần hạn ngắn; sản phẩm dùng DefaultTtl khi không truyền.
        // ledgerClock cho phép đẩy đồng hồ của sổ lệnh mà không chờ countdown thật.
        // resultCapacity cho phép kiểm lịch sử kết quả có trần hữu hạn; resultRetention kiểm tuổi.
        // retryElapsed là đồng hồ đơn điệu của descriptor; retryUtcNow chỉ là mốc audit (UTC nhảy không
        // được đổi TTL/eviction). expiryPollInterval hạ tần suất vòng hết hạn để test R2 tất định.
        // Heartbeat mặc định rất dài ở các test không thuộc OC-03 để PING không chen vào fixture
        // WriteOverride; TcpHeartbeatTests truyền interval/timeout ngắn tường minh.
        var server = new TcpControlServer(
            registry,
            telemetry,
            port,
            IPAddress.Loopback,
            maxConnections,
            handshakeTimeoutMs,
            sendTimeoutMs,
            dispatchConcurrency,
            new PendingCommandLedger(pendingCapacity, ledgerClock, resultCapacity, resultRetention),
            pendingTtl,
            pingIntervalMs,
            pongTimeoutMs,
            new RetryDescriptorRegistry(retryCapacity, retryElapsed, retryRetention, retryUtcNow),
            expiryPollInterval);
        await server.StartAsync(CancellationToken.None);
        return (server, server.BoundPort);
    }

    public static async Task StopServerAsync(TcpControlServer server)
    {
        try
        {
            await server.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            server.Dispose();
        }
    }

    public static async Task WaitUntilAsync(Func<bool> condition, string because, TimeSpan? timeout = null)
    {
        DateTime deadline = DateTime.UtcNow + (timeout ?? WaitTimeout);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Hết thời gian chờ: {because}");
            }

            await Task.Delay(10);
        }
    }

    /// <summary>
    /// Chờ có điều kiện trong hạn, trả false nếu hết hạn. Dùng cho phép thử "điều này **không** xảy ra":
    /// ví dụ chứng minh target đang chờ không lọt vào vùng ghi khi cổng còn đầy.
    /// </summary>
    public static async Task<bool> WaitForConditionAsync(Func<bool> condition, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                return false;
            }

            await Task.Delay(10);
        }

        return true;
    }

    /// <summary>Ghi lại giá trị lớn nhất từng thấy bằng CAS, không dùng lock.</summary>
    public static void TrackMax(ref int target, int value)
    {
        int seen;
        while (value > (seen = Volatile.Read(ref target)))
        {
            if (Interlocked.CompareExchange(ref target, value, seen) == seen)
            {
                return;
            }
        }
    }

    /// <summary>
    /// Barrier không dựa vào PONG bịa: gửi một ScreenFrame (đúng đường nghiệp vụ, TCP bảo toàn thứ tự)
    /// rồi chờ bộ đếm frame của phiên tăng. Mọi gói gửi trước đó trên cùng stream đã được xử lý.
    /// </summary>
    public static async Task FrameBarrierAsync(
        Peer peer,
        WorkstationRegistry registry,
        string clientId,
        string because = "barrier frame chưa tới")
    {
        long before = registry.GetById(clientId)?.TotalFramesReceived ?? 0;
        await peer.SendRawAsync(PacketType.ScreenFrame, new byte[] { 0xFF, 0xD8, 0xBA, 0x01 });
        await WaitUntilAsync(
            () => (registry.GetById(clientId)?.TotalFramesReceived ?? 0) > before,
            because);
    }

    /// <summary>
    /// Chờ task có hạn và đổi `TimeoutException` trần thành thông điệp kiểm thử rõ ràng —
    /// nếu không, một đợt gửi bị treo chỉ báo "The operation has timed out" và không nói được vì sao.
    /// </summary>
    public static async Task<T> WithTimeoutAsync<T>(Task<T> task, string because, TimeSpan? timeout = null)
    {
        try
        {
            return await task.WaitAsync(timeout ?? WaitTimeout);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"Hết thời gian chờ: {because}");
        }
    }
}

/// <summary>Đầu cuối TCP phía máy trạm dùng trong test, nói đúng PacketFramer của sản phẩm.</summary>
internal sealed class Peer : IAsyncDisposable
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    private Peer(TcpClient client)
    {
        _client = client;
        _client.NoDelay = true;
        _stream = client.GetStream();
    }

    public static async Task<Peer> ConnectAsync(int port)
    {
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        return new Peer(client);
    }

    public async Task SendHandshakeAsync(
        string clientId, string? authTag = null, bool isSimulated = true, bool supportsTeacherScreen = false)
    {
        long timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var payload = new HandshakePayload
        {
            ClientId = clientId,
            Hostname = "TEST-PC",
            OsDescription = "Test",
            Username = "tester",
            IpAddress = string.Empty,
            IsSimulated = isSimulated,
            SupportsTeacherScreen = supportsTeacherScreen,
            TimestampUnixMs = timestamp,
            AuthTag = authTag ?? PacketAuthHelper.ComputeTag(
                QuanLyPhongMayRuntimeConfig.Current.ClusterKey,
                clientId,
                "TEST-PC",
                timestamp.ToString())
        };

        await SendJsonAsync(PacketType.Handshake, payload);
    }

    public Task SendPongAsync(long sentAtUnixMs)
    {
        return SendJsonAsync(PacketType.PingPong, new PingPongPayload
        {
            IsPong = true,
            SentAtUnixMs = sentAtUnixMs
        });
    }

    /// <summary>
    /// Đọc probe PING thật của Server, trả PONG cùng token và trả token đó. Không bịa timestamp:
    /// RTT/deadline phía Server chỉ dựa trên token thật của probe đang chờ.
    /// </summary>
    public async Task<long> AnswerNextProbeAsync(TimeSpan timeout)
    {
        PacketEnvelope? packet = await ReadUntilTypeAsync(PacketType.PingPong, timeout);
        Assert.NotNull(packet);

        PingPongPayload? ping = packet.DeserializeJson<PingPongPayload>();
        Assert.NotNull(ping);
        Assert.False(ping.IsPong, "Server chỉ gửi PING, không gửi PONG");
        Assert.True(ping.SentAtUnixMs > 0, "Probe phải có token dương");

        await SendPongAsync(ping.SentAtUnixMs);
        return ping.SentAtUnixMs;
    }

    public Task SendAckAsync(
        string commandId,
        string commandType,
        string clientId,
        bool success = true,
        string detail = "ack",
        string hostname = "TEST-PC",
        int attempt = 0,
        bool? currentLocked = null)
    {
        return SendJsonAsync(PacketType.Ack, new AckResponsePayload
        {
            CommandId = commandId,
            Attempt = attempt,
            ClientId = clientId,
            Hostname = hostname,
            CommandType = commandType,
            Success = success,
            Detail = detail,
            CurrentLocked = currentLocked
        });
    }

    public async Task SendJsonAsync<T>(PacketType type, T payload)
    {
        PacketEnvelope envelope = PacketEnvelope.FromJson(type, payload);
        await SendRawAsync(envelope.Type, envelope.Payload);
    }

    public async Task SendRawAsync(PacketType type, byte[] payload)
    {
        await PacketFramer.WritePacketAsync(_stream, type, payload, _writeLock);
    }

    /// <summary>Ghi byte thô không đóng khung — dùng để giả lập header/payload gửi dở.</summary>
    public async Task SendRawBytesAsync(byte[] bytes)
    {
        await _writeLock.WaitAsync();
        try
        {
            await _stream.WriteAsync(bytes);
            await _stream.FlushAsync();
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>Gửi trọn header khai báo <paramref name="declaredLength"/> nhưng chỉ một phần payload.</summary>
    public Task SendPartialFrameAsync(PacketType type, int declaredLength, int payloadBytesToSend)
    {
        byte[] buffer = new byte[ProtocolConstants.HeaderSize + payloadBytesToSend];
        buffer[0] = ProtocolConstants.MagicHigh;
        buffer[1] = ProtocolConstants.MagicLow;
        buffer[2] = (byte)type;
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(3, 4), declaredLength);
        return SendRawBytesAsync(buffer);
    }

    public async Task<PacketEnvelope?> ReadUntilTypeAsync(PacketType type, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            while (true)
            {
                PacketEnvelope? packet = await PacketFramer.ReadPacketAsync(_stream, cts.Token);
                if (packet is null || packet.Type == type)
                {
                    return packet;
                }
            }
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (IOException) when (cts.IsCancellationRequested)
        {
            return null; // huỷ do hết giờ đọc, không phải đối phương đóng
        }
    }

    /// <summary>
    /// Đọc gói lệnh Server vừa phát và trả ID mà Agent sẽ dùng để ACK. Đây là cách fixture tạo
    /// "lệnh thật" thay vì bịa ID: ID luôn lấy từ chính payload trên wire.
    /// </summary>
    public async Task<string> ReadCommandIdAsync(PacketType type, TimeSpan timeout)
    {
        PacketEnvelope? packet = await ReadUntilTypeAsync(type, timeout);
        Assert.NotNull(packet);

        string? commandId = type switch
        {
            PacketType.CmdLockInput => packet.DeserializeJson<LockInputPayload>()?.CommandId,
            PacketType.CmdShutdown => packet.DeserializeJson<ShutdownCommandPayload>()?.CommandId,
            PacketType.CmdAlert => packet.DeserializeJson<EmergencyAlertPayload>()?.AlertId,
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Loại lệnh không có ID để đọc.")
        };

        Assert.False(string.IsNullOrEmpty(commandId), $"Gói {type} không có ID lệnh.");
        return commandId!;
    }

    /// <summary>Đọc tới khi đối phương đóng kết nối; trả false nếu quá hạn.</summary>
    public async Task<bool> WaitForCloseAsync(TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            while (true)
            {
                PacketEnvelope? packet = await PacketFramer.ReadPacketAsync(_stream, cts.Token);
                if (packet is null)
                {
                    return true;
                }
            }
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (IOException) when (cts.IsCancellationRequested)
        {
            // NetworkStream có thể bọc huỷ thành IOException; đây là hết giờ, không phải đóng.
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (SocketException)
        {
            return true;
        }
    }

    public ValueTask DisposeAsync()
    {
        _stream.Dispose();
        _client.Dispose();
        _writeLock.Dispose();
        return ValueTask.CompletedTask;
    }
}

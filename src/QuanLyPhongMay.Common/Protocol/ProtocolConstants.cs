namespace QuanLyPhongMay.Common.Protocol;

/// <summary>
/// Các hằng số giao thức mạng tầng Transport (UDP Broadcast &amp; TCP Binary Stream) của hệ thống QuanLyPhongMay.
/// </summary>
public static class ProtocolConstants
{
    // 2 byte định danh đầu khung gói tin TCP (0xAA 0x55)
    public const byte MagicHigh = 0xAA;
    public const byte MagicLow = 0x55;
    public const int HeaderSize = 7; // [Magic: 2B][Type: 1B][Length: 4B Big-Endian]

    // Cổng mạng mặc định
    public const int DefaultUdpDiscoveryPort = 9999;
    public const int DefaultTcpControlPort = 8888;
    public const int DefaultDashboardHttpPort = 5050;

    // Chu kỳ & Timeout (ms / giây)
    public const int UdpBroadcastIntervalMs = 3000;
    public const int ClientOfflineTtlMs = 10000;
    public const int TcpPingIntervalMs = 5000;

    // Hạn một probe PING phải được trả PONG. Đây là quyết định thiết kế cho LAN nội bộ,
    // chưa đo tải; chỉ một probe đang chờ tại một thời điểm.
    public const int TcpPongTimeoutMs = 5000;
    public const int FailSafeAutoUnlockSeconds = 30;
    public const int MinFailSafeAutoUnlockSeconds = 1;
    public const int MaxFailSafeAutoUnlockSeconds = 300;

    // Watchdog liveness phía Agent (OC-05): nếu không nhận gói inbound hợp lệ từ Server quá hạn này,
    // Agent abort đúng phiên để reconnect. Mặc định tương thích heartbeat Server (5s interval + 2s send
    // budget + 5s pong timeout) + dư địa scheduler; chưa đo LAN thực.
    public const int TcpInboundLivenessTimeoutMs = 15_000;

    // Giới hạn tài nguyên phía Server (P1c). Đây là tham số thiết kế cho phòng ~30 máy, không phải số đo.
    public const int TcpHandshakeTimeoutMs = 5000;
    public const int MaxConcurrentTcpConnections = 64;

    // Đường gửi phía Server (P2a): hạn cho một lần gửi (chờ write lock + ghi frame) và số lần gửi song song.
    public const int TcpSendTimeoutMs = 2000;
    public const int MaxDispatchConcurrency = 8;

    // Giới hạn kích thước gói tối đa (10 MB) để chống tràn bộ nhớ khi frame bị lỗi
    public const int MaxPayloadSizeBytes = 10 * 1024 * 1024;
    public const int MaxTeacherScreenBytes = 512 * 1024;
}

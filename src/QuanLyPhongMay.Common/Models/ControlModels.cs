namespace QuanLyPhongMay.Common.Models;

/// <summary>
/// Gói tin bắt tay (0x01 HANDSHAKE) khi Client vừa mở kết nối TCP tới Server.
/// </summary>
public sealed class HandshakePayload
{
    public string ClientId { get; set; } = string.Empty;
    public string Hostname { get; set; } = string.Empty;
    public string OsDescription { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string IpAddress { get; set; } = string.Empty;
    public int ScreenWidth { get; set; } = 1920;
    public int ScreenHeight { get; set; } = 1080;
    public bool IsSimulated { get; set; }
    public bool SupportsTeacherScreen { get; set; }
    public bool SupportsFileDestinations { get; set; }
    public bool SupportsClassroomFiles { get; set; }
    public bool SupportsLessons { get; set; }
    public bool SupportsMonitoring { get; set; }
    public long TimestampUnixMs { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public string AuthTag { get; set; } = string.Empty;
}

/// <summary>
/// Gói cấu hình luồng ảnh JPEG (0x06 CMD_STREAM_CONFIG): chuyển đổi giữa chế độ Grid và chế độ Zoom HD.
/// </summary>
public sealed class StreamConfigPayload
{
    public int Width { get; set; } = 480;
    public int Height { get; set; } = 270;
    public int Quality { get; set; } = 45;
    public int Fps { get; set; } = 1;
    public string Mode { get; set; } = "grid"; // "grid" | "zoom" | "paused"

    public static StreamConfigPayload CreateGridDefault() => new()
    {
        Width = 480,
        Height = 270,
        Quality = 45,
        Fps = 1,
        Mode = "grid"
    };

    public static StreamConfigPayload CreateZoomHd() => new()
    {
        Width = 960,
        Height = 540,
        Quality = 75,
        Fps = 18,
        Mode = "zoom"
    };
}

/// <summary>
/// Lệnh khóa / mở khóa chuột và bàn phím (0x03 CMD_LOCK_INPUT).
/// </summary>
public sealed class LockInputPayload
{
    public string CommandId { get; set; } = Guid.NewGuid().ToString("N")[..10];

    /// <summary>
    /// Lần gửi của cùng <see cref="CommandId"/>: 0 là lần đầu, mỗi lần gửi lại +1. JSON cũ thiếu
    /// trường này đọc ra 0, nên Agent/Server cũ vẫn tương thích và vẫn khớp entry attempt 0.
    /// </summary>
    public int Attempt { get; set; }

    public bool Locked { get; set; }
    public string Message { get; set; } = "MÁY TRẠM ĐANG BỊ KHÓA BỞI GIẢNG VIÊN / QUẢN TRỊ VIÊN";
    public int FailSafeUnlockSeconds { get; set; } = 30;
}

/// <summary>
/// Lệnh tắt máy từ xa hoặc hủy tắt máy (0x04 CMD_SHUTDOWN).
/// </summary>
public sealed class ShutdownCommandPayload
{
    public string CommandId { get; set; } = Guid.NewGuid().ToString("N")[..10];

    /// <summary>Lần gửi của cùng <see cref="CommandId"/>; xem <see cref="LockInputPayload.Attempt"/>.</summary>
    public int Attempt { get; set; }

    public string Action { get; set; } = "shutdown"; // "shutdown" | "cancel"
    public int DelaySeconds { get; set; } = 15;
    public bool DryRun { get; set; } = true; // Safe Mode khi demo
    public string Reason { get; set; } = "Kết thúc ca thực hành phòng máy";
}

/// <summary>
/// Lệnh gửi thông báo khẩn cấp (0x05 CMD_ALERT) hiển thị cửa sổ AlwaysOnTop trên máy trạm.
/// </summary>
public sealed class EmergencyAlertPayload
{
    public string AlertId { get; set; } = Guid.NewGuid().ToString("N")[..10];

    /// <summary>Lần gửi của cùng <see cref="AlertId"/>; xem <see cref="LockInputPayload.Attempt"/>.</summary>
    public int Attempt { get; set; }

    public string Title { get; set; } = "THÔNG BÁO KHẨN TỪ GIẢNG VIÊN";
    public string Message { get; set; } = string.Empty;
    public string Severity { get; set; } = "urgent"; // "urgent" | "warning" | "info"
    public bool RequireAck { get; set; } = true;
    public long CreatedAtUnixMs { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

/// <summary>
/// Gói phản hồi xác nhận thực thi lệnh từ Client về Server (0x07 ACK).
/// </summary>
public sealed class AckResponsePayload
{
    public string CommandId { get; set; } = string.Empty;

    /// <summary>
    /// Echo lại attempt của lệnh đang được xác nhận. Agent cũ không gửi trường này (đọc ra 0), nên
    /// ACK của nó chỉ khớp entry attempt 0 — đúng giới hạn "retry tới Agent cũ sẽ hết hạn".
    /// </summary>
    public int Attempt { get; set; }

    public string ClientId { get; set; } = string.Empty;
    public string Hostname { get; set; } = string.Empty;
    public string CommandType { get; set; } = string.Empty; // "LOCK" | "UNLOCK" | "ALERT_READ" | "SHUTDOWN" | "CANCEL_SHUTDOWN"
    public bool Success { get; set; } = true;
    public string Detail { get; set; } = string.Empty;

    /// <summary>
    /// Ảnh chụp trạng thái khóa của Agent tại thời điểm tạo ACK (chỉ có nghĩa với LOCK/UNLOCK).
    /// Null khi Agent cũ hoặc lệnh không liên quan tới khóa. Server chưa áp trường này vào registry
    /// (đó là T7); hiện chỉ mang trên wire để không phải đổi hợp đồng lần nữa.
    /// </summary>
    public bool? CurrentLocked { get; set; }

    public long TimestampUnixMs { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

/// <summary>
/// Gói kiểm tra kết nối sống và đo độ trễ RTT (0x08 PING_PONG).
/// </summary>
public sealed class PingPongPayload
{
    public bool IsPong { get; set; }
    public long SentAtUnixMs { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

using System.Collections.Concurrent;
using QuanLyPhongMay.Common.Models;

namespace QuanLyPhongMay.Server.State;

public sealed class ActivityLogEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Category { get; set; } = "INFO"; // "UDP" | "TCP" | "LOCK" | "ALERT" | "SHUTDOWN"
    public string Message { get; set; } = string.Empty;
    public string TimestampText { get; set; } = DateTime.Now.ToString("HH:mm:ss");
}

public sealed class AlertBroadcastRecord
{
    public string AlertId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Severity { get; set; } = "urgent";
    public string SentAtText { get; set; } = DateTime.Now.ToString("HH:mm:ss");
    public int TargetCount { get; set; }
    public ConcurrentDictionary<string, string> AcknowledgedWorkstations { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Dịch vụ thống kê thông số mạng (Telemetry), theo dõi xác nhận đọc Thông báo khẩn (ACK) và Nhật ký hệ thống.
/// </summary>
public sealed class TelemetryService
{
    internal NetworkJournal Network { get; } = new();
    private readonly DemoLogWriter? _demoLogs;
    private long _lastFrameSummary = Environment.TickCount64;
    public TelemetryService(DemoLogWriter? demoLogs = null) => _demoLogs = demoLogs;
    public void Trace(string category, string message) => _demoLogs?.Write(category, message);
    private readonly ConcurrentQueue<ActivityLogEntry> _logs = new();
    private readonly ConcurrentDictionary<string, AlertBroadcastRecord> _alerts = new();

    private long _udpPacketsCount;
    private long _tcpFramesCount;
    private long _commandsSentCount;

    public long UdpPacketsCount => Interlocked.Read(ref _udpPacketsCount);
    public long TcpFramesCount => Interlocked.Read(ref _tcpFramesCount);
    public long CommandsSentCount => Interlocked.Read(ref _commandsSentCount);

    public void IncrementUdpPackets() => Interlocked.Increment(ref _udpPacketsCount);
    public void IncrementTcpFrames()
    {
        long count = Interlocked.Increment(ref _tcpFramesCount);
        long now = Environment.TickCount64;
        long previous = Volatile.Read(ref _lastFrameSummary);
        if (now - previous >= 5000 && Interlocked.CompareExchange(ref _lastFrameSummary, now, previous) == previous)
            Trace("STREAM", $"JPEG frames received total={count}; summary interval >=5s; image bytes are not logged");
    }
    public void IncrementCommandsSent() => Interlocked.Increment(ref _commandsSentCount);

    public void AddLog(string category, string message)
    {
        // Avoid exporting arbitrary alert titles, ACK details, account names or peer-provided secrets.
        Trace(category, category is "UDP" or "STARTUP" ? message : $"event recorded category={category}; inspect Dashboard for details");
        _logs.Enqueue(new ActivityLogEntry
        {
            Category = category,
            Message = message,
            TimestampText = DateTime.Now.ToString("HH:mm:ss")
        });

        while (_logs.Count > 60)
        {
            _logs.TryDequeue(out _);
        }
    }

    public IReadOnlyList<ActivityLogEntry> GetRecentLogs(int maxCount = 25)
    {
        return _logs.Reverse().Take(maxCount).ToList();
    }

    public void RegisterAlertBroadcast(EmergencyAlertPayload alert, int targetCount)
    {
        var record = new AlertBroadcastRecord
        {
            AlertId = alert.AlertId,
            Title = alert.Title,
            Message = alert.Message,
            Severity = alert.Severity,
            SentAtText = DateTime.Now.ToString("HH:mm:ss"),
            TargetCount = Math.Max(1, targetCount)
        };
        _alerts[alert.AlertId] = record;
    }

    public void RecordAlertAck(AckResponsePayload ack)
    {
        // Chỉ ACK thành công mới được tính là "đã đọc"; Success=false vẫn là báo cáo thất bại.
        if (ack.Success &&
            ack.CommandType == "ALERT_READ" &&
            _alerts.TryGetValue(ack.CommandId, out AlertBroadcastRecord? record))
        {
            record.AcknowledgedWorkstations[ack.ClientId] = ack.Hostname;
        }
    }

    public IReadOnlyList<object> GetAlertSummaries()
    {
        return _alerts.Values
            .OrderByDescending(a => a.SentAtText)
            .Take(10)
            .Select(a => new
            {
                a.AlertId,
                a.Title,
                a.Message,
                a.Severity,
                a.SentAtText,
                a.TargetCount,
                AckCount = a.AcknowledgedWorkstations.Count,
                AckHostnames = a.AcknowledgedWorkstations.Values.OrderBy(x => x).ToList()
            })
            .ToList<object>();
    }
}

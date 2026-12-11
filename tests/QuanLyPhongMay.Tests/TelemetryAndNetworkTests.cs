using System.Net;
using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Networking;
using QuanLyPhongMay.Server.State;

namespace QuanLyPhongMay.Tests;

public sealed class TelemetryAndNetworkTests
{
    [Fact]
    public void TelemetryService_TracksCountersAlertAcksAndCapsLogQueue()
    {
        var telemetry = new TelemetryService();
        telemetry.IncrementUdpPackets();
        telemetry.IncrementTcpFrames();
        telemetry.IncrementCommandsSent();

        Assert.Equal(1, telemetry.UdpPacketsCount);
        Assert.Equal(1, telemetry.TcpFramesCount);
        Assert.Equal(1, telemetry.CommandsSentCount);

        telemetry.RegisterAlertBroadcast(new EmergencyAlertPayload
        {
            AlertId = "alert-99",
            Title = "Kiểm tra kết nối",
            Message = "Vui lòng giữ nguyên vị trí"
        }, targetCount: 3);

        telemetry.RecordAlertAck(new AckResponsePayload
        {
            CommandId = "alert-99",
            ClientId = "may-01",
            Hostname = "MAY-01",
            CommandType = "ALERT_READ"
        });

        Assert.Single(telemetry.GetAlertSummaries());

        for (int i = 0; i < 80; i++)
        {
            telemetry.AddLog("INFO", $"Event {i}");
        }

        Assert.Equal(25, telemetry.GetRecentLogs(25).Count);
        Assert.Equal(60, telemetry.GetRecentLogs(100).Count);
    }

    [Fact]
    public void RecordAlertAck_SameMachineDifferentCasing_CountsOnce()
    {
        var telemetry = new TelemetryService();
        telemetry.RegisterAlertBroadcast(new EmergencyAlertPayload
        {
            AlertId = "alert-casing",
            Title = "Test",
            Message = "Test"
        }, targetCount: 1);

        // P1b: cùng một máy báo hai lần với casing khác (ví dụ reconnect) chỉ được tính một.
        // Kiểm ở tầng telemetry vì đường end-to-end nay bị sổ lệnh P2b1 chặn trước.
        foreach (string clientId in new[] { "may-01", "MAY-01" })
        {
            telemetry.RecordAlertAck(new AckResponsePayload
            {
                CommandId = "alert-casing",
                ClientId = clientId,
                Hostname = "MAY-01",
                CommandType = "ALERT_READ",
                Success = true
            });
        }

        object summary = Assert.Single(telemetry.GetAlertSummaries());
        Assert.Equal(1, (int)summary.GetType().GetProperty("AckCount")!.GetValue(summary)!);
    }

    [Fact]
    public void RecordAlertAck_FailedAck_IsNotCountedAsRead()
    {
        var telemetry = new TelemetryService();
        telemetry.RegisterAlertBroadcast(new EmergencyAlertPayload
        {
            AlertId = "alert-fail",
            Title = "Test",
            Message = "Test"
        }, targetCount: 1);

        telemetry.RecordAlertAck(new AckResponsePayload
        {
            CommandId = "alert-fail",
            ClientId = "may-02",
            Hostname = "MAY-02",
            CommandType = "ALERT_READ",
            Success = false
        });

        object summary = Assert.Single(telemetry.GetAlertSummaries());
        Assert.Equal(0, (int)summary.GetType().GetProperty("AckCount")!.GetValue(summary)!);
    }

    [Fact]
    public void SubnetBroadcastHelper_AlwaysIncludesLoopbackAndGlobalBroadcast()
    {
        IReadOnlyList<IPAddress> addrs = SubnetBroadcastHelper.GetBroadcastAddresses();
        Assert.Contains(IPAddress.Loopback, addrs);
        Assert.Contains(IPAddress.Broadcast, addrs);
        Assert.False(string.IsNullOrWhiteSpace(SubnetBroadcastHelper.GetPrimaryLocalIpAddress()));
    }
}

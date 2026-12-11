using System.Text;
using System.Text.Json;
using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Server.Bridge;
using QuanLyPhongMay.Server.TcpServer;

namespace QuanLyPhongMay.Tests;

/// <summary>
/// P2d2/T1: <c>attempt</c> và <c>currentLocked</c> là trường **additive** trên wire. Test đi qua đúng
/// <see cref="PacketEnvelope"/> (JSON camelCase như sản phẩm), không tự dựng bộ options khác, và kiểm
/// cả hai chiều: JSON cũ đọc được với default, JSON mới giữ nguyên tên các trường cũ.
/// </summary>
public sealed class AckAttemptContractTests
{
    [Fact]
    public void Ack_LegacyJsonWithoutAttempt_ReadsZeroAndNullSnapshot()
    {
        // Payload do Agent/Server **cũ** sinh ra: không có attempt, không có currentLocked.
        const string legacy = """
        {"commandId":"cmd-cu","clientId":"may-01","hostname":"MAY-01","commandType":"LOCK","success":true,"detail":"da khoa","timestampUnixMs":1700000000000}
        """;

        var packet = new PacketEnvelope(PacketType.Ack, Encoding.UTF8.GetBytes(legacy));
        AckResponsePayload? ack = packet.DeserializeJson<AckResponsePayload>();

        Assert.NotNull(ack);
        Assert.Equal("cmd-cu", ack.CommandId);
        Assert.Equal("may-01", ack.ClientId);
        Assert.True(ack.Success);
        Assert.Equal("da khoa", ack.Detail);
        Assert.Equal(0, ack.Attempt);
        Assert.Null(ack.CurrentLocked);
    }

    [Fact]
    public void CommandPayloads_LegacyJsonWithoutAttempt_ReadsZero()
    {
        const string legacyLock = """
        {"commandId":"lock-1","locked":true,"message":"khoa","failSafeUnlockSeconds":30}
        """;
        const string legacyShutdown = """
        {"commandId":"sd-1","action":"cancel","delaySeconds":15,"dryRun":true,"reason":"het ca"}
        """;
        const string legacyAlert = """
        {"alertId":"al-1","title":"T","message":"M","severity":"urgent","requireAck":true,"createdAtUnixMs":1700000000000}
        """;

        LockInputPayload? lockCmd = new PacketEnvelope(PacketType.CmdLockInput, Encoding.UTF8.GetBytes(legacyLock))
            .DeserializeJson<LockInputPayload>();
        ShutdownCommandPayload? shutdownCmd = new PacketEnvelope(PacketType.CmdShutdown, Encoding.UTF8.GetBytes(legacyShutdown))
            .DeserializeJson<ShutdownCommandPayload>();
        EmergencyAlertPayload? alertCmd = new PacketEnvelope(PacketType.CmdAlert, Encoding.UTF8.GetBytes(legacyAlert))
            .DeserializeJson<EmergencyAlertPayload>();

        Assert.NotNull(lockCmd);
        Assert.Equal("lock-1", lockCmd.CommandId);
        Assert.True(lockCmd.Locked);
        Assert.Equal(0, lockCmd.Attempt);

        Assert.NotNull(shutdownCmd);
        Assert.Equal("cancel", shutdownCmd.Action);
        Assert.Equal(0, shutdownCmd.Attempt);

        Assert.NotNull(alertCmd);
        Assert.Equal("al-1", alertCmd.AlertId);
        Assert.Equal(0, alertCmd.Attempt);
    }

    [Fact]
    public void Ack_WithAttemptAndSnapshot_RoundTripsAndKeepsLegacyFieldNames()
    {
        var ack = new AckResponsePayload
        {
            CommandId = "cmd-1",
            Attempt = 2,
            ClientId = "may-01",
            Hostname = "MAY-01",
            CommandType = "LOCK",
            Success = true,
            Detail = "da khoa",
            CurrentLocked = false
        };

        PacketEnvelope packet = PacketEnvelope.FromJson(PacketType.Ack, ack);
        using JsonDocument doc = JsonDocument.Parse(Encoding.UTF8.GetString(packet.Payload));

        Assert.Equal(2, doc.RootElement.GetProperty("attempt").GetInt32());
        Assert.False(doc.RootElement.GetProperty("currentLocked").GetBoolean());

        // Tên trường cũ phải giữ nguyên: Server/Agent cũ đọc theo đúng các tên này.
        foreach (string legacyField in new[] { "commandId", "clientId", "hostname", "commandType", "success", "detail", "timestampUnixMs" })
        {
            Assert.True(doc.RootElement.TryGetProperty(legacyField, out _), $"Thiếu trường cũ '{legacyField}'");
        }

        AckResponsePayload? back = packet.DeserializeJson<AckResponsePayload>();
        Assert.NotNull(back);
        Assert.Equal(2, back.Attempt);
        Assert.False(back.CurrentLocked);
        Assert.Equal("cmd-1", back.CommandId);
    }

    [Fact]
    public void Ack_WithoutSnapshot_SerializesNullAndReadsBackNull()
    {
        // Lệnh không liên quan tới khóa: currentLocked phải là null, không được thành false.
        PacketEnvelope packet = PacketEnvelope.FromJson(PacketType.Ack, new AckResponsePayload
        {
            CommandId = "al-1",
            CommandType = "ALERT_READ",
            Attempt = 1
        });

        AckResponsePayload? back = packet.DeserializeJson<AckResponsePayload>();
        Assert.NotNull(back);
        Assert.Equal(1, back.Attempt);
        Assert.Null(back.CurrentLocked);
    }

    [Fact]
    public void Overview_CommandResultProjection_ExposesAttempt()
    {
        var result = new PendingCommandResult(
            "cmd-1",
            "may-01",
            PendingCommandResultKind.Acknowledged,
            "LOCK",
            "da khoa",
            new[] { "LOCK" },
            DateTimeOffset.UnixEpoch,
            attempt: 3);

        // ASP.NET serialize anonymous object của endpoint bằng camelCase; ở đây kiểm đúng hình dạng đó.
        string json = JsonSerializer.Serialize(
            ServerApiEndpoints.ToCommandResultDto(result),
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        using JsonDocument doc = JsonDocument.Parse(json);

        Assert.Equal(3, doc.RootElement.GetProperty("attempt").GetInt32());
        Assert.Equal("cmd-1", doc.RootElement.GetProperty("commandId").GetString());
        Assert.Equal("Acknowledged", doc.RootElement.GetProperty("kind").GetString());
        Assert.Equal("LOCK", doc.RootElement.GetProperty("observedAckTypes")[0].GetString());
    }
}

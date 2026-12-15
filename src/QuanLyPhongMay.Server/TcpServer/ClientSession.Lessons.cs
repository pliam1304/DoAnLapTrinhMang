using System.Text.Json;
using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Server.State;

namespace QuanLyPhongMay.Server.TcpServer;

public sealed partial class ClientSession
{
    internal LessonStore? Lessons { get; init; }
    internal StationDiagnostics? Diagnostics { get; private set; }
    private readonly LessonTransfer _upload = new();
    private bool _supportsLessons;

    private async Task HandleLessonAsync(PacketEnvelope packet, CancellationToken ct)
    {
        var store = Lessons!;
        var client = ClientId!;
        string? message = null;
        try
        {
            if (packet.Type == PacketType.LessonChunk)
            {
                var now = DateTimeOffset.UtcNow;
                if (packet.Payload.Length > 100_000) throw new InvalidDataException();
                var part = packet.DeserializeJson<LessonChunk>() ?? throw new InvalidDataException();
                var data = _upload.Append(part, packet.FirstPayloadAt ?? now);
                if (data is null) return;
                store.Submit(part.AssignmentId, client, part.RequestId, part.Name, data, _upload.Started, now);
                message = "Máy chủ đã ghi nhận lượt nộp.";
            }
            else
            {
                if (packet.Payload.Length > 2048) throw new InvalidDataException();
                var request = packet.DeserializeJson<LessonRequest>() ?? throw new InvalidDataException();
                switch (request.Action)
                {
                    case "poll":
                        if (request.Diagnostics is { Version.Length: <= 64 } status) Diagnostics = status;
                        break;
                    case "raise" or "cancel":
                        store.Help(request.Id, client, request.Action);
                        break;
                    case "received":
                        store.Received(request.Id, client);
                        message = "Đã lưu đề trong thư mục tệp đã nhận.";
                        break;
                    case "prompt":
                        if (!store.ViewFor(client).Assignments.Any(a => a.Id == request.Id))
                            throw new InvalidOperationException("Bài tập không còn mở.");
                        var prompt = store.Read(request.Id, null);
                        foreach (var frame in LessonChunk.Encode(request.Id, Guid.NewGuid(), prompt.Name, prompt.Data))
                            if (!await SendPacketAsync(frame, ct).ConfigureAwait(false))
                                throw new InvalidOperationException("Tải đề bị gián đoạn. Hãy thử lại.");
                        break;
                    default:
                        throw new InvalidDataException();
                }
            }
        }
        catch (InvalidOperationException ex) { message = ex.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            message = "Không xử lý được dữ liệu lớp học. Hãy kiểm tra tệp và thử lại.";
            _telemetry.AddLog("LESSON", $"{client}: {ex.GetType().Name}");
        }
        var view = store.ViewFor(client, message);
        await SendPacketAsync(PacketEnvelope.FromJson(PacketType.LessonView, view), ct).ConfigureAwait(false);
    }
}

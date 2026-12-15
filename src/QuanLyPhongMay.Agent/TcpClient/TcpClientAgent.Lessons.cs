using System.Security.Principal;
using QuanLyPhongMay.Agent.Control;
using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;

namespace QuanLyPhongMay.Agent.TcpClient;

public sealed partial class TcpClientAgent
{
    private volatile LessonView? _lesson;
    public LessonView? Lesson => _isConnected ? _lesson : null;

    internal async Task<bool> SubmitAssignmentAsync(Guid id, Guid request, string path, CancellationToken ct)
    {
        var connection = Volatile.Read(ref _activeConnection);
        if (connection is null || Lesson is null) return false;
        using var file = File.OpenRead(path);
        if (file.Length > ClassroomFile.MaxBytes) throw new IOException("Tệp vượt 5 MiB.");
        byte[] data = new byte[file.Length];
        await file.ReadExactlyAsync(data, ct);
        if (file.ReadByte() != -1) throw new IOException("Tệp đã thay đổi khi đọc.");
        foreach (var packet in LessonChunk.Encode(id, request, Path.GetFileName(path), data))
            if (!await TryWriteAsync(connection, packet.Type, packet.Payload, ct).ConfigureAwait(false)) return false;
        return true;
    }

    internal Task<bool> RequestAsync(LessonRequest request, CancellationToken ct)
    {
        var connection = Volatile.Read(ref _activeConnection);
        return connection is not null && Lesson is not null
            ? SendLessonRequestAsync(connection, request, ct) : Task.FromResult(false);
    }

    private Task<bool> SendLessonRequestAsync(TcpConnection connection, LessonRequest request, CancellationToken ct)
    {
        var packet = PacketEnvelope.FromJson(PacketType.LessonRequest, request);
        return TryWriteAsync(connection, packet.Type, packet.Payload, ct);
    }

    private static StationDiagnostics Diagnostics()
    {
        bool admin = false, folder = false;
        if (OperatingSystem.IsWindows())
        {
            using var identity = WindowsIdentity.GetCurrent();
            admin = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            try { folder = DriveMonitor.ResolveClassroomPath() is not null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return new(typeof(TcpClientAgent).Assembly.GetName().Version?.ToString() ?? "?",
            admin, Environment.UserInteractive, folder,
            Environment.UserInteractive && File.Exists(Path.Combine(Environment.SystemDirectory,
                "WindowsPowerShell", "v1.0", "powershell.exe")));
    }

    private async Task PollLessonsAsync(TcpConnection connection, CancellationToken ct)
    {
        // Do not wait for a disconnected SMB drive in the receive loop.
        var diagnostics = Task.Run(Diagnostics, ct);
        for (int tick = 0; !ct.IsCancellationRequested; tick++)
        {
            var status = diagnostics.IsCompletedSuccessfully ? diagnostics.Result : null;
            if (tick % 10 == 9 && diagnostics.IsCompleted) diagnostics = Task.Run(Diagnostics, ct);
            await SendLessonRequestAsync(connection, new("poll", Diagnostics: status), ct).ConfigureAwait(false);
            await Task.Delay(3000, ct).ConfigureAwait(false);
        }
    }

    private async Task ReceivePromptAsync(TcpConnection connection, LessonTransfer transfer,
        PacketEnvelope packet, CancellationToken ct)
    {
        var chunk = packet.DeserializeJson<LessonChunk>() ?? throw new InvalidDataException();
        var data = transfer.Append(chunk, DateTimeOffset.UtcNow);
        if (data is null) return;
        try
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "QuanLyPhongMay", "ReceivedFiles");
            await ClassroomFile.SaveAsync(folder, chunk.Name, data, ct).ConfigureAwait(false);
            await SendLessonRequestAsync(connection, new("received", chunk.AssignmentId), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (_lesson is { } current) _lesson = current with { Message = "Không lưu được đề. Kiểm tra quyền ghi và dung lượng." };
        }
    }
}

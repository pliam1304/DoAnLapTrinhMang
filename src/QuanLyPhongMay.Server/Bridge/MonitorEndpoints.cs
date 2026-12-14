using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Server.State;
using QuanLyPhongMay.Server.TcpServer;

namespace QuanLyPhongMay.Server.Bridge;

internal static class MonitorEndpoints
{
    internal static string? SharedFolder(string clientId)
    {
        var root = Environment.GetEnvironmentVariable("PHONGMAY_CLASSROOM_SHARE_ROOT");
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root) ||
            !ClassroomFile.IsSafeName(clientId)) return null;
        string folder = Path.Combine(root, clientId);
        return Directory.Exists(folder) && new DirectoryInfo(folder).LinkTarget is null ? folder : null;
    }

    internal sealed record Request(string Mode);

    internal static void MapMonitoring(this RouteGroupBuilder api, Func<ActiveSessionInfo?, bool> canControl)
    {
        var group = api.MapGroup("/monitor/{clientId}").AddEndpointFilter((ctx, next) =>
        {
            ctx.HttpContext.Response.Headers.CacheControl = "no-store";
            return canControl(ctx.HttpContext.Items["QuanLyPhongMaySession"] as ActiveSessionInfo)
                ? next(ctx)
                : ValueTask.FromResult<object?>(Results.StatusCode(403));
        });

        group.MapPost("", async (string clientId, Request request, TcpControlServer tcp) =>
        {
            if (request.Mode is not ("off" or "live" or "history" or "files"))
                return Results.BadRequest(new { message = "Chế độ không hợp lệ." });
            if (!tcp.TryGetCurrentSession(clientId, out var session) || session?.Journal is not { } journal)
                return Results.Conflict(new { message = "Cần Agent Windows hỗ trợ giám sát đang kết nối mTLS." });
            bool sent = await journal.ChangeAsync(request.Mode, command =>
                session.SendPacketAsync(PacketEnvelope.FromJson(PacketType.MonitorCommand, command)));
            return sent ? Results.Ok(new { mode = request.Mode, message = "Đã gửi yêu cầu tới máy trạm." })
                : Results.Conflict(new { message = "Kết nối máy trạm đã ngắt." });
        });
        group.MapGet("", (string clientId, TcpControlServer tcp) =>
        {
            var journal = tcp.TryGetCurrentSession(clientId, out var session) ? session?.Journal : null;
            var snapshot = journal?.Snapshot();
            return Results.Ok(new { mode = snapshot?.Mode ?? "off", events = snapshot?.Events ?? [],
                canMonitor = journal is not null, hasLog = File.Exists(MonitorJournal.LogPath(clientId)),
                shareConfigured = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PHONGMAY_CLASSROOM_SHARE_ROOT")) });
        });
        group.MapGet("/file", (string clientId, string name, TcpControlServer tcp) =>
        {
            if (!ClassroomFile.IsSafeName(name) || !tcp.TryGetCurrentSession(clientId, out var session) ||
                session?.Journal is not { } journal ||
                !journal.Snapshot().Events.Any(e => e.Kind == "file" && e.Name == name) ||
                SharedFolder(clientId) is not { } folder) return Results.NotFound();
            var file = new FileInfo(Path.Combine(folder, name));
            if (!file.Exists || file.LinkTarget is not null ||
                file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return Results.NotFound();
            return Results.File(file.FullName, "application/octet-stream", name);
        });
        group.MapGet("/download", (string clientId) =>
        {
            string path = MonitorJournal.LogPath(clientId);
            if (!File.Exists(path)) return Results.NotFound();
            var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Results.File(stream, "application/x-ndjson", "monitor.jsonl");
        });
    }
}

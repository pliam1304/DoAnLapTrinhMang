using System.IO.Compression;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Server.State;
using QuanLyPhongMay.Server.TcpServer;

namespace QuanLyPhongMay.Server.Bridge;

internal static class LessonEndpoints
{
    internal sealed record Request(Guid LessonId, Guid AssignmentId, string? Title, DateTimeOffset Deadline,
        string? ClientId, int Minutes, string? Name, byte[]? Data);

    internal static void MapLessons(this RouteGroupBuilder api, Func<ActiveSessionInfo?, bool> canControl)
    {
        bool Teacher(HttpContext ctx) => canControl(ctx.Items["QuanLyPhongMaySession"] as ActiveSessionInfo);
        var group = api.MapGroup("/lessons").AddEndpointFilter(async (context, next) =>
        {
            var ctx = context.HttpContext;
            ctx.Response.Headers.CacheControl = "no-store";
            try { return await next(context); }
            catch (InvalidOperationException ex) { return Results.BadRequest(new { message = ex.Message }); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Results.Json(new { message = "Không đọc hoặc ghi được dữ liệu lớp học." }, statusCode: 500);
            }
        });

        group.MapGet("", (HttpContext ctx, TcpControlServer tcp, WorkstationRegistry registry) =>
        {
            bool teacher = Teacher(ctx);
            var lessons = tcp.Lessons.List();
            if (!teacher)
                lessons = lessons.Select(l => l with
                {
                    Help = [],
                    Assignments = l.Assignments.Select(a => a with
                    {
                        PromptName = null,
                        Progress = a.Progress.Select(p => p with { FileName = null }).ToArray()
                    }).ToArray()
                }).ToArray();
            var machines = registry.GetAllSorted().Where(w => !w.IsSimulated).Select(w => new
            {
                w.ClientId, w.Hostname, online = w.IsTcpConnected,
                diagnostics = teacher && tcp.TryGetCurrentSession(w.ClientId, out var session) ? session?.Diagnostics : null
            });
            return Results.Ok(new { lessons, machines });
        });

        var controls = group.MapGroup("").AddEndpointFilter((ctx, next) => Teacher(ctx.HttpContext)
            ? next(ctx) : ValueTask.FromResult<object?>(Results.StatusCode(403)));

        controls.MapPost("/{action}", (string action, Request req, TcpControlServer tcp) =>
        {
            var store = tcp.Lessons;
            string Client() => ClassroomFile.IsSafeName(req.ClientId) ? req.ClientId!
                : throw new InvalidOperationException("Cần chọn máy trạm.");
            switch (action)
            {
                case "create": store.Create(req.Title ?? ""); break;
                case "assign": store.Assign(req.LessonId, req.Title ?? "", req.Deadline, req.Name, req.Data); break;
                case "close": store.Close(req.LessonId); break;
                case "delete": store.Delete(req.LessonId); break;
                case "extend": store.Extend(req.AssignmentId, req.ClientId is null ? null : Client(), req.Minutes); break;
                case "reopen": store.Reopen(req.AssignmentId, Client()); break;
                case "remove": store.DeleteSubmission(req.AssignmentId, Client()); break;
                case "accept" or "complete": store.Help(req.LessonId, Client(), action); break;
                default: return Results.NotFound();
            }
            return Results.Ok(new { message = "Đã cập nhật lớp học." });
        });

        controls.MapGet("/{assignmentId:guid}/file", (Guid assignmentId, string? clientId, TcpControlServer tcp) =>
        {
            var file = tcp.Lessons.Read(assignmentId, clientId);
            return Results.File(file.Data, "application/octet-stream", file.Name);
        });
        controls.MapGet("/{assignmentId:guid}/zip", (Guid assignmentId, TcpControlServer tcp) =>
        {
            var assignment = tcp.Lessons.List().SelectMany(l => l.Assignments).FirstOrDefault(a => a.Id == assignmentId)
                ?? throw new InvalidOperationException("Không tìm thấy bài tập.");
            var output = new MemoryStream();
            using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
            {
                foreach (var p in assignment.Progress.Where(p => p.FileName is not null))
                {
                    var file = tcp.Lessons.Read(assignmentId, p.ClientId);
                    string label = new(p.ClientId.Take(32).Select(c => char.IsAsciiLetterOrDigit(c) || c == '-' ? c : '_').ToArray());
                    using var entry = zip.CreateEntry($"{label}_{file.Name}", CompressionLevel.Fastest).Open();
                    entry.Write(file.Data);
                }
            }
            output.Position = 0;
            return Results.File(output, "application/zip", $"BaiNop-{assignmentId:N}.zip");
        });
    }
}

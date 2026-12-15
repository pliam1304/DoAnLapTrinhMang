using Microsoft.AspNetCore.Http.Features;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Server.State;
using QuanLyPhongMay.Server.TcpServer;

namespace QuanLyPhongMay.Server.Bridge;

internal static class ClassroomFileEndpoints
{
    private static readonly SemaphoreSlim BroadcastSlot = new(1, 1);

    internal static void MapClassroomFileEndpoints(
        this RouteGroupBuilder api, Func<ActiveSessionInfo?, bool> canControl)
    {
        var files = api.MapGroup("/files").AddEndpointFilter((context, next) =>
            canControl(context.HttpContext.Items["QuanLyPhongMaySession"] as ActiveSessionInfo)
                ? next(context)
                : ValueTask.FromResult<object?>(Results.StatusCode(StatusCodes.Status403Forbidden)));

        files.MapPost("/broadcast", BroadcastAsync);
        files.MapPost("/broadcast/{destination}", BroadcastAsync);
        files.MapGet("/submissions", (HttpContext ctx) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Ok(ClassroomFileInbox.List()
                .OrderByDescending(file => file.LastWriteTimeUtc).Select(file => new
                {
                    id = file.Name[..32],
                    name = file.Name[33..],
                    receivedAtUtc = file.LastWriteTimeUtc
                }));
        });
        files.MapGet("/submissions/{id:guid}", (Guid id, HttpContext ctx) =>
        {
            FileInfo? file = ClassroomFileInbox.Find(id);
            ctx.Response.Headers.CacheControl = "no-store";
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            return file is null ? Results.NotFound()
                : Results.File(file.FullName, "application/octet-stream", file.Name[33..]);
        });
    }

    private static async Task<IResult> BroadcastAsync(HttpContext ctx, TcpControlServer server)
    {
        if (!string.Equals(ctx.Request.ContentType, "application/octet-stream", StringComparison.OrdinalIgnoreCase) ||
            !ctx.Request.Headers.TryGetValue("X-Classroom-Filename", out var names) || names.Count != 1)
        {
            return Results.BadRequest(new { message = "Yêu cầu gửi tệp không hợp lệ." });
        }

        FileDestination? destination = (ctx.Request.RouteValues["destination"] as string) switch
        {
            null or "inbox" => FileDestination.Inbox,
            "z" => FileDestination.ZRoot,
            "classroom" => FileDestination.Classroom,
            _ => null
        };
        if (destination is null) return Results.BadRequest(new { message = "Nơi lưu không hợp lệ." });

        string name = Uri.UnescapeDataString(names.ToString());
        if (!ClassroomFile.IsSafeName(name))
        {
            return Results.BadRequest(new { message = "Tên tệp không hợp lệ." });
        }

        if (ctx.Request.ContentLength is not long size || size > ClassroomFile.MaxBytes)
        {
            return Results.Json(new { message = "Tệp phải có kích thước xác định và tối đa 5 MiB." },
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        if (!BroadcastSlot.Wait(0))
        {
            return Results.Conflict(new { message = "Máy chủ đang gửi một tệp khác." });
        }

        try
        {
            var limit = ctx.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (limit is { IsReadOnly: false })
            {
                limit.MaxRequestBodySize = ClassroomFile.MaxBytes;
            }

            byte[] data = new byte[size];
            await ctx.Request.Body.ReadExactlyAsync(data, ctx.RequestAborted);
            var results = await server.BroadcastClassroomFileAsync(ClassroomFile.Encode(name, data),
                destination.Value, ctx.RequestAborted);
            int saved = results.Count(x => x.Saved);
            int sent = saved + results.Count(x => x.Legacy);
            string message = results.Length == 0 ? "Chưa có máy Windows hỗ trợ nhận tệp."
                : $"{saved}/{results.Length} máy xác nhận đã lưu.";
            return Results.Ok(new { sent, saved, message, results });
        }
        catch (EndOfStreamException)
        {
            return Results.BadRequest(new { message = "Yêu cầu chưa gửi đủ dữ liệu tệp." });
        }
        finally
        {
            BroadcastSlot.Release();
        }
    }
}

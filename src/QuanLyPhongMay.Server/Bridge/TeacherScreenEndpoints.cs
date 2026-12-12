using System.Net.WebSockets;
using System.Text;
using QuanLyPhongMay.Common.Protocol;
using QuanLyPhongMay.Server.State;
using QuanLyPhongMay.Server.TcpServer;

namespace QuanLyPhongMay.Server.Bridge;

internal static class TeacherScreenEndpoints
{
    internal static void MapTeacherScreen(this WebApplication app)
    {
        var broadcastGate = new SemaphoreSlim(1, 1);
        app.MapMethods("/api/teacher-screen", ["GET", "CONNECT"], async (HttpContext ctx, AccountManager accounts, TcpControlServer tcp) =>
        {
            ActiveSessionInfo? publisher = ServerApiEndpoints.ResolveCallerSession(ctx, accounts);
            if (publisher?.Role != "Host")
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            string expectedOrigin = $"{ctx.Request.Scheme}://{ctx.Request.Host}";
            if (!ctx.WebSockets.IsWebSocketRequest || ctx.Request.Headers.Origin != expectedOrigin)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            if (!broadcastGate.Wait(0))
            {
                ctx.Response.StatusCode = StatusCodes.Status409Conflict;
                return;
            }

            bool sentFrames = false;
            try
            {
                using WebSocket socket = await ctx.WebSockets.AcceptWebSocketAsync();
                var buffer = new byte[ProtocolConstants.MaxTeacherScreenBytes];
                while (socket.State == WebSocketState.Open)
                {
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
                    deadline.CancelAfter(TimeSpan.FromSeconds(10));
                    int count = 0;
                    WebSocketReceiveResult message;
                    do
                    {
                        message = await socket.ReceiveAsync(new ArraySegment<byte>(buffer, count, buffer.Length - count), deadline.Token);
                        if (message.MessageType == WebSocketMessageType.Close)
                        {
                            await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", deadline.Token);
                            return;
                        }
                        count += message.Count;
                    } while (!message.EndOfMessage && count < buffer.Length);

                    if (message.MessageType != WebSocketMessageType.Binary || !message.EndOfMessage
                        || !IsJpeg(buffer.AsSpan(0, count))
                        || ServerApiEndpoints.ResolveCallerSession(ctx, accounts)?.SessionId != publisher.SessionId)
                    {
                        return;
                    }

                    sentFrames = true;
                    int recipients = await tcp.SendTeacherScreenAsync(buffer[..count]);
                    byte[] ack = Encoding.UTF8.GetBytes(recipients.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    await socket.SendAsync(ack, WebSocketMessageType.Text, true, deadline.Token);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
            {
                // Mất kết nối với trình duyệt cũng kết thúc phiên chiếu.
            }
            finally
            {
                try
                {
                    if (sentFrames)
                    {
                        await tcp.SendTeacherScreenAsync([]);
                    }
                }
                finally
                {
                    broadcastGate.Release();
                }
            }
        });
    }

    private static bool IsJpeg(ReadOnlySpan<byte> frame) =>
        frame.Length >= 4 && frame[0] == 0xff && frame[1] == 0xd8 && frame[^2] == 0xff && frame[^1] == 0xd9;
}

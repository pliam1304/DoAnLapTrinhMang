using QuanLyPhongMay.Common.Protocol;

namespace QuanLyPhongMay.Server.TcpServer;

internal sealed record DeliveryStatus(string Client, string Message, bool Saved = false, bool Legacy = false);

public sealed partial class ClientSession
{
    internal bool SupportsFileDestinations { get; private set; }
    private sealed record PendingFile(Guid Id, TaskCompletionSource<FileSaveResult> Completion);
    private volatile PendingFile? _pendingFile;

    private void CompleteFileDelivery(byte[] payload)
    {
        var pending = _pendingFile;
        if (pending == null || payload.Length != 17 || new Guid(payload.AsSpan(0, 16)) != pending.Id) return;
        var result = (FileSaveResult)payload[16];
        if (Enum.IsDefined(result)) pending.Completion.TrySetResult(result);
    }

    internal async Task<DeliveryStatus> DeliverFileAsync(Guid id, PacketEnvelope packet, CancellationToken ct)
    {
        string client = ClientId ?? RemoteIp;
        var pending = new PendingFile(id, new(TaskCreationOptions.RunContinuationsAsynchronously));
        if (Interlocked.CompareExchange(ref _pendingFile, pending, null) != null) return new(client, "Máy đang nhận tệp khác");
        try
        {
            if (!await SendPacketAsync(packet, ct).ConfigureAwait(false)) return new(client, "Gửi thất bại");
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime);
            var result = await pending.Completion.Task.WaitAsync(TimeSpan.FromSeconds(12), stop.Token).ConfigureAwait(false);
            return new(client, result switch
            {
                FileSaveResult.Saved => "Đã lưu",
                FileSaveResult.Unavailable => "Không tìm thấy ổ hoặc thư mục trong phiên Agent",
                FileSaveResult.Denied => "Không có quyền ghi",
                FileSaveResult.Busy => "Máy đang lưu tệp khác",
                _ => "Không ghi được tệp"
            }, result == FileSaveResult.Saved);
        }
        catch (TimeoutException) { return new(client, "Chưa nhận xác nhận lưu sau 12 giây"); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new(client, "Mất kết nối trước khi xác nhận"); }
        finally { _pendingFile = null; }
    }
}

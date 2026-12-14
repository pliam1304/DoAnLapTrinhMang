using System.Threading.Channels;
using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;

namespace QuanLyPhongMay.Agent.Control;

internal sealed class MonitorRelay : IAsyncDisposable
{
    private readonly Channel<MonitorReport> _queue = Channel.CreateBounded<MonitorReport>(128);
    private readonly Task _sender;
    private IDisposable? _monitor;
    private Guid _id;

    internal MonitorRelay(Func<PacketEnvelope, Task<bool>> send)
    {
        _sender = SendAsync(send);
    }

    private async Task SendAsync(Func<PacketEnvelope, Task<bool>> send)
    {
        try
        {
            await foreach (var report in _queue.Reader.ReadAllAsync())
                if (!await send(PacketEnvelope.FromJson(PacketType.MonitorReport, report))) break;
        }
        catch (OperationCanceledException) { }
    }

    internal void Configure(MonitorCommand command)
    {
        if (command.Mode is not ("live" or "history" or "files" or "off")) return;
        _monitor?.Dispose();
        _monitor = null;
        if (_id != Guid.Empty)
            _queue.Writer.TryWrite(new MonitorReport(_id, new("status", "stopped", DateTimeOffset.UtcNow)));
        _id = command.Id;
        if (command.Mode == "off") return;

        void Emit(MonitorEvent item)
        {
            if (!_queue.Writer.TryWrite(new MonitorReport(command.Id, item)))
                Console.WriteLine("[Monitor] Hàng đợi đầy, bỏ qua sự kiện.");
        }

        if (command.Mode == "files")
        {
            var drive = new DriveMonitor(Emit);
            _monitor = drive;
            drive.Configure(command.Mode);
        }
        else
        {
            var activity = new ClassroomMonitor(Emit);
            _monitor = activity;
            activity.Configure(command.Mode);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _monitor?.Dispose();
        _queue.Writer.TryComplete();
        await _sender;
    }
}

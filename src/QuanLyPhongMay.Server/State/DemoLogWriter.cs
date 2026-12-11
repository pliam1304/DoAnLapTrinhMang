using System.Threading.Channels;

namespace QuanLyPhongMay.Server.State;

/// <summary>Opt-in teaching logs. Bounded queue and rotation keep logging off socket I/O paths.</summary>
public sealed class DemoLogWriter : BackgroundService
{
    private readonly string _directory;
    private readonly Channel<(string Group, string Line)> _queue = Channel.CreateBounded<(string, string)>(
        new BoundedChannelOptions(2048) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
    private long _dropped;
    public static readonly string[] Groups = ["startup", "discovery", "connection", "heartbeat", "commands", "stream", "auth"];

    public DemoLogWriter(string directory) => _directory = Path.GetFullPath(directory);

    public void Write(string category, string message)
    {
        string group = category switch
        {
            "STARTUP" => "startup", "UDP" => "discovery", "TCP" or "TLS" => "connection",
            "HEARTBEAT" => "heartbeat", "STREAM" => "stream", "AUTH" => "auth", _ => "commands"
        };
        // Peer-provided text cannot inject fake lines or terminal escape sequences.
        string clean = new(message.Take(1200).Select(c => char.IsControl(c) ? ' ' : c).ToArray());
        string line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} pid={Environment.ProcessId} [{category}] {clean}";
        if (!_queue.Writer.TryWrite((group, line))) Interlocked.Increment(ref _dropped);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            Directory.CreateDirectory(_directory);
            foreach (string group in Groups) File.AppendAllText(Path.Combine(_directory, group + ".log"), "");
            await foreach (var entry in _queue.Reader.ReadAllAsync())
            {
                long dropped = Interlocked.Exchange(ref _dropped, 0);
                if (dropped > 0) Append("startup", $"{DateTimeOffset.Now:O} dropped={dropped} (log queue full)");
                Append(entry.Group, entry.Line);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Demo logging disabled: {ex.GetType().Name}; check log directory permissions/disk.");
            _queue.Writer.TryComplete();
        }
    }

    private void Append(string group, string line)
    {
        string path = Path.Combine(_directory, group + ".log");
        if (File.Exists(path) && new FileInfo(path).Length >= 2 * 1024 * 1024)
        {
            if (File.Exists(path + ".1")) File.Move(path + ".1", path + ".2", true);
            File.Move(path, path + ".1", true);
        }
        File.AppendAllText(path, line + Environment.NewLine);
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        _queue.Writer.TryComplete();
        return base.StopAsync(cancellationToken);
    }
}

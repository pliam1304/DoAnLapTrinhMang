using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using QuanLyPhongMay.Common.Models;

namespace QuanLyPhongMay.Server.State;

internal sealed class MonitorJournal(string clientId, string? testPath = null)
{
    private readonly string _path = testPath ?? LogPath(clientId);
    private readonly Dictionary<(string Kind, string Name), MonitorEvent> _open = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Queue<MonitorEvent> _events = new();
    private readonly SemaphoreSlim _commands = new(1);
    private MonitorCommand _current = new("off", Guid.Empty);
    private string _mode = "off";

    internal static string LogPath(string id)
    {
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id.ToUpperInvariant())));
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "QuanLyPhongMay", "Monitoring", key + ".jsonl");
    }

    internal (string Mode, MonitorEvent[] Events) Snapshot()
    {
        lock (_events) return (_mode, _events.Reverse().ToArray());
    }

    internal async Task<bool> ChangeAsync(string mode, Func<MonitorCommand, Task<bool>> send)
    {
        await _commands.WaitAsync();
        try
        {
            var command = new MonitorCommand(mode, Guid.NewGuid());
            lock (_events)
            {
                if (_mode == mode) return true;
                Finish();
                _current = command;
                _mode = mode;
            }
            if (await send(command)) return true;
            lock (_events)
            {
                _mode = "off";
                _current = new("off", Guid.Empty);
            }
            return false;
        }
        finally { _commands.Release(); }
    }

    internal void Accept(MonitorReport report)
    {
        if (report.Event is not { Kind.Length: > 0 and <= 32, Name.Length: > 0 and <= 512 } item ||
            item.Detail?.Length > 1024 || item.End < item.Start) return;
        lock (_events)
        {
            if (_mode == "off" || report.Id == Guid.Empty || report.Id != _current.Id) return;
            if (item.Kind != "status" && (_current.Mode == "files"
                ? item.Kind != "file"
                : item.Kind is not ("application" or "foreground" or "idle"))) return;
            if (item.Kind == "status" && item.Name is "stopped" or "unavailable" or "declined")
            {
                Finish(item);
                return;
            }
            if (item.Kind is "application" or "foreground" or "idle")
            {
                var key = (item.Kind, item.Name);
                if (item.End.HasValue) _open.Remove(key);
                else if (_open.Count < 256) _open[key] = item;
            }
            Write(item);
        }
    }

    internal void Finish(MonitorEvent? terminal = null)
    {
        lock (_events)
        {
            if (_mode == "off") return;
            var end = terminal ?? new MonitorEvent("status", "stopped", DateTimeOffset.UtcNow);
            foreach (var item in _open.Values)
                Write(item with { End = end.Start < item.Start ? item.Start : end.Start });
            _open.Clear();
            Write(end);
            _mode = "off";
        }
    }

    private void Write(MonitorEvent item)
    {
        Add(item);
        try
        {
            string path = _path;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var file = new FileInfo(path);
            if (file.Exists && file.Length >= 8 * 1024 * 1024)
                File.Move(path, path + ".previous", true);
            File.AppendAllText(path, JsonSerializer.Serialize(new { _current.Id, _current.Mode, Event = item }, Json) + "\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Add(new("status", "log-error", DateTimeOffset.UtcNow));
        }
    }

    private void Add(MonitorEvent item)
    {
        if (_events.Count == 100) _events.Dequeue();
        _events.Enqueue(item);
    }
}

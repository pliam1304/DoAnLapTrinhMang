using QuanLyPhongMay.Common.Models;
using QuanLyPhongMay.Common.Protocol;

namespace QuanLyPhongMay.Agent.Control;

internal sealed class DriveMonitor : IDisposable
{
    private const int MaxPendingFiles = 128;
    private static readonly TimeSpan ReportInterval = TimeSpan.FromMilliseconds(250);

    private readonly Action<MonitorEvent> _emit;
    private readonly Func<string?> _resolvePath;
    private readonly object _gate = new();
    private readonly Dictionary<string, MonitorEvent> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Timer _timer;
    private FileSystemWatcher? _watcher;
    private bool _requested;
    private bool _starting;
    private bool _disposed;
    private bool _dropped;
    private int _generation;

    public DriveMonitor(Action<MonitorEvent> emit) : this(emit, ResolveClassroomPath)
    {
    }

    internal DriveMonitor(Action<MonitorEvent> emit, Func<string?> resolvePath)
    {
        _emit = emit;
        _resolvePath = resolvePath;
        _timer = new Timer(_ => Flush());
    }

    public void Configure(string mode)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (mode == "files")
            {
                _requested = true;
                if (_watcher is null && !_starting)
                {
                    Start();
                }
            }
            else if (_requested)
            {
                _requested = false;
                _generation++;
                StopWatcher();
                EmitStatus("stopped");
            }
        }
    }

    private void Start()
    {
        int generation = _generation;
        _starting = true;
        // Resolving a disconnected SMB share can block in Windows. Keep it off the TCP reader.
        _ = Task.Run(() => OpenWatcher(generation));
    }

    private void OpenWatcher(int generation)
    {
        FileSystemWatcher? watcher = null;
        string? reason = null;
        try
        {
            string? path = _resolvePath();
            if (path is not null)
            {
                var candidate = new FileSystemWatcher(path)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                watcher = candidate;
                candidate.Created += (_, args) => Record(candidate, args, "created");
                candidate.Changed += (_, args) => Record(candidate, args, "changed");
                candidate.Deleted += (_, args) => Record(candidate, args, "deleted");
                candidate.Renamed += (_, args) => Record(candidate, args, "renamed");
                candidate.Error += (_, args) => WatcherError(candidate, args.GetException());
                candidate.EnableRaisingEvents = true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            reason = ex switch
            {
                UnauthorizedAccessException => "Không có quyền đọc thư mục lớp học.",
                DirectoryNotFoundException or FileNotFoundException => "Không tìm thấy thư mục lớp học trên Z:.",
                _ => $"Không mở được thư mục lớp học ({ex.GetType().Name})."
            };
            watcher?.Dispose();
            watcher = null;
        }

        lock (_gate)
        {
            _starting = false;
            if (_disposed || !_requested || generation != _generation)
            {
                watcher?.Dispose();
                if (_requested && !_disposed)
                {
                    Start();
                }
                return;
            }

            _watcher = watcher;
            if (watcher is not null)
            {
                _timer.Change(ReportInterval, ReportInterval);
            }
            if (watcher is null)
                EmitStatus("unavailable", reason ?? "Kiểm tra PHONGMAY_CLASSROOM_Z_FOLDER và ổ mạng Z: trong phiên chạy Agent.");
            else
                EmitStatus("active");
        }
    }

    private void Record(FileSystemWatcher source, FileSystemEventArgs args, string change)
    {
        string? name = args.Name;
        if (name is null || !ClassroomFile.IsSafeName(name))
        {
            return;
        }

        lock (_gate)
        {
            if (!ReferenceEquals(source, _watcher))
            {
                return;
            }

            if (_pending.TryGetValue(name, out MonitorEvent? previous))
            {
                // Editors often emit Changed immediately after Created or Renamed.
                if (change != "changed" || previous.Detail == "changed")
                {
                    _pending[name] = previous with { Detail = change };
                }
            }
            else if (_pending.Count < MaxPendingFiles)
            {
                _pending[name] = new MonitorEvent("file", name, DateTimeOffset.UtcNow, Detail: change);
            }
            else
            {
                _dropped = true;
            }
        }
    }

    private void Flush()
    {
        lock (_gate)
        {
            foreach (MonitorEvent entry in _pending.Values)
            {
                _emit(entry);
            }
            _pending.Clear();

            if (_dropped)
            {
                EmitStatus("active", "Một số thay đổi tệp đã bị bỏ qua do lưu lượng cao.");
                _dropped = false;
            }
        }
    }

    private void WatcherError(FileSystemWatcher source, Exception error)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(source, _watcher))
            {
                return;
            }

            if (error is InternalBufferOverflowException)
            {
                _dropped = true;
                return;
            }

            StopWatcher();
            EmitStatus("unavailable");
        }
    }

    private void StopWatcher()
    {
        FileSystemWatcher? watcher = _watcher;
        _watcher = null;
        _timer.Change(Timeout.Infinite, Timeout.Infinite);
        _pending.Clear();
        _dropped = false;
        watcher?.Dispose();
    }

    private void EmitStatus(string state, string? detail = null) =>
        _emit(new MonitorEvent("status", state, DateTimeOffset.UtcNow, Detail: detail));

    internal static string? ResolveClassroomPath()
    {
        if (!OperatingSystem.IsWindows()
            || !TryGetFolderParts(Environment.GetEnvironmentVariable("PHONGMAY_CLASSROOM_Z_FOLDER"), out string[] parts))
        {
            return null;
        }

        string path = @"Z:\";
        if (new DriveInfo(path).DriveType != DriveType.Network)
        {
            return null;
        }

        // Watch only this directory. A configured ancestor must be a directory and cannot redirect the watch.
        foreach (string part in parts)
        {
            path = Path.Combine(path, part);
            const FileAttributes required = FileAttributes.Directory | FileAttributes.ReparsePoint;
            if ((File.GetAttributes(path) & required) != FileAttributes.Directory)
            {
                return null;
            }
        }
        return path;
    }

    internal static bool TryGetFolderParts(string? folder, out string[] parts)
    {
        parts = (folder ?? string.Empty).Split(['\\', '/']);
        return parts.Length <= 8 && parts.All(ClassroomFile.IsSafeName);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            StopWatcher();
            _timer.Dispose();
        }
    }
}

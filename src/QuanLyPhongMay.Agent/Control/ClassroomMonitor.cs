using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using QuanLyPhongMay.Common.Models;

namespace QuanLyPhongMay.Agent.Control;

/// <summary>Collects app names and coarse activity state only while a local student has opted in.</summary>
internal sealed class ClassroomMonitor(Action<MonitorEvent> emit) : IDisposable
{
    private const string ConsentScript = """
        $ErrorActionPreference = 'Stop'
        Add-Type -AssemblyName System.Windows.Forms, System.Drawing
        $form = New-Object System.Windows.Forms.Form
        $form.Text = 'Quan Ly Phong May'
        $form.ClientSize = New-Object System.Drawing.Size(480, 155)
        $form.StartPosition = 'CenterScreen'
        $form.TopMost = $true
        $form.FormBorderStyle = 'FixedDialog'
        $form.MaximizeBox = $false
        $form.MinimizeBox = $false

        $label = New-Object System.Windows.Forms.Label
        $label.SetBounds(16, 12, 448, 78)
        $label.Text = 'MONITOR_REQUEST'
        $form.Controls.Add($label)

        $allow = New-Object System.Windows.Forms.Button
        $allow.SetBounds(232, 105, 110, 32)
        $allow.Text = 'Cho phép'
        $form.Controls.Add($allow)

        $stop = New-Object System.Windows.Forms.Button
        $stop.SetBounds(350, 105, 110, 32)
        $stop.Text = 'Từ chối'
        $stop.Add_Click({ $form.Close() })
        $form.Controls.Add($stop)
        $form.CancelButton = $stop

        $allow.Add_Click({
            $allow.Enabled = $false
            $label.Text = 'MONITOR_NOTICE'
            $stop.Text = 'Dừng'
            [Console]::WriteLine('accepted')
        })

        $parentInput = [System.IO.StreamReader]::new([Console]::OpenStandardInput())
        $parentAlive = $parentInput.ReadLineAsync()
        $timer = New-Object System.Windows.Forms.Timer
        $timer.Interval = 500
        $timer.Add_Tick({ if ($parentAlive.IsCompleted) { $form.Close() } })
        try {
            $timer.Start()
            [void]$form.ShowDialog()
        } finally {
            $timer.Dispose()
            $form.Dispose()
        }
        """;

    private readonly object _gate = new();
    private string _mode = "off";
    private CancellationTokenSource? _refresh;
    private Task? _cancelRefresh;
    private Task? _worker;
    private bool _disposed;

    /// <summary>Queues a mode change without waiting on OS UI or network writes.</summary>
    internal void Configure(string mode)
    {
        mode = mode is "live" or "history" ? mode : "off";
        lock (_gate)
        {
            if (_disposed || _mode == mode) return;

            _mode = mode;
            // CancelAsync leaves process teardown off the TCP receive thread.
            if (_refresh is not null) _cancelRefresh ??= _refresh.CancelAsync();
            if (mode != "off" && _worker is null)
            {
                _worker = Task.Run(WatchAsync);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _mode = "off";
            if (_refresh is not null) _cancelRefresh ??= _refresh.CancelAsync();
        }
    }

    private async Task WatchAsync()
    {
        while (true)
        {
            string mode;
            CancellationTokenSource refresh;
            lock (_gate)
            {
                mode = _mode;
                if (mode == "off")
                {
                    _worker = null;
                    return;
                }
                _refresh = refresh = new CancellationTokenSource();
            }

            try
            {
                await MonitorAsync(mode, refresh.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidOperationException or Win32Exception)
            {
                if (!refresh.IsCancellationRequested) Status("unavailable");
            }

            Task? cancellation;
            bool finished;
            lock (_gate)
            {
                _refresh = null;
                cancellation = _cancelRefresh;
                _cancelRefresh = null;
                // Closing or declining the dialog suppresses polling until the server explicitly changes modes.
                finished = cancellation is null && mode == _mode;
                if (finished) _worker = null;
            }
            if (cancellation is not null) await cancellation.ConfigureAwait(false);
            refresh.Dispose();
            if (finished) return;
        }
    }

    private async Task MonitorAsync(string mode, CancellationToken stop)
    {
        if (!OperatingSystem.IsWindows() || !Environment.UserInteractive)
        {
            Status("unavailable");
            return;
        }

        bool isLive = mode == "live";
        string activity = isLive
            ? "tên ứng dụng đang được sử dụng và trạng thái hoạt động/chờ"
            : "tên ứng dụng có cửa sổ và thời điểm xuất hiện/kết thúc";
        string script = ConsentScript
            .Replace("MONITOR_REQUEST", $"Giảng viên yêu cầu theo dõi {activity}. Chọn Cho phép để bắt đầu. Bạn có thể dừng bất cứ lúc nào.", StringComparison.Ordinal)
            .Replace("MONITOR_NOTICE", $"Đang chia sẻ {activity} với giảng viên. Bấm Dừng để kết thúc.", StringComparison.Ordinal);

        var launch = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        foreach (string arg in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Sta", "-EncodedCommand",
            Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) })
        {
            launch.ArgumentList.Add(arg);
        }

        stop.ThrowIfCancellationRequested();
        using Process consent = Process.Start(launch) ?? throw new InvalidOperationException();
        string? foreground = null;
        string? idle = null;
        DateTimeOffset foregroundStart = default, idleStart = default;
        var apps = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        bool accepted = false;
        try
        {
            Status("awaiting-consent");
            using var consentTimeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
            consentTimeout.CancelAfter(TimeSpan.FromMinutes(1));
            accepted = await consent.StandardOutput.ReadLineAsync().WaitAsync(consentTimeout.Token)
                .ConfigureAwait(false) == "accepted";
            if (!accepted)
            {
                if (!stop.IsCancellationRequested)
                {
                    await consent.WaitForExitAsync(consentTimeout.Token).ConfigureAwait(false);
                    Status(consent.ExitCode == 0 ? "declined" : "unavailable");
                }
                return;
            }

            stop.ThrowIfCancellationRequested();
            Status("active");
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(isLive ? 1 : 2));
            int dialogPid = consent.Id;
            do
            {
                if (stop.IsCancellationRequested || consent.HasExited) break;

                DateTimeOffset now = DateTimeOffset.UtcNow;
                if (isLive)
                {
                    GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
                    string? currentApp = ProcessName(pid, dialogPid);
                    string? currentIdle = ReadIdleState();
                    if (stop.IsCancellationRequested || consent.HasExited) break;

                    Transition("foreground", currentApp, ref foreground, ref foregroundStart, now);
                    Transition("idle", currentIdle, ref idle, ref idleStart, now);
                }
                else
                {
                    HashSet<string> currentApps = VisibleApplications(dialogPid);
                    if (stop.IsCancellationRequested || consent.HasExited) break;

                    foreach (string name in apps.Keys.Where(name => !currentApps.Contains(name)).ToArray())
                    {
                        emit(new MonitorEvent("application", name, apps[name], now));
                        apps.Remove(name);
                    }
                    foreach (string name in currentApps)
                    {
                        if (apps.TryAdd(name, now)) emit(new MonitorEvent("application", name, now));
                    }
                }
            } while (await timer.WaitForNextTickAsync(stop).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            if (!stop.IsCancellationRequested) Status("declined");
        }
        finally
        {
            Close(consent);
            DateTimeOffset now = DateTimeOffset.UtcNow;
            Transition("foreground", null, ref foreground, ref foregroundStart, now);
            Transition("idle", null, ref idle, ref idleStart, now);
            foreach ((string name, DateTimeOffset start) in apps)
            {
                emit(new MonitorEvent("application", name, start, now));
            }
            if (accepted) Status("stopped");
        }
    }

    private void Status(string name) => emit(new MonitorEvent("status", name, DateTimeOffset.UtcNow));

    private void Transition(string kind, string? next, ref string? current, ref DateTimeOffset start, DateTimeOffset now)
    {
        if (StringComparer.OrdinalIgnoreCase.Equals(current, next)) return;
        if (current is not null) emit(new MonitorEvent(kind, current, start, now));
        current = next;
        start = now;
        if (next is not null) emit(new MonitorEvent(kind, next, now));
    }

    private static void Close(Process dialog)
    {
        try { if (!dialog.HasExited) dialog.Kill(); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
    }

    private static HashSet<string> VisibleApplications(int dialogPid)
    {
        var pids = new HashSet<uint>();
        IntPtr desktop = GetShellWindow();
        EnumWindows((hwnd, _) =>
        {
            // Owned popups are accounted for by their main window.
            if (hwnd != desktop && IsWindowVisible(hwnd) && GetWindow(hwnd, 4) == IntPtr.Zero &&
                (GetWindowLongW(hwnd, -20) & 0x80) == 0 &&
                (DwmGetWindowAttribute(hwnd, 14, out int cloaked, sizeof(int)) != 0 || cloaked == 0))
            {
                GetWindowThreadProcessId(hwnd, out uint pid);
                if (pid != 0) pids.Add(pid);
            }
            return pids.Count < 128;
        }, IntPtr.Zero);

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (uint pid in pids)
        {
            if (ProcessName(pid, dialogPid) is { } name) names.Add(name);
        }
        return names;
    }

    private static string? ProcessName(uint pid, int dialogPid)
    {
        if (pid == 0 || pid == dialogPid || pid == Environment.ProcessId) return null;

        try
        {
            using Process process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return null;
        }
    }

    private static string? ReadIdleState()
    {
        var state = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref state)) return null;

        uint elapsedMs = unchecked((uint)Environment.TickCount - state.Tick);
        return elapsedMs >= 60_000 ? "idle" : "active";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        internal uint Size;
        internal uint Tick;
    }

    private delegate bool EnumWindowCallback(IntPtr window, IntPtr param);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowCallback callback, IntPtr param);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr window, int index);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo info);
}

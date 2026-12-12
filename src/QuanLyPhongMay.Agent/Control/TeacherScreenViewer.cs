using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Channels;

namespace QuanLyPhongMay.Agent.Control;

internal sealed class TeacherScreenViewer : IAsyncDisposable
{
    // The script is fixed. Network bytes travel as JPEG data over standard input.
    private const string ViewerScript = """
        Add-Type -AssemblyName System.Windows.Forms, System.Drawing
        $form = New-Object System.Windows.Forms.Form
        $form.Text = 'Quan Ly Phong May - Man hinh giang vien'
        $form.ClientSize = New-Object System.Drawing.Size(960, 540)
        $form.StartPosition = 'CenterScreen'
        $form.TopMost = $true
        $picture = New-Object System.Windows.Forms.PictureBox
        $picture.Dock = 'Fill'
        $picture.BackColor = [System.Drawing.Color]::Black
        $picture.SizeMode = 'Zoom'
        $form.Controls.Add($picture)
        $inputReader = New-Object System.IO.StreamReader([Console]::OpenStandardInput())
        $timer = New-Object System.Windows.Forms.Timer
        $timer.Interval = 50
        $timer.Add_Tick({
            if (!$script:nextFrame.IsCompleted) { return }
            try {
                $frame = $script:nextFrame.GetAwaiter().GetResult()
                if (!$frame) { $form.Close(); return }
                $script:nextFrame = $inputReader.ReadLineAsync()
                $bytes = [Convert]::FromBase64String($frame)
                $stream = [System.IO.MemoryStream]::new($bytes)
                try {
                    $source = [System.Drawing.Image]::FromStream($stream)
                    try {
                        if ($source.Width -gt 960 -or $source.Height -gt 540) { return }
                        $next = [System.Drawing.Bitmap]::new($source)
                    } finally { $source.Dispose() }
                } finally { $stream.Dispose() }
                $previous = $picture.Image
                $picture.Image = $next
                if ($previous) { $previous.Dispose() }
            } catch { $form.Close() }
        })
        try {
            $script:nextFrame = $inputReader.ReadLineAsync()
            $timer.Start()
            [void]$form.ShowDialog()
        } finally {
            $timer.Dispose()
            if ($picture.Image) { $picture.Image.Dispose() }
            $form.Dispose()
        }
        """;

    private Channel<byte[]>? _frames;
    private CancellationTokenSource? _stop;
    private Task? _viewer;

    internal void Show(byte[] jpeg)
    {
        if (_frames is null)
        {
            var frames = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(1)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = true
            });
            var stop = new CancellationTokenSource();
            _frames = frames;
            _stop = stop;
            _viewer = Task.Run(() => RunViewerAsync(frames.Reader, stop.Token));
        }
        _frames.Writer.TryWrite(jpeg);
    }

    internal async ValueTask StopAsync()
    {
        if (_stop is null) return;
        _stop.Cancel();
        await _viewer!.ConfigureAwait(false);
        _stop.Dispose();
        _stop = null;
        _frames = null;
        _viewer = null;
    }

    public ValueTask DisposeAsync() => StopAsync();

    private static async Task RunViewerAsync(ChannelReader<byte[]> frames, CancellationToken stop)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop);
        lifetime.CancelAfter(TimeSpan.FromSeconds(15));
        var launch = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            UseShellExecute = false,
            RedirectStandardInput = true,
            CreateNoWindow = true
        };
        foreach (string argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Sta", "-Command", ViewerScript })
        {
            launch.ArgumentList.Add(argument);
        }

        try
        {
            stop.ThrowIfCancellationRequested();
            using Process process = Process.Start(launch)!;
            using var cancelViewer = lifetime.Token.Register(() =>
            {
                try { process.Kill(); }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
            });

            while (!process.HasExited)
            {
                byte[] jpeg = await frames.ReadAsync(lifetime.Token).ConfigureAwait(false);
                lifetime.CancelAfter(TimeSpan.FromSeconds(15));
                await process.StandardInput.WriteLineAsync(Convert.ToBase64String(jpeg).AsMemory(), lifetime.Token)
                    .ConfigureAwait(false);
                await process.StandardInput.FlushAsync(lifetime.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or Win32Exception)
        {
            if (ex is Win32Exception)
            {
                Console.WriteLine($"[Teacher Screen] Không thể mở cửa sổ trình chiếu: {ex.Message}");
            }
        }
    }
}

using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Threading.Channels;

namespace QuanLyPhongMay.Agent.Control;

internal sealed class TeacherScreenViewer : IAsyncDisposable
{
    // The script is fixed. Network bytes travel as JPEG data through a per-session local pipe, separate from PowerShell stdin.
    private const string ViewerScript = """
        $ErrorActionPreference = 'Stop'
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
        $pipe = [System.IO.Pipes.NamedPipeClientStream]::new('.', $env:PHONGMAY_VIEWER_PIPE, [System.IO.Pipes.PipeDirection]::In)
        $pipe.Connect(10000)
        $inputReader = [System.IO.StreamReader]::new($pipe)
        $form.Add_Shown({
            $form.Activate()
            [Console]::Error.WriteLine('Viewer opened')
        })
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
                if (!$previous) { [Console]::Error.WriteLine('First frame displayed') }
                if ($previous) { $previous.Dispose() }
            } catch {
                [Console]::Error.WriteLine($_.Exception.Message)
                $form.Close()
            }
        })
        try {
            $script:nextFrame = $inputReader.ReadLineAsync()
            $timer.Start()
            [void]$form.ShowDialog()
        } finally {
            $timer.Dispose()
            $inputReader.Dispose()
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
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (string argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Sta", "-Command", ViewerScript })
        {
            launch.ArgumentList.Add(argument);
        }

        try
        {
            stop.ThrowIfCancellationRequested();
            string name = $"PhongMay-{Guid.NewGuid():N}";
            using var pipe = new NamedPipeServerStream(name, PipeDirection.Out, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            launch.Environment["PHONGMAY_VIEWER_PIPE"] = name;
            using Process process = Process.Start(launch)!;
            using var cancelViewer = lifetime.Token.Register(() =>
            {
                try { process.Kill(); }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
            });

            process.ErrorDataReceived += (_, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data)) Console.Error.WriteLine($"[Teacher Screen] {e.Data}");
            };
            process.BeginErrorReadLine();
            Console.WriteLine("[Teacher Screen] Đã nhận ảnh, đang mở cửa sổ.");
            await pipe.WaitForConnectionAsync(lifetime.Token).ConfigureAwait(false);
            using var writer = new StreamWriter(pipe) { AutoFlush = true };
            while (!process.HasExited)
            {
                byte[] jpeg = await frames.ReadAsync(lifetime.Token).ConfigureAwait(false);
                lifetime.CancelAfter(TimeSpan.FromSeconds(15));
                await writer.WriteLineAsync(Convert.ToBase64String(jpeg).AsMemory(), lifetime.Token)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or Win32Exception)
        {
            if (!stop.IsCancellationRequested)
            {
                Console.WriteLine($"[Teacher Screen] Phiên chiếu bị gián đoạn, hãy dừng và chiếu lại: {ex.Message}");
            }
        }
    }
}

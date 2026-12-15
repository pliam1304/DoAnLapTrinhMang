using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace QuanLyPhongMay.Agent.Control;

public readonly record struct InputLockResult(bool Applied, string? FailureCode = null)
{
    public static InputLockResult Success => new(true);

    public static InputLockResult Unsupported(string code = "unsupported-real-input-lock") =>
        new(false, code);
}

public interface IInputLockAdapter
{
    InputLockResult SetLocked(bool locked);
}

/// <summary>Explicit simulator side effect; it never touches host input.</summary>
public sealed class SimulatedInputLockAdapter : IInputLockAdapter
{
    public InputLockResult SetLocked(bool locked) => InputLockResult.Success;
}

/// <summary>Real OS input hook is not implemented in this phase.</summary>
public sealed class UnsupportedInputLockAdapter : IInputLockAdapter
{
    public InputLockResult SetLocked(bool locked) => InputLockResult.Unsupported();
}

/// <summary>BlockInput must be released by the same thread that acquired it.</summary>
public sealed class WindowsInputLockAdapter : IInputLockAdapter
{
    private readonly BlockingCollection<(bool Locked, TaskCompletionSource<InputLockResult> Reply)> _requests = new();
    private readonly Thread _owner;

    public WindowsInputLockAdapter()
    {
        _owner = new Thread(Run) { IsBackground = true, Name = "PhongMay input lock owner" };
        _owner.Start();
    }

    public InputLockResult SetLocked(bool locked)
    {
        if (!OperatingSystem.IsWindows()) return InputLockResult.Unsupported();
        var reply = new TaskCompletionSource<InputLockResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _requests.Add((locked, reply));
        return reply.Task.Wait(TimeSpan.FromSeconds(3))
            ? reply.Task.Result
            : InputLockResult.Unsupported("input-lock-owner-timeout");
    }

    private void Run()
    {
        foreach (var request in _requests.GetConsumingEnumerable())
        {
            try
            {
                if (BlockInput(request.Locked))
                {
                    request.Reply.SetResult(InputLockResult.Success);
                    continue;
                }

                int error = Marshal.GetLastWin32Error();
                string detail = $"block-input-win32-{error}";
                if (OperatingSystem.IsWindows())
                {
                    using var identity = WindowsIdentity.GetCurrent();
                    bool admin = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
                    detail += $", admin={admin}, interactive={Environment.UserInteractive}";
                }
                Console.Error.WriteLine($"[Input] {detail}");
                request.Reply.SetResult(InputLockResult.Unsupported(detail));
            }
            catch (Exception ex)
            {
                request.Reply.SetResult(InputLockResult.Unsupported(ex.GetType().Name));
            }
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BlockInput([MarshalAs(UnmanagedType.Bool)] bool block);
}

public readonly record struct AlertDisplayResult(bool Applied, string? FailureCode = null)
{
    public static AlertDisplayResult Success => new(true);

    public static AlertDisplayResult Unsupported(string code = "unsupported-real-alert-ui") =>
        new(false, code);
}

public interface IAlertAdapter
{
    AlertDisplayResult Show(string title, string message);
}

/// <summary>Simulator overlay is rendered by the JPEG path; it never opens host UI.</summary>
public sealed class SimulatedAlertAdapter : IAlertAdapter
{
    public AlertDisplayResult Show(string title, string message) => AlertDisplayResult.Success;
}

/// <summary>Real native alert UI is not implemented in this phase.</summary>
public sealed class UnsupportedAlertAdapter : IAlertAdapter
{
    public AlertDisplayResult Show(string title, string message) => AlertDisplayResult.Unsupported();
}

public sealed class WindowsAlertAdapter : IAlertAdapter
{
    public AlertDisplayResult Show(string title, string message)
    {
        if (!OperatingSystem.IsWindows()) return AlertDisplayResult.Unsupported();
        try
        {
            var thread = new Thread(() => MessageBoxW(IntPtr.Zero, message, title, 0x00040040));
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return AlertDisplayResult.Success;
        }
        catch (Exception ex)
        {
            return AlertDisplayResult.Unsupported(ex.GetType().Name);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hwnd, string text, string caption, uint type);
}

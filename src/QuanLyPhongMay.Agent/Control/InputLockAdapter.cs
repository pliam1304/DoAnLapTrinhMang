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

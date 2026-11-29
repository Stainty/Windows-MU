using DesktopPresets.App.Win32;

namespace DesktopPresets.App.Models;

public enum ActionStepStatus
{
    Executed,
    ReusedExisting,
    Failed,
    Cancelled
}

public sealed record ActionStepResult(
    string Title,
    LaunchActionKind Kind,
    ActionStepStatus Status,
    string Message);

public sealed class ActivationReport
{
    public string PresetName { get; init; } = string.Empty;
    public bool WasCancelled { get; init; }
    public List<ActionStepResult> ActionResults { get; init; } = [];
    public List<WindowRestoreItemResult> WindowResults { get; init; } = [];

    public bool HasErrors =>
        WasCancelled ||
        ActionResults.Any(a => a.Status == ActionStepStatus.Failed) ||
        WindowResults.Any(w => w.Status is WindowRestoreStatus.Failed or WindowRestoreStatus.AccessDenied or WindowRestoreStatus.NotFound or WindowRestoreStatus.Ambiguous);
}

namespace ClipboardVault.Core.Services;

public enum CopySelectionOutcome
{
    CopiedNew = 0,
    FallbackExistingClipboard = 1,
    Failed = 2
}

/// <summary>
/// Определение активного окна, возврат фокуса и отправка Ctrl+C / Ctrl+V.
/// </summary>
public interface IForegroundWindowService
{
    IntPtr GetCurrentForegroundWindow();

    CopySelectionOutcome CopySelection();

    bool ActivateTargetWindow(IntPtr targetWindowHandle);

    bool SendPasteShortcut();
}

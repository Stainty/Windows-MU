namespace ClipboardVault.Core.Services;

/// <summary>
/// Определение активного окна, возврат фокуса и отправка Ctrl+V.
/// </summary>
public interface IForegroundWindowService
{
    IntPtr GetCurrentForegroundWindow();

    bool CopySelection();

    bool RestoreFocusAndPaste(IntPtr targetWindowHandle);
}

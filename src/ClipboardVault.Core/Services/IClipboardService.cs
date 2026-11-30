namespace ClipboardVault.Core.Services;

public enum ClipboardReadStatus
{
    Success = 0,
    Empty = 1,
    UnsupportedFormat = 2,
    Busy = 3
}

public sealed record ClipboardTextReadResult(
    ClipboardReadStatus Status,
    string? Text = null,
    string? ErrorMessage = null);

public sealed record ClipboardWriteResult(
    bool Success,
    string? ErrorMessage = null);

/// <summary>
/// Доступ к системному буферу обмена Windows (выполняется на STA/UI-потоке).
/// </summary>
public interface IClipboardService
{
    ClipboardTextReadResult TryGetText();

    ClipboardWriteResult TrySetText(string text);
}

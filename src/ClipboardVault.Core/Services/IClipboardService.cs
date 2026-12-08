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

public enum ClipboardContentKind
{
    None = 0,
    Text = 1,
    FileGroup = 2
}

public sealed record ClipboardContentReadResult(
    ClipboardReadStatus Status,
    ClipboardContentKind Kind = ClipboardContentKind.None,
    string? Text = null,
    IReadOnlyList<string>? FilePaths = null,
    string? ErrorMessage = null);

public sealed record ClipboardWriteResult(
    bool Success,
    string? ErrorMessage = null);

/// <summary>
/// Доступ к системному буферу обмена Windows (выполняется на STA/UI-потоке).
/// </summary>
public interface IClipboardService
{
    ClipboardContentReadResult TryGetContent();

    ClipboardTextReadResult TryGetText();

    ClipboardWriteResult TrySetText(string text);

    ClipboardWriteResult TrySetFileDropList(IReadOnlyList<string> filePaths);

    bool TryGetCurrentFileDropPaths(out IReadOnlyList<string>? filePaths);

    void ClearIfContainsPathsUnder(string rootDirectory);
}

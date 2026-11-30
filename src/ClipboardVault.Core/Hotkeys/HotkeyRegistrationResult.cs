namespace ClipboardVault.Core.Hotkeys;

/// <summary>
/// Результат регистрации отдельного сочетания клавиш.
/// </summary>
public sealed record HotkeyRegistrationResult(
    HotkeyAction Action,
    HotkeyGesture Gesture,
    bool Success,
    string? ErrorMessage = null);

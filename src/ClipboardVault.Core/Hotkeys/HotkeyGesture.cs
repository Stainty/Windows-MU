namespace ClipboardVault.Core.Hotkeys;

/// <summary>
/// Описание сочетания клавиш.
/// </summary>
public sealed record HotkeyGesture(
    HotkeyModifiers Modifiers,
    int VirtualKey,
    string DisplayName);

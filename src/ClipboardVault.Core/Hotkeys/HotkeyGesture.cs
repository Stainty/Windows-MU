namespace ClipboardVault.Core.Hotkeys;

public enum BindingInputKind
{
    Keyboard = 0,
    Mouse = 1
}

public enum MouseBindingButton
{
    None = 0,
    Middle = 1,
    XButton1 = 2,
    XButton2 = 3,
    Right = 4,
    Left = 5
}

/// <summary>
/// Описание сочетания клавиш или кнопки мыши.
/// </summary>
public sealed record HotkeyGesture(
    HotkeyModifiers Modifiers,
    int VirtualKey,
    string DisplayName,
    BindingInputKind InputKind = BindingInputKind.Keyboard,
    MouseBindingButton MouseButton = MouseBindingButton.None);

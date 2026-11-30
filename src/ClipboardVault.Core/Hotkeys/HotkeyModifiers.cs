namespace ClipboardVault.Core.Hotkeys;

/// <summary>
/// Модификаторы глобальных горячих клавиш (соответствуют флагам Win32 RegisterHotKey).
/// </summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Win = 8
}

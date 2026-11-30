using ClipboardVault.Core.Hotkeys;

namespace ClipboardVault.Core.Settings;

/// <summary>
/// Пользовательские несекретные настройки приложения.
/// </summary>
public sealed class AppSettings
{
    public const long DefaultMaxStorageBytes = 100L * 1024 * 1024; // 100 МБ
    public const long MinMaxStorageBytes = 1L * 1024 * 1024;      // 1 МБ

    public long MaxStorageBytes { get; set; } = DefaultMaxStorageBytes;

    public HotkeyGesture SaveClipboardHotkey { get; set; } =
        new(HotkeyModifiers.Alt, 0x43, "Alt+C");

    public HotkeyGesture PasteLatestHotkey { get; set; } =
        new(HotkeyModifiers.Alt, 0x56, "Alt+V");

    public HotkeyGesture OpenHistoryHotkey { get; set; } =
        new(HotkeyModifiers.Win | HotkeyModifiers.Alt, 0x56, "Win+Alt+V");

    public HotkeyGesture QuickClipboardHotkey { get; set; } =
        new(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x56, "Ctrl+Alt+V");

    public IReadOnlyDictionary<HotkeyAction, HotkeyGesture> ToHotkeyBindings() =>
        new Dictionary<HotkeyAction, HotkeyGesture>
        {
            [HotkeyAction.SaveClipboard] = SaveClipboardHotkey,
            [HotkeyAction.PasteLatest] = PasteLatestHotkey,
            [HotkeyAction.OpenHistory] = OpenHistoryHotkey,
            [HotkeyAction.OpenQuickClipboard] = QuickClipboardHotkey
        };
}

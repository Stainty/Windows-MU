using System.Text.Json.Serialization;
using System.Windows.Input;

namespace DesktopPresets.App.Models;

/// <summary>
/// Поведение приложения при автоматическом запуске вместе с Windows.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum StartupBehavior
{
    ShowQuickSelector,
    RunDefaultPreset,
    StayInTray
}

/// <summary>
/// Привязка глобальной горячей клавиши к пресету.
/// </summary>
public sealed class PresetHotkeyBinding
{
    public string PresetId { get; set; } = string.Empty;

    /// <summary>
    /// Битовая маска Win32-модификаторов: Alt=1, Ctrl=2, Shift=4, Win=8.
    /// </summary>
    public uint Modifiers { get; set; }

    /// <summary>
    /// Виртуальный код клавиши Win32 (VK_*).
    /// </summary>
    public int VirtualKey { get; set; }

    [JsonIgnore]
    public string DisplayString => FormatHotkey(Modifiers, VirtualKey);

    public static string FormatHotkey(uint modifiers, int virtualKey)
    {
        if (virtualKey <= 0)
        {
            return "(не назначено)";
        }

        var parts = new List<string>(5);
        if ((modifiers & 0x0002) != 0) parts.Add("Ctrl");
        if ((modifiers & 0x0001) != 0) parts.Add("Alt");
        if ((modifiers & 0x0004) != 0) parts.Add("Shift");
        if ((modifiers & 0x0008) != 0) parts.Add("Win");

        var key = KeyInterop.KeyFromVirtualKey(virtualKey);
        parts.Add(FormatKeyName(key, virtualKey));
        return string.Join(" + ", parts);
    }

    private static string FormatKeyName(Key key, int vk)
    {
        if (key is >= Key.D0 and <= Key.D9)
        {
            return ((char)('0' + (key - Key.D0))).ToString();
        }

        if (key is >= Key.NumPad0 and <= Key.NumPad9)
        {
            return $"Num{key - Key.NumPad0}";
        }

        return key switch
        {
            Key.OemPlus => "+",
            Key.OemMinus => "-",
            Key.OemComma => ",",
            Key.OemPeriod => ".",
            Key.Oem1 => ";",
            Key.Oem2 => "/",
            Key.Oem3 => "`",
            Key.Oem4 => "[",
            Key.Oem5 => "\\",
            Key.Oem6 => "]",
            Key.Oem7 => "'",
            Key.Space => "Space",
            Key.None => $"VK_{vk:X2}",
            _ => key.ToString()
        };
    }
}

/// <summary>
/// Локальные настройки приложения Desktop Presets.
/// </summary>
public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>
    /// Запускать ли приложение при входе в Windows (выключено по умолчанию).
    /// </summary>
    public bool AutoStartEnabled { get; set; } = false;

    /// <summary>
    /// Действие после входа в Windows при включённом автозапуске.
    /// </summary>
    public StartupBehavior StartupBehavior { get; set; } = StartupBehavior.ShowQuickSelector;

    /// <summary>
    /// Идентификатор пресета по умолчанию (для режима RunDefaultPreset).
    /// </summary>
    public string? DefaultPresetId { get; set; }

    /// <summary>
    /// Показывалось ли первичное предложение включить быстрый запуск.
    /// </summary>
    public bool FirstRunStartupPromptShown { get; set; } = false;

    /// <summary>
    /// Назначены ли стартовые горячие клавиши по умолчанию (Ctrl+Alt+F1..).
    /// </summary>
    public bool HotkeysInitialized { get; set; } = false;

    /// <summary>
    /// Глобальные горячие клавиши для активации пресетов.
    /// </summary>
    public List<PresetHotkeyBinding> HotkeyBindings { get; set; } = [];
}

using System.Text.Json.Serialization;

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
}

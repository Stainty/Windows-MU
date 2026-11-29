using System.IO;

namespace DesktopPresets.App.Services;

/// <summary>
/// Единые пути хранения данных приложения в профиле пользователя.
/// </summary>
public static class AppPaths
{
    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DesktopPresets");

    public static string SettingsFilePath { get; } = Path.Combine(DataDirectory, "settings.json");

    public static string PresetsDirectory { get; } = Path.Combine(DataDirectory, "presets");

    public static string LogsDirectory { get; } = Path.Combine(DataDirectory, "logs");
}

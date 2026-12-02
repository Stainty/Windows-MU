using System.IO;
using System.Text.Json;
using DesktopPresets.App.Models;

namespace DesktopPresets.App.Services;

/// <summary>
/// Чтение и атомарное сохранение настроек в %LocalAppData%\DesktopPresets\settings.json.
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public (AppSettings Settings, string? Warning) Load()
    {
        Directory.CreateDirectory(AppPaths.DataDirectory);

        if (!File.Exists(AppPaths.SettingsFilePath))
        {
            return (new AppSettings(), null);
        }

        try
        {
            var json = File.ReadAllText(AppPaths.SettingsFilePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (settings is null)
            {
                return BackupCorruptedAndReturnDefault("Файл настроек пуст или имеет неверный формат.");
            }

            settings.HotkeyBindings ??= [];
            return (settings, null);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return BackupCorruptedAndReturnDefault($"Не удалось прочитать настройки: {ex.Message}");
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(AppPaths.DataDirectory);

        var json = JsonSerializer.Serialize(settings, JsonOptions);
        var tempPath = AppPaths.SettingsFilePath + ".tmp";
        var backupPath = AppPaths.SettingsFilePath + ".bak";

        File.WriteAllText(tempPath, json);

        if (File.Exists(AppPaths.SettingsFilePath))
        {
            File.Replace(tempPath, AppPaths.SettingsFilePath, backupPath, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(tempPath, AppPaths.SettingsFilePath);
        }
    }

    private static (AppSettings Settings, string Warning) BackupCorruptedAndReturnDefault(string reason)
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFilePath))
            {
                var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                var corruptedPath = $"{AppPaths.SettingsFilePath}.corrupted.{stamp}";
                File.Copy(AppPaths.SettingsFilePath, corruptedPath, overwrite: true);
                return (new AppSettings(), $"{reason} Повреждённый файл сохранён как {Path.GetFileName(corruptedPath)}.");
            }
        }
        catch
        {
            // Если резервная копия не удалась, всё равно не затираем файл молча.
        }

        return (new AppSettings(), reason);
    }
}

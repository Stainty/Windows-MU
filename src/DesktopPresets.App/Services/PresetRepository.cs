using System.IO;
using System.Text.Json;
using DesktopPresets.App.Models;

namespace DesktopPresets.App.Services;

/// <summary>
/// Чтение, атомарное сохранение и защита от повреждения JSON-файлов пресетов.
/// </summary>
public sealed class PresetRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public (IReadOnlyList<Preset> Presets, IReadOnlyList<string> Warnings) LoadAll()
    {
        Directory.CreateDirectory(AppPaths.PresetsDirectory);

        var presets = new List<Preset>();
        var warnings = new List<string>();

        foreach (var filePath in Directory.EnumerateFiles(AppPaths.PresetsDirectory, "*.json"))
        {
            try
            {
                var json = File.ReadAllText(filePath);
                var preset = JsonSerializer.Deserialize<Preset>(json, JsonOptions);

                if (preset is null || string.IsNullOrWhiteSpace(preset.Id) || string.IsNullOrWhiteSpace(preset.Name))
                {
                    warnings.Add(BackupCorruptedFile(filePath, "Файл пресета пуст или повреждён."));
                    continue;
                }

                if (preset.SchemaVersion > Preset.CurrentSchemaVersion)
                {
                    warnings.Add($"Файл {Path.GetFileName(filePath)} имеет более новую версию схемы ({preset.SchemaVersion}) и не был загружен.");
                    continue;
                }

                if (preset.SchemaVersion <= 0)
                {
                    preset.SchemaVersion = Preset.CurrentSchemaVersion;
                }

                preset.LaunchActions ??= [];
                preset.Windows ??= [];
                presets.Add(preset);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                warnings.Add(BackupCorruptedFile(filePath, $"Ошибка чтения пресета: {ex.Message}"));
            }
        }

        presets.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return (presets, warnings);
    }

    public void Save(Preset preset)
    {
        Directory.CreateDirectory(AppPaths.PresetsDirectory);

        preset.SchemaVersion = Preset.CurrentSchemaVersion;
        preset.UpdatedAtUtc = DateTime.UtcNow;

        var targetPath = GetPresetPath(preset.Id);
        var tempPath = targetPath + ".tmp";
        var backupPath = targetPath + ".bak";

        var json = JsonSerializer.Serialize(preset, JsonOptions);
        File.WriteAllText(tempPath, json);

        if (File.Exists(targetPath))
        {
            File.Replace(tempPath, targetPath, backupPath, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(tempPath, targetPath);
        }
    }

    public void Delete(string presetId)
    {
        var targetPath = GetPresetPath(presetId);
        if (File.Exists(targetPath))
        {
            File.Delete(targetPath);
        }

        var backupPath = targetPath + ".bak";
        if (File.Exists(backupPath))
        {
            File.Delete(backupPath);
        }
    }

    private static string GetPresetPath(string presetId)
    {
        var safeId = string.Concat(presetId.Where(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_'));
        if (string.IsNullOrWhiteSpace(safeId))
        {
            safeId = Guid.NewGuid().ToString("N");
        }

        return Path.Combine(AppPaths.PresetsDirectory, $"{safeId}.json");
    }

    private static string BackupCorruptedFile(string filePath, string reason)
    {
        var fileName = Path.GetFileName(filePath);
        try
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var corruptedPath = $"{filePath}.corrupted.{stamp}";
            File.Move(filePath, corruptedPath, overwrite: true);
            return $"{fileName}: {reason} Повреждённый файл перемещён в {Path.GetFileName(corruptedPath)}.";
        }
        catch
        {
            LoggingService.Warn($"{fileName}: {reason}");
            return $"{fileName}: {reason}";
        }
    }
}

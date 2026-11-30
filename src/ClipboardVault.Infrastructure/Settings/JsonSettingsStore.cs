using System.IO;
using System.Text.Json;
using ClipboardVault.Core.Settings;
using ClipboardVault.Infrastructure.Vault;

namespace ClipboardVault.Infrastructure.Settings;

/// <summary>
/// Хранение несекретных настроек пользователя в %LOCALAPPDATA%\ClipboardVault\settings.json.
/// </summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static string SettingsFilePath => Path.Combine(VaultStoragePaths.AppDataRoot, "settings.json");

    public AppSettings Load()
    {
        if (!File.Exists(SettingsFilePath))
        {
            return new AppSettings();
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(SettingsFilePath);
            AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(bytes, JsonOptions);
            if (loaded is null)
            {
                return new AppSettings();
            }

            if (loaded.MaxStorageBytes < AppSettings.MinMaxStorageBytes)
            {
                loaded.MaxStorageBytes = AppSettings.DefaultMaxStorageBytes;
            }

            return loaded;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(VaultStoragePaths.AppDataRoot);

        string tempPath = SettingsFilePath + ".tmp";
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(settings, JsonOptions);

        using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush(flushToDisk: true);
        }

        File.Move(tempPath, SettingsFilePath, overwrite: true);
    }
}

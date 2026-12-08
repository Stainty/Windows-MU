using System.IO;
using System.Text.Json;
using ClipboardVault.Core.Settings;
using ClipboardVault.Infrastructure.IO;
using ClipboardVault.Infrastructure.Services;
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
        catch (IOException ex)
        {
            SafeDiagnosticLogger.LogError("settings-load-io", ex);
            return new AppSettings();
        }
        catch (UnauthorizedAccessException ex)
        {
            SafeDiagnosticLogger.LogError("settings-load-access", ex);
            return new AppSettings();
        }
        catch (JsonException ex)
        {
            SafeDiagnosticLogger.LogError("settings-load-json", ex);
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(VaultStoragePaths.AppDataRoot);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(settings, JsonOptions);
        AtomicFileHelper.WriteAllBytesAtomically(SettingsFilePath, bytes);
    }
}

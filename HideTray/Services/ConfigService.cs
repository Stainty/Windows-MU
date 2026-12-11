using System;
using System.IO;
using System.Text.Json;
using HideTray.Models;

namespace HideTray.Services
{
    public class ConfigService
    {
        private static readonly string ConfigDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HideTray"
        );

        private static readonly string LegacyConfigFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "HideTray",
            "settings.json"
        );

        private static readonly string ConfigFilePath = Path.Combine(ConfigDir, "settings.json");

        public AppSettings Load()
        {
            try
            {
                if (!File.Exists(ConfigFilePath) && File.Exists(LegacyConfigFilePath))
                {
                    Directory.CreateDirectory(ConfigDir);
                    File.Copy(LegacyConfigFilePath, ConfigFilePath, overwrite: false);
                }

                if (File.Exists(ConfigFilePath))
                {
                    string json = File.ReadAllText(ConfigFilePath);
                    var settings = JsonSerializer.Deserialize<AppSettings>(json);
                    if (settings != null)
                    {
                        return settings;
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error loading config: {ex.Message}");
            }

            return new AppSettings();
        }

        public void Save(AppSettings settings)
        {
            try
            {
                if (!Directory.Exists(ConfigDir))
                {
                    Directory.CreateDirectory(ConfigDir);
                }

                var options = new JsonSerializerOptions { WriteIndented = true };
                string json = JsonSerializer.Serialize(settings, options);

                string tempPath = ConfigFilePath + ".tmp";
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, ConfigFilePath, overwrite: true);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error saving config: {ex.Message}");
            }
        }
    }
}

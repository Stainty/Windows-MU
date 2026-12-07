using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace FastFolders.Core.Storage
{
    public class AppConfig
    {
        public int SchemaVersion { get; set; } = 1;
        public string? LibraryPath { get; set; }
        public bool StartWithWindows { get; set; } = true;
        public bool UseTaskSchedulerAutoStart { get; set; } = false;
        public bool HasShownStartupTip { get; set; } = false;
        public int HoverFadeDurationMs { get; set; } = 0;
        public bool OpenItemOnSingleClick { get; set; } = false;
        public DateTime LastUpdated { get; set; } = DateTime.UtcNow;
    }

    public static class ConfigManager
    {
        public static event Action<AppConfig>? ConfigSaved;
        private static readonly string ConfigDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FastFolders");

        private static readonly string ConfigFilePath = Path.Combine(ConfigDir, "config.json");

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true
        };

        public static AppConfig LoadConfig()
        {
            try
            {
                if (File.Exists(ConfigFilePath))
                {
                    string json = File.ReadAllText(ConfigFilePath);
                    var config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                    if (config != null) return config;
                }
            }
            catch { }

            return new AppConfig();
        }

        public static void SaveConfig(AppConfig config)
        {
            try
            {
                if (!Directory.Exists(ConfigDir))
                {
                    Directory.CreateDirectory(ConfigDir);
                }

                config.LastUpdated = DateTime.UtcNow;
                string json = JsonSerializer.Serialize(config, JsonOptions);
                File.WriteAllText(ConfigFilePath, json);

                SyncAutoStart(config.StartWithWindows, config.UseTaskSchedulerAutoStart);
                ConfigSaved?.Invoke(config);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Не удалось сохранить конфигурацию: {ex.Message}", ex);
            }
        }

        public static void SyncAutoStart(bool enable, bool useTaskScheduler = false)
        {
            const string appName = "FastFolders";
            string exePath = Environment.ProcessPath ?? "";

            try
            {
                using var runKey = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run", true);

                if (runKey != null)
                {
                    if (enable && !useTaskScheduler && !string.IsNullOrEmpty(exePath))
                    {
                        runKey.SetValue(appName, $"\"{exePath}\"");
                    }
                    else if (runKey.GetValue(appName) != null)
                    {
                        runKey.DeleteValue(appName, false);
                    }
                }
            }
            catch { }

            try
            {
                if (enable && useTaskScheduler && !string.IsNullOrEmpty(exePath))
                {
                    // Try with highest privileges first; fall back to standard user task if not elevated
                    int code = RunSchtasks($"/Create /TN \"{appName}\" /TR \"\\\"{exePath}\\\"\" /SC ONLOGON /RL HIGHEST /F");
                    if (code != 0)
                    {
                        RunSchtasks($"/Create /TN \"{appName}\" /TR \"\\\"{exePath}\\\"\" /SC ONLOGON /F");
                    }
                }
                else
                {
                    RunSchtasks($"/Delete /TN \"{appName}\" /F");
                }
            }
            catch { }
        }

        private static int RunSchtasks(string arguments)
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });
            if (proc == null) return -1;
            proc.WaitForExit(5000);
            return proc.ExitCode;
        }
    }
}

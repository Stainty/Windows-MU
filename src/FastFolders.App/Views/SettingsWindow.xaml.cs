using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using FastFolders.Core.Storage;

namespace FastFolders.App.Views
{
    public partial class SettingsWindow : Window
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public SettingsWindow()
        {
            InitializeComponent();
            SourceInitialized += (s, e) => EnableDarkFrame();
            LoadCurrentSettings();
        }

        private void EnableDarkFrame()
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                int dark = 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
                DwmSetWindowAttribute(hwnd, 19, ref dark, sizeof(int));
            }
            catch { }
        }

        private bool _isLoadingSettings = false;

        private void LoadCurrentSettings()
        {
            _isLoadingSettings = true;
            try
            {
                var config = ConfigManager.LoadConfig();
                TxtCurrentPath.Text = string.IsNullOrEmpty(config.LibraryPath) ? "Не настроено" : config.LibraryPath;
                ChkAutoStart.IsChecked = config.StartWithWindows;
                ChkTaskScheduler.IsChecked = config.UseTaskSchedulerAutoStart;
                ChkTaskScheduler.IsEnabled = config.StartWithWindows;

                int targetMs = config.HoverFadeDurationMs;
                foreach (System.Windows.Controls.ComboBoxItem item in CmbHoverAnimation.Items)
                {
                    if (int.TryParse(item.Tag?.ToString(), out int ms) && ms == targetMs)
                    {
                        CmbHoverAnimation.SelectedItem = item;
                        break;
                    }
                }
                if (CmbHoverAnimation.SelectedItem == null && CmbHoverAnimation.Items.Count > 0)
                {
                    CmbHoverAnimation.SelectedIndex = 0;
                }

                string targetOpenTag = config.OpenItemOnSingleClick ? "single" : "double";
                foreach (System.Windows.Controls.ComboBoxItem item in CmbOpenItemMode.Items)
                {
                    if (string.Equals(item.Tag?.ToString(), targetOpenTag, StringComparison.OrdinalIgnoreCase))
                    {
                        CmbOpenItemMode.SelectedItem = item;
                        break;
                    }
                }

                if (LibraryManager.CheckLibraryAvailability(config.LibraryPath, out string err))
                {
                    TxtStatus.Text = "Подключено и доступно";
                    TxtStatus.Foreground = System.Windows.Media.Brushes.LightGreen;
                }
                else
                {
                    TxtStatus.Text = $"Недоступно ({err})";
                    TxtStatus.Foreground = System.Windows.Media.Brushes.OrangeRed;
                }
            }
            finally
            {
                _isLoadingSettings = false;
            }
        }

        private async void BtnChangePath_Click(object sender, RoutedEventArgs e)
        {
            var config = ConfigManager.LoadConfig();
            using var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Выберите новое расположение для библиотеки FastFolders",
                UseDescriptionForTitle = true,
                SelectedPath = Directory.Exists(config.LibraryPath) ? config.LibraryPath : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
            };

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                string selected = dialog.SelectedPath;
                bool hasExistingDb = File.Exists(Path.Combine(selected, "database.sqlite"));
                string newPath = (hasExistingDb || selected.EndsWith("FastFolders Library", StringComparison.OrdinalIgnoreCase))
                    ? selected
                    : Path.Combine(selected, "FastFolders Library");

                string? oldPath = config.LibraryPath;
                if (!string.IsNullOrEmpty(oldPath))
                {
                    string normOld = Path.GetFullPath(oldPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    string normNew = Path.GetFullPath(newPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    if (string.Equals(normOld, normNew, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                    if (normNew.StartsWith(normOld, StringComparison.OrdinalIgnoreCase))
                    {
                        UiDialogs.ShowWarning(this, "Нельзя перенести библиотеку внутрь самой себя.", "Некорректный путь");
                        return;
                    }
                }

                try
                {
                    bool migrateExisting = false;
                    if (!string.IsNullOrEmpty(oldPath) && Directory.Exists(oldPath) && !File.Exists(Path.Combine(newPath, "database.sqlite")))
                    {
                        migrateExisting = UiDialogs.Confirm(
                            this,
                            $"Перенести существующие файлы, ярлыки и базу данных из:\n{oldPath}\n\nв новую папку:\n{newPath}?",
                            "Перенос библиотеки");
                    }

                    if (migrateExisting && !string.IsNullOrEmpty(oldPath))
                    {
                        long requiredBytes = GetDirectorySize(oldPath);
                        string? root = Path.GetPathRoot(Path.GetFullPath(newPath));
                        if (!string.IsNullOrEmpty(root))
                        {
                            var drive = new DriveInfo(root);
                            if (drive.IsReady && drive.AvailableFreeSpace < requiredBytes + 1024 * 1024)
                            {
                                UiDialogs.ShowError(this, "На выбранном диске недостаточно свободного места для переноса библиотеки.", "Недостаточно места");
                                return;
                            }
                        }

                        var app = System.Windows.Application.Current as FastFolders.App.App;
                        app?.StopWatchers();

                        IsEnabled = false;
                        try
                        {
                            await System.Threading.Tasks.Task.Run(() =>
                            {
                                CopyDirectoryRecursive(oldPath, newPath, skipDatabaseFiles: true);
                                string oldDbPath = Path.Combine(oldPath, "database.sqlite");
                                string newDbPath = Path.Combine(newPath, "database.sqlite");
                                if (File.Exists(oldDbPath))
                                {
                                    var oldDb = new FastFolders.Core.Database.DatabaseManager(oldDbPath);
                                    oldDb.BackupTo(newDbPath);
                                }
                            });
                        }
                        finally
                        {
                            IsEnabled = true;
                        }
                    }

                    var library = new LibraryManager(newPath);
                    library.InitializeStructure();

                    config.LibraryPath = newPath;
                    ConfigManager.SaveConfig(config);

                    if (System.Windows.Application.Current is FastFolders.App.App app2)
                    {
                        app2.ReloadLibrary(newPath);
                    }

                    LoadCurrentSettings();
                    UiDialogs.ShowInfo(this, "Расположение библиотеки успешно обновлено и подключено!", "Настройки");
                }
                catch (Exception ex)
                {
                    if (!string.IsNullOrEmpty(oldPath) && System.Windows.Application.Current is FastFolders.App.App appRecover)
                    {
                        appRecover.ReloadLibrary(oldPath);
                    }
                    UiDialogs.ShowError(this, $"Ошибка инициализации библиотеки:\n{ex.Message}", "Ошибка");
                }
            }
        }

        private static long GetDirectorySize(string dirPath)
        {
            long total = 0;
            var stack = new System.Collections.Generic.Stack<string>();
            stack.Push(dirPath);
            while (stack.Count > 0)
            {
                string current = stack.Pop();
                try
                {
                    var info = new DirectoryInfo(current);
                    if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    foreach (var f in info.GetFiles()) total += f.Length;
                    foreach (var d in info.GetDirectories()) stack.Push(d.FullName);
                }
                catch { }
            }
            return total;
        }

        private static void CopyDirectoryRecursive(string sourceDir, string destinationDir, bool skipDatabaseFiles = false)
        {
            Directory.CreateDirectory(destinationDir);
            foreach (string file in Directory.GetFiles(sourceDir))
            {
                string name = Path.GetFileName(file);
                if (skipDatabaseFiles && name.StartsWith("database.sqlite", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                string destFile = Path.Combine(destinationDir, name);
                File.Copy(file, destFile, true);
            }
            foreach (string subDir in Directory.GetDirectories(sourceDir))
            {
                var info = new DirectoryInfo(subDir);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                CopyDirectoryRecursive(subDir, Path.Combine(destinationDir, info.Name), false);
            }
        }

        private void BtnOpenLibrary_Click(object sender, RoutedEventArgs e)
        {
            var config = ConfigManager.LoadConfig();
            if (!string.IsNullOrEmpty(config.LibraryPath) && Directory.Exists(config.LibraryPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{config.LibraryPath}\"") { UseShellExecute = true });
            }
            else
            {
                UiDialogs.ShowWarning(this, "Папка библиотеки недоступна.", "Внимание");
            }
        }

        private void ChkAutoStart_Click(object sender, RoutedEventArgs e)
        {
            if (_isLoadingSettings) return;
            var config = ConfigManager.LoadConfig();
            config.StartWithWindows = ChkAutoStart.IsChecked == true;
            ChkTaskScheduler.IsEnabled = config.StartWithWindows;
            ConfigManager.SaveConfig(config);
        }

        private void ChkTaskScheduler_Click(object sender, RoutedEventArgs e)
        {
            if (_isLoadingSettings) return;
            var config = ConfigManager.LoadConfig();
            config.UseTaskSchedulerAutoStart = ChkTaskScheduler.IsChecked == true;
            ConfigManager.SaveConfig(config);
        }

        private void CmbHoverAnimation_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (_isLoadingSettings) return;
            if (CmbHoverAnimation.SelectedItem is System.Windows.Controls.ComboBoxItem item &&
                int.TryParse(item.Tag?.ToString(), out int ms))
            {
                var config = ConfigManager.LoadConfig();
                config.HoverFadeDurationMs = ms;
                ConfigManager.SaveConfig(config);
            }
        }

        private void CmbOpenItemMode_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (_isLoadingSettings) return;
            if (CmbOpenItemMode.SelectedItem is System.Windows.Controls.ComboBoxItem item)
            {
                var config = ConfigManager.LoadConfig();
                config.OpenItemOnSingleClick = string.Equals(item.Tag?.ToString(), "single", StringComparison.OrdinalIgnoreCase);
                ConfigManager.SaveConfig(config);
            }
        }

        private void BtnOpenLogs_Click(object sender, RoutedEventArgs e)
        {
            var config = ConfigManager.LoadConfig();
            string logsDir = !string.IsNullOrEmpty(config.LibraryPath) 
                ? Path.Combine(config.LibraryPath, "Logs") 
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FastFolders", "Logs");

            if (!Directory.Exists(logsDir)) Directory.CreateDirectory(logsDir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{logsDir}\"") { UseShellExecute = true });
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}

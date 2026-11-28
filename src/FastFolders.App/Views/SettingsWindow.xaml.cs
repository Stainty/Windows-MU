using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using FastFolders.Core.Storage;
using WpfMessageBox = System.Windows.MessageBox;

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

        private void LoadCurrentSettings()
        {
            var config = ConfigManager.LoadConfig();
            TxtCurrentPath.Text = string.IsNullOrEmpty(config.LibraryPath) ? "Не настроено" : config.LibraryPath;
            ChkAutoStart.IsChecked = config.StartWithWindows;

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

        private void BtnChangePath_Click(object sender, RoutedEventArgs e)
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
                string newPath = dialog.SelectedPath;
                if (!newPath.EndsWith("FastFolders Library", StringComparison.OrdinalIgnoreCase))
                {
                    newPath = Path.Combine(newPath, "FastFolders Library");
                }

                try
                {
                    var library = new LibraryManager(newPath);
                    library.InitializeStructure();

                    config.LibraryPath = newPath;
                    ConfigManager.SaveConfig(config);

                    LoadCurrentSettings();
                    WpfMessageBox.Show("Расположение библиотеки успешно обновлено!", "Настройки", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    WpfMessageBox.Show($"Ошибка инициализации библиотеки:\n{ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
                }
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
                WpfMessageBox.Show("Папка библиотеки недоступна.", "Внимание", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void ChkAutoStart_Click(object sender, RoutedEventArgs e)
        {
            var config = ConfigManager.LoadConfig();
            config.StartWithWindows = ChkAutoStart.IsChecked == true;
            ConfigManager.SaveConfig(config);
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

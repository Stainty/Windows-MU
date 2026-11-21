using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using FastFolders.App.Icons;
using FastFolders.App.Views;
using FastFolders.Core.Storage;

namespace FastFolders.App.Tray
{
    public class TrayIconManager : IDisposable
    {
        private readonly NotifyIcon _notifyIcon;
        private SettingsWindow? _settingsWindow;

        public event Action? ExitRequested;

        public TrayIconManager()
        {
            _notifyIcon = new NotifyIcon
            {
                Text = "FastFolders",
                Visible = true,
                Icon = IconComposer.CreateTrayIcon()
            };

            var contextMenu = new ContextMenuStrip();
            contextMenu.Items.Add("Открыть библиотеку", null, (s, e) => OpenLibrary());
            contextMenu.Items.Add("Настройки", null, (s, e) => OpenSettings());
            contextMenu.Items.Add(new ToolStripSeparator());
            contextMenu.Items.Add("Выход", null, (s, e) => ExitRequested?.Invoke());

            _notifyIcon.ContextMenuStrip = contextMenu;
            _notifyIcon.DoubleClick += (s, e) => OpenSettings();
        }

        public void OpenLibrary()
        {
            var config = ConfigManager.LoadConfig();
            if (!string.IsNullOrEmpty(config.LibraryPath) && Directory.Exists(config.LibraryPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{config.LibraryPath}\"") { UseShellExecute = true });
            }
            else
            {
                OpenSettings();
            }
        }

        public void OpenSettings()
        {
            if (_settingsWindow == null || !_settingsWindow.IsLoaded)
            {
                _settingsWindow = new SettingsWindow();
                _settingsWindow.Closed += (s, e) => _settingsWindow = null;
                _settingsWindow.Topmost = true;
                _settingsWindow.Show();
                _settingsWindow.Topmost = false;
                _settingsWindow.Activate();
                _settingsWindow.Focus();
            }
            else
            {
                _settingsWindow.Topmost = true;
                _settingsWindow.Topmost = false;
                _settingsWindow.Activate();
                _settingsWindow.Focus();
            }
        }

        public void ShowNotification(string title, string message, ToolTipIcon icon = ToolTipIcon.Info)
        {
            _notifyIcon.ShowBalloonTip(3000, title, message, icon);
        }

        public void Dispose()
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
        }
    }
}

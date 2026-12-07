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
        private TaskbarCreatedListener? _taskbarListener;

        public event Action? ExitRequested;
        public event Action? ExplorerRestarted;

        public TrayIconManager()
        {
            _notifyIcon = new NotifyIcon
            {
                Text = "FastFolders",
                Visible = true,
                Icon = LoadAppIcon()
            };

            var contextMenu = new ContextMenuStrip();
            contextMenu.Items.Add("Открыть библиотеку", null, (s, e) => OpenLibrary());
            contextMenu.Items.Add("Настройки", null, (s, e) => OpenSettings());
            contextMenu.Items.Add(new ToolStripSeparator());
            contextMenu.Items.Add("Выход", null, (s, e) => ExitRequested?.Invoke());

            _notifyIcon.ContextMenuStrip = contextMenu;
            _notifyIcon.DoubleClick += (s, e) => OpenSettings();

            // Hook TaskbarCreated message to survive Explorer restarts
            try
            {
                _taskbarListener = new TaskbarCreatedListener(OnTaskbarCreated);
            }
            catch { }
        }

        private void OnTaskbarCreated()
        {
            try
            {
                _notifyIcon.Visible = false;
                var oldIcon = _notifyIcon.Icon;
                _notifyIcon.Icon = LoadAppIcon();
                oldIcon?.Dispose();
                _notifyIcon.Visible = true;
            }
            catch { }

            ExplorerRestarted?.Invoke();
        }

        private static Icon LoadAppIcon()
        {
            try
            {
                var streamInfo = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
                if (streamInfo != null)
                {
                    using var stream = streamInfo.Stream;
                    return new Icon(stream);
                }
            }
            catch { }
            return IconComposer.CreateTrayIcon();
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
            _taskbarListener?.Dispose();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
        }
    }

    internal class TaskbarCreatedListener : NativeWindow, IDisposable
    {
        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Auto)]
        static extern uint RegisterWindowMessage(string lpString);

        private readonly uint _msgTaskbarCreated;
        private readonly Action _onTaskbarCreated;

        public TaskbarCreatedListener(Action onTaskbarCreated)
        {
            _onTaskbarCreated = onTaskbarCreated;
            _msgTaskbarCreated = RegisterWindowMessage("TaskbarCreated");
            CreateHandle(new CreateParams());
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg != 0 && m.Msg == _msgTaskbarCreated)
            {
                _onTaskbarCreated();
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            DestroyHandle();
        }
    }
}

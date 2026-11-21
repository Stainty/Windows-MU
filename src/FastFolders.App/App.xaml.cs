using System;
using System.IO;
using System.Threading;
using System.Windows;
using FastFolders.App.Tray;
using FastFolders.App.Views;
using FastFolders.Core.Storage;
using WpfMessageBox = System.Windows.MessageBox;

namespace FastFolders.App
{
    public partial class App : System.Windows.Application
    {
        private const string MutexName = "Local\\FastFolders_App_SingleInstance";
        private Mutex? _singleInstanceMutex;
        private TrayIconManager? _trayManager;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            SetupExceptionHandling();

            // 1. Single Instance Check
            bool createdNew;
            _singleInstanceMutex = new Mutex(true, MutexName, out createdNew);
            if (!createdNew)
            {
                WpfMessageBox.Show(
                    "FastFolders уже запущен и работает в системном трее (возле часов Windows).",
                    "FastFolders",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                Shutdown();
                return;
            }

            // 2. Load Config & Verify Library
            var config = ConfigManager.LoadConfig();

            if (string.IsNullOrWhiteSpace(config.LibraryPath) || !Directory.Exists(config.LibraryPath))
            {
                // First Run: Ask user to choose library location
                var firstRun = new FirstRunWindow();
                bool? result = firstRun.ShowDialog();
                if (result != true)
                {
                    Shutdown();
                    return;
                }
                config = ConfigManager.LoadConfig();
            }
            else
            {
                // Verify availability (disk disconnected / read-only)
                while (!LibraryManager.CheckLibraryAvailability(config.LibraryPath, out string error))
                {
                    var choice = WpfMessageBox.Show(
                        $"Библиотека FastFolders недоступна:\n{error}\n\nПовторить попытку подключения? (Нажмите \"Да\" для повтора, \"Нет\" для выбора другой папки)",
                        "Библиотека недоступна",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Warning);

                    if (choice == MessageBoxResult.Yes)
                    {
                        continue;
                    }
                    else
                    {
                        var firstRun = new FirstRunWindow();
                        if (firstRun.ShowDialog() != true)
                        {
                            Shutdown();
                            return;
                        }
                        config = ConfigManager.LoadConfig();
                        break;
                    }
                }
            }

            // 3. Initialize Tray Icon
            _trayManager = new TrayIconManager();
            _trayManager.ExitRequested += OnExitRequested;

            _trayManager.ShowNotification(
                "FastFolders запущен",
                "Приложение работает в фоновом режиме. Нажмите по значку в трее для настроек.",
                System.Windows.Forms.ToolTipIcon.Info);
        }

        private void OnExitRequested()
        {
            _trayManager?.Dispose();
            _trayManager = null;

            if (_singleInstanceMutex != null)
            {
                try { _singleInstanceMutex.ReleaseMutex(); } catch { }
                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;
            }

            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _trayManager?.Dispose();
            if (_singleInstanceMutex != null)
            {
                try { _singleInstanceMutex.ReleaseMutex(); } catch { }
                _singleInstanceMutex.Dispose();
            }
            base.OnExit(e);
        }

        private void SetupExceptionHandling()
        {
            DispatcherUnhandledException += (s, args) =>
            {
                LogError("DispatcherUnhandledException", args.Exception);
                WpfMessageBox.Show($"Ошибка приложения:\n{args.Exception.Message}", "FastFolders Error", MessageBoxButton.OK, MessageBoxImage.Error);
                args.Handled = true;
            };

            AppDomain.CurrentDomain.UnhandledException += (s, args) =>
            {
                if (args.ExceptionObject is Exception ex)
                {
                    LogError("UnhandledException", ex);
                    WpfMessageBox.Show($"Критическая ошибка:\n{ex.Message}", "FastFolders Fatal", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            };
        }

        private static void LogError(string source, Exception ex)
        {
            try
            {
                string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FastFolders", "Logs");
                Directory.CreateDirectory(logDir);
                string logFile = Path.Combine(logDir, "app_crash.log");
                File.AppendAllText(logFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{source}] {ex.Message}\r\n{ex.StackTrace}\r\n\r\n");
            }
            catch { }
        }
    }
}

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using HideTray.Services;
using HideTray.ViewModels;
using HideTray.Views;

namespace HideTray
{
    public partial class App : System.Windows.Application
    {
        private const string MutexName = @"Local\HideTray_SingleInstanceMutex";
        private const string ActivateEventName = @"Local\HideTray_ActivateEvent";
        private const string ShutdownEventName = @"Local\HideTray_ShutdownEvent";

        private Mutex? _singleInstanceMutex;
        private bool _ownsMutex = false;
        private EventWaitHandle? _activateEvent;
        private EventWaitHandle? _shutdownEvent;
        private CancellationTokenSource? _ipcCts;
        private Task? _ipcTask;
        private Task? _startupInitTask;

        private AppTrayIcon? _trayIcon;
        private HotkeyService? _hotkeyService;
        private OverflowGridService? _overflowGridService;
        private MainViewModel? _viewModel;
        private MainWindow? _mainWindow;
        private SettingsWindow? _activeSettingsWindow;

        protected override void OnStartup(StartupEventArgs e)
        {
            _singleInstanceMutex = new Mutex(true, MutexName, out bool createdNew);
            _ownsMutex = createdNew;

            if (!createdNew)
            {
                // Signal existing instance to show its main window
                try
                {
                    using var evt = EventWaitHandle.OpenExisting(ActivateEventName);
                    evt.Set();
                }
                catch
                {
                    AppMessageBox.ShowInfo("HideTray уже запущен и находится в системном трее.", "HideTray");
                }

                Shutdown();
                return;
            }

            base.OnStartup(e);

            // Crash & Windows shutdown/logoff recovery (Bug #4)
            SessionEnding += OnSessionEnding;
            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

            StartIpcListeners();

            var configService = new ConfigService();
            var autostartService = new AutostartService();
            var trayManager = new TrayManagerService();
            _hotkeyService = new HotkeyService();
            _trayIcon = new AppTrayIcon();
            _overflowGridService = new OverflowGridService();
            _overflowGridService.Start();
            trayManager.OverflowGridService = _overflowGridService;

            var settings = configService.Load();

            _viewModel = new MainViewModel(
                configService,
                autostartService,
                trayManager,
                _hotkeyService,
                _trayIcon,
                settings
            );

            _startupInitTask = _viewModel.InitializeStartupStateAsync();

            _trayIcon.ShowMainRequested += ShowMainWindow;
            _trayIcon.ShowSettingsRequested += ShowSettingsWindow;
            _trayIcon.RestoreAllRequested += () => Dispatcher.Invoke(() => _viewModel?.RestoreAllIconsEmergency());
            _trayIcon.ExitRequested += ExitApplication;

            bool startMinimized =
                e.Args.Contains("--minimized", StringComparer.OrdinalIgnoreCase) ||
                e.Args.Contains("--autostart", StringComparer.OrdinalIgnoreCase) ||
                settings.StartMinimized;

            if (!startMinimized)
            {
                ShowMainWindow();
                PromptFirstRunAutostart();
            }
        }

        private void StartIpcListeners()
        {
            _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
            _shutdownEvent = new EventWaitHandle(false, EventResetMode.ManualReset, ShutdownEventName);
            _ipcCts = new CancellationTokenSource();
            var token = _ipcCts.Token;

            _ipcTask = Task.Run(() =>
            {
                WaitHandle[] handles = { _activateEvent, _shutdownEvent, token.WaitHandle };
                while (!token.IsCancellationRequested)
                {
                    int idx = WaitHandle.WaitAny(handles);
                    if (idx == 0)
                    {
                        ShowMainWindow();
                    }
                    else if (idx == 1)
                    {
                        ExitApplication();
                        break;
                    }
                    else
                    {
                        break;
                    }
                }
            }, token);
        }

        private void ShowMainWindow()
        {
            Dispatcher.Invoke(() =>
            {
                if (_viewModel == null || _trayIcon == null) return;

                bool isFirstCreate = _mainWindow == null;
                if (_mainWindow == null)
                {
                    _mainWindow = new MainWindow(_viewModel, _trayIcon, ShowSettingsWindow);
                }

                _mainWindow.Show();
                if (_mainWindow.WindowState == WindowState.Minimized)
                {
                    _mainWindow.WindowState = WindowState.Normal;
                }
                _mainWindow.Activate();

                // MainWindow_Loaded handles the first RefreshTrayItemsAsync; only refresh manually on subsequent opens
                if (!isFirstCreate)
                {
                    _ = _viewModel.RefreshTrayItemsAsync();
                }
            });
        }

        private void ShowSettingsWindow()
        {
            Dispatcher.Invoke(() =>
            {
                if (_viewModel == null) return;

                if (_activeSettingsWindow != null)
                {
                    if (_activeSettingsWindow.WindowState == WindowState.Minimized)
                    {
                        _activeSettingsWindow.WindowState = WindowState.Normal;
                    }
                    _activeSettingsWindow.Activate();
                    return;
                }

                var settingsWin = new SettingsWindow(_viewModel);
                _activeSettingsWindow = settingsWin;
                settingsWin.Closed += (_, _) => _activeSettingsWindow = null;

                if (_mainWindow != null && _mainWindow.IsVisible)
                {
                    settingsWin.Owner = _mainWindow;
                    settingsWin.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                }
                else
                {
                    settingsWin.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                }

                settingsWin.ShowDialog();
            });
        }

        private async void PromptFirstRunAutostart()
        {
            if (_viewModel == null) return;
            if (_viewModel.HasPromptedAutostart) return;

            if (_startupInitTask != null)
            {
                await _startupInitTask;
            }
            if (_viewModel.CurrentAutostartMode != AutostartMode.None)
            {
                _viewModel.MarkAutostartPrompted();
                return;
            }

            _viewModel.MarkAutostartPrompted();

            bool enable = AppMessageBox.ShowQuestion(
                "Хотите включить быстрый автозапуск HideTray при входе в Windows через Планировщик заданий?\n\nЭто самый быстрый способ запуска без ~10-секундной задержки Explorer. Настройку всегда можно изменить в окне «Настройки».",
                "Быстрый автозапуск — HideTray",
                "Включить быстрый запуск",
                "Позже",
                _mainWindow
            );

            if (enable)
            {
                if (!await _viewModel.SetAutostartModeAsync(AutostartMode.TaskScheduler))
                {
                    AppMessageBox.ShowWarning(
                        "Не удалось создать задачу в Планировщике заданий. Вы можете включить автозапуск позже в окне «Настройки».",
                        "Автозапуск",
                        _mainWindow
                    );
                }
            }
        }

        private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e)
        {
            RestoreIconsBestEffort();
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            try
            {
                if (_viewModel != null && _viewModel.IsHideModeActive)
                {
                    _viewModel.DisableHideMode();
                }
            }
            catch { }

            e.Handled = true;
            AppMessageBox.ShowError(
                $"Произошла непредвиденная ошибка:\n{e.Exception.Message}\n\nСкрытые значки трея были восстановлены.",
                "Ошибка HideTray",
                _mainWindow
            );
        }

        private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            RestoreIconsBestEffort();
        }

        private void RestoreIconsBestEffort()
        {
            try
            {
                if (_viewModel != null && _viewModel.IsHideModeActive)
                {
                    _viewModel.RestoreIconsForExit();
                }
            }
            catch { }
        }

        private void ExitApplication()
        {
            Dispatcher.Invoke(() =>
            {
                RestoreIconsBestEffort();

                _mainWindow?.AllowExit();
                _ipcCts?.Cancel();
                _overflowGridService?.Dispose();
                _trayIcon?.Dispose();
                _hotkeyService?.Dispose();
                Shutdown();
            });
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _ipcCts?.Cancel();
            try { _ipcTask?.Wait(500); } catch { }
            _ipcCts?.Dispose();
            _activateEvent?.Dispose();
            _shutdownEvent?.Dispose();
            _overflowGridService?.Dispose();
            _trayIcon?.Dispose();
            _hotkeyService?.Dispose();

            if (_singleInstanceMutex != null)
            {
                if (_ownsMutex)
                {
                    try
                    {
                        _singleInstanceMutex.ReleaseMutex();
                    }
                    catch { }
                }
                _singleInstanceMutex.Dispose();
            }

            base.OnExit(e);
        }
    }
}

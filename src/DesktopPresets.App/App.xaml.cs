using System.Threading;
using System.Windows;
using System.Windows.Input;
using DesktopPresets.App.Models;
using DesktopPresets.App.Services;
using DesktopPresets.App.Views;
using DesktopPresets.App.Win32;
using Application = System.Windows.Application;

namespace DesktopPresets.App;

/// <summary>
/// Точка входа приложения: single-instance, трей, настройки и жизненный цикл.
/// </summary>
public partial class App : Application
{
    private const string MutexName = @"Local\DesktopPresets_SingleInstance_Mutex";
    private const string ActivateEventName = @"Local\DesktopPresets_Activate_Event";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _activateEvent;
    private CancellationTokenSource? _activationListenerCts;
    private Thread? _activationListenerThread;

    private SettingsService _settingsService = null!;
    private StartupService _startupService = null!;
    private PresetRepository _presetRepository = null!;
    private PresetManager _presetManager = null!;
    private ActivationCoordinator _activationCoordinator = null!;
    private GlobalHotkeyService? _hotkeyService;
    private TrayService? _trayService;
    private AppSettings _settings = null!;
    private MainWindow? _mainWindow;
    private QuickSelectorWindow? _quickSelectorWindow;
    private SettingsWindow? _settingsWindow;
    private SnapshotWizardWindow? _snapshotWizardWindow;
    private bool _isHotkeyActivating;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            LoggingService.Error("Необработанное исключение UI", args.Exception);
            AppMessageBox.Show(
                $"Произошла непредвиденная ошибка: {args.Exception.Message}\nПодробности записаны в журнал: {LoggingService.LogFilePath}",
                "Desktop Presets — ошибка",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                LoggingService.Error("Критическое исключение домена", ex);
            }
        };

        _instanceMutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            SignalExistingInstance();
            Shutdown();
            return;
        }

        ThemeManager.ApplyDarkTheme();

        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        StartActivationListener();

        _settingsService = new SettingsService();
        _startupService = new StartupService();
        _presetRepository = new PresetRepository();
        _presetManager = new PresetManager(_presetRepository);
        _activationCoordinator = new ActivationCoordinator();

        var (loadedSettings, warning) = _settingsService.Load();
        _settings = loadedSettings;

        var presetWarnings = _presetManager.Load();

        // Синхронизируем состояние настройки с реестром при старте.
        _settings.AutoStartEnabled = _startupService.IsEnabledInRegistry();

        EnsureDefaultHotkeys();
        _hotkeyService = new GlobalHotkeyService(OnPresetHotkeyTriggered);
        RegisterHotkeys(showWarnings: false);
        _presetManager.PresetCreated += OnPresetCreated;
        _presetManager.PresetDeleted += OnPresetDeleted;

        _trayService = new TrayService(
            onOpenQuickSelector: () => ShowQuickSelector(),
            onOpenMainWindow: ShowMainWindow,
            onCreateSnapshot: OpenSnapshotWizard,
            onOpenSettings: OpenSettingsWindow,
            onExit: ExitApplication);

        var allWarnings = new List<string>();
        if (!string.IsNullOrWhiteSpace(warning))
        {
            allWarnings.Add(warning);
        }
        allWarnings.AddRange(presetWarnings);

        if (allWarnings.Count > 0)
        {
            AppMessageBox.Show(
                string.Join("\n\n", allWarnings),
                "Desktop Presets — предупреждение",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        var isAutostart = e.Args.Any(arg => string.Equals(arg, "--autostart", StringComparison.OrdinalIgnoreCase));
        LoggingService.Info($"Приложение запущено (autostart={isAutostart}, presets={_presetManager.Presets.Count}).");

        if (!isAutostart && !_settings.FirstRunStartupPromptShown)
        {
            _settings.FirstRunStartupPromptShown = true;
            _settingsService.Save(_settings);

            if (!_startupService.IsFastStartupTaskEnabled() && !_startupService.IsEnabledInRegistry())
            {
                var answer = AppMessageBox.Show(
                    "Включить быстрый запуск Desktop Presets при входе в Windows?\n\nБудет создана задача в Планировщике заданий (самый быстрый способ без 10-секундной задержки).",
                    "Быстрый запуск",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (answer == MessageBoxResult.Yes)
                {
                    var (ok, msg) = _startupService.EnableFastStartupTask();
                    if (!ok)
                    {
                        AppMessageBox.Show(msg, "Быстрый запуск", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
            }
        }
        if (isAutostart)
        {
            switch (_settings.StartupBehavior)
            {
                case StartupBehavior.ShowQuickSelector:
                    ShowQuickSelector(stayOpenUntilClosed: true);
                    break;
                case StartupBehavior.RunDefaultPreset:
                    _ = RunDefaultPresetOnStartupAsync();
                    break;
                case StartupBehavior.StayInTray:
                    break;
            }
        }
        else if (_presetManager.Presets.Count > 0)
        {
            ShowQuickSelector();
        }
        else
        {
            ShowMainWindow();
        }
    }

    private async Task RunDefaultPresetOnStartupAsync()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(_settings.DefaultPresetId))
            {
                return;
            }

            var preset = _presetManager.Presets.FirstOrDefault(p => p.Id == _settings.DefaultPresetId);
            if (preset is null)
            {
                return;
            }

            var report = await _activationCoordinator.ActivateAsync(preset, progress: null, CancellationToken.None);
            if (!report.WasCancelled && report.HasErrors)
            {
                LoggingService.Warn($"Автозапуск пресета '{preset.Name}' завершился с замечаниями.");
            }
        }
        catch (Exception ex)
        {
            LoggingService.Error("Ошибка при автозапуске пресета по умолчанию", ex);
        }
    }

    private void StartActivationListener()
    {
        _activationListenerCts = new CancellationTokenSource();
        var token = _activationListenerCts.Token;

        _activationListenerThread = new Thread(() =>
        {
            WaitHandle[] handles = [_activateEvent!, token.WaitHandle];
            while (!token.IsCancellationRequested)
            {
                var index = WaitHandle.WaitAny(handles);
                if (index == 0)
                {
                    Dispatcher.BeginInvoke(() => ShowQuickSelector());
                }
                else
                {
                    break;
                }
            }
        })
        {
            IsBackground = true,
            Name = "SingleInstanceActivationListener"
        };

        _activationListenerThread.Start();
    }

    private static void SignalExistingInstance()
    {
        try
        {
            using var existingEvent = EventWaitHandle.OpenExisting(ActivateEventName);
            existingEvent.Set();
        }
        catch
        {
            // Если первый экземпляр ещё завершается или не создал событие, просто выходим.
        }
    }

    private void ShowQuickSelector(bool stayOpenUntilClosed = false)
    {
        _quickSelectorWindow ??= new QuickSelectorWindow(_presetManager, _activationCoordinator, ShowMainWindow);

        _quickSelectorWindow.SetStayOpenUntilClosed(stayOpenUntilClosed);
        _quickSelectorWindow.RefreshButtons();
        if (!_quickSelectorWindow.IsVisible)
        {
            _quickSelectorWindow.Show();
        }

        _quickSelectorWindow.Topmost = true;
        _quickSelectorWindow.Activate();
        _quickSelectorWindow.Focus();
    }

    private void ShowMainWindow()
    {
        _mainWindow ??= new MainWindow(_presetManager, _activationCoordinator, OpenSettingsWindow, OpenSnapshotWizard, () => ShowQuickSelector());

        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }

        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }

        _mainWindow.Activate();
        _mainWindow.Topmost = true;
        _mainWindow.Topmost = false;
        _mainWindow.Focus();
    }

    private void OpenSnapshotWizard()
    {
        if (_snapshotWizardWindow is { IsVisible: true })
        {
            _snapshotWizardWindow.Activate();
            return;
        }

        _snapshotWizardWindow = new SnapshotWizardWindow();
        if (_mainWindow is { IsVisible: true })
        {
            _snapshotWizardWindow.Owner = _mainWindow;
        }

        if (_snapshotWizardWindow.ShowDialog() == true)
        {
            var created = _presetManager.CreateFromSnapshot(
                _snapshotWizardWindow.ConfirmedPresetName,
                _snapshotWizardWindow.ConfirmedDiscoveredWindows);
            _mainWindow?.RefreshPresets(created.Id);
            ShowMainWindow();
        }
        _snapshotWizardWindow = null;
    }

    private void OpenSettingsWindow()
    {
        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_settings, _settingsService, _startupService, _presetManager.Presets);
        if (_mainWindow is { IsVisible: true })
        {
            _settingsWindow.Owner = _mainWindow;
        }

        if (_settingsWindow.ShowDialog() == true)
        {
            RegisterHotkeys(showWarnings: true);
        }
        _settingsWindow = null;
    }

    private void EnsureDefaultHotkeys()
    {
        if (_settings.HotkeysInitialized)
        {
            return;
        }

        const uint ctrlAlt = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT;
        var presets = _presetManager.Presets;
        for (var i = 0; i < presets.Count && i < 12; i++)
        {
            _settings.HotkeyBindings.Add(new PresetHotkeyBinding
            {
                PresetId = presets[i].Id,
                Modifiers = ctrlAlt,
                VirtualKey = KeyInterop.VirtualKeyFromKey(Key.F1 + i)
            });
        }

        _settings.HotkeysInitialized = true;
        _settingsService.Save(_settings);
    }

    private void OnPresetCreated(Preset preset)
    {
        if (_settings.HotkeyBindings.Any(b => b.PresetId == preset.Id))
        {
            return;
        }

        const uint ctrlAlt = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT;
        for (var i = 0; i < 12; i++)
        {
            var vk = KeyInterop.VirtualKeyFromKey(Key.F1 + i);
            var alreadyUsed = _settings.HotkeyBindings.Any(b => b.Modifiers == ctrlAlt && b.VirtualKey == vk);
            if (!alreadyUsed)
            {
                _settings.HotkeyBindings.Add(new PresetHotkeyBinding
                {
                    PresetId = preset.Id,
                    Modifiers = ctrlAlt,
                    VirtualKey = vk
                });
                _settingsService.Save(_settings);
                RegisterHotkeys(showWarnings: false);
                break;
            }
        }
    }

    private void OnPresetDeleted(Preset preset)
    {
        var changed = false;
        if (_settings.HotkeyBindings.RemoveAll(b => b.PresetId == preset.Id) > 0)
        {
            changed = true;
        }

        if (string.Equals(_settings.DefaultPresetId, preset.Id, StringComparison.Ordinal))
        {
            _settings.DefaultPresetId = null;
            changed = true;
        }

        if (changed)
        {
            _settingsService.Save(_settings);
            RegisterHotkeys(showWarnings: false);
        }
    }

    private void RegisterHotkeys(bool showWarnings)
    {
        if (_hotkeyService is null)
        {
            return;
        }

        var presetNames = _presetManager.Presets.ToDictionary(p => p.Id, p => p.Name);
        var warnings = _hotkeyService.RegisterAll(_settings.HotkeyBindings, presetNames);
        if (showWarnings && warnings.Count > 0)
        {
            AppMessageBox.Show(
                string.Join("\n\n", warnings),
                "Горячие клавиши",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private async void OnPresetHotkeyTriggered(string presetId)
    {
        if (_isHotkeyActivating || _activationCoordinator.IsActivating)
        {
            return;
        }

        var preset = _presetManager.Presets.FirstOrDefault(p => p.Id == presetId);
        if (preset is null)
        {
            return;
        }

        _isHotkeyActivating = true;
        try
        {
            LoggingService.Info($"Активация пресета '{preset.Name}' по горячей клавише.");
            var report = await _activationCoordinator.ActivateAsync(preset, progress: null, CancellationToken.None);
            if (!report.WasCancelled && report.HasErrors)
            {
                var details = report.ActionResults
                    .Where(a => a.Status == ActionStepStatus.Failed)
                    .Select(a => $"• {a.Title}: {a.Message}")
                    .Concat(report.WindowResults
                        .Where(w => w.Status != WindowRestoreStatus.Restored)
                        .Select(w => $"• {w.Spec.DisplayName}: {w.Message}"));

                AppMessageBox.Show(
                    $"Пресет «{preset.Name}» выполнен с замечаниями:\n\n{string.Join("\n", details)}",
                    "Desktop Presets",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            LoggingService.Error("Ошибка при активации пресета по горячей клавише", ex);
            AppMessageBox.Show(
                $"Ошибка при запуске пресета «{preset.Name}»: {ex.Message}",
                "Desktop Presets — ошибка",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _isHotkeyActivating = false;
        }
    }

    private void ExitApplication()
    {
        LoggingService.Info("Завершение работы приложения.");
        _activationListenerCts?.Cancel();
        _activationListenerThread?.Join(500);
        _hotkeyService?.Dispose();
        _hotkeyService = null;
        _trayService?.Dispose();
        _trayService = null;

        _quickSelectorWindow?.Close();
        _mainWindow?.AllowClose();
        _mainWindow?.Close();

        _activateEvent?.Dispose();
        _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();

        Shutdown();
    }
}

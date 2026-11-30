using System.Drawing;
using System.IO;
using System.Windows;
using ClipboardVault.App.Views;
using ClipboardVault.Core.Hotkeys;
using ClipboardVault.Core.Services;
using ClipboardVault.Core.Vault;
using ClipboardVault.Infrastructure.Hotkeys;
using ClipboardVault.Infrastructure.Services;
using ClipboardVault.Infrastructure.Tray;
using ClipboardVault.Infrastructure.Vault;

namespace ClipboardVault.App.Services;

/// <summary>
/// Управляет жизненным циклом приложения: single-instance, треем, горячими клавишами и разблокировкой хранилища.
/// </summary>
public sealed class AppBootstrapper : IDisposable
{
    private const int VkC = 0x43;
    private const int VkV = 0x56;

    private readonly Application _application;
    private readonly ISingleInstanceService _singleInstanceService;
    private readonly ITrayService _trayService;
    private readonly IHotkeyService _hotkeyService;
    private readonly IVaultKeyManager _vaultKeyManager;
    private MainWindow? _mainWindow;
    private bool _isShuttingDown;
    private bool _isUnlockDialogOpen;

    public AppBootstrapper(Application application)
    {
        _application = application;
        _singleInstanceService = new SingleInstanceService();
        _trayService = new WindowsTrayService(LoadTrayIcon);
        _hotkeyService = new GlobalHotkeyService();
        _vaultKeyManager = new VaultKeyManager();
    }

    public bool Start()
    {
        if (!_singleInstanceService.TryAcquirePrimaryInstance())
        {
            _singleInstanceService.SignalPrimaryInstance();
            return false;
        }

        _singleInstanceService.SecondInstanceSignaled += (_, _) =>
            _application.Dispatcher.BeginInvoke(() => OpenOrUnlock(showWindowOnSuccess: true));

        _trayService.OpenRequested += (_, _) =>
            _application.Dispatcher.BeginInvoke(() => OpenOrUnlock(showWindowOnSuccess: true));

        _trayService.SettingsRequested += (_, _) =>
            _application.Dispatcher.BeginInvoke(() =>
                AppMessageBox.Show(
                    "Настройки",
                    "Экран настроек будет реализован на этапе 7.",
                    AppMessageKind.Info,
                    _mainWindow));

        _trayService.LockOrUnlockRequested += (_, _) =>
            _application.Dispatcher.BeginInvoke(OnLockOrUnlockRequested);

        _trayService.ExitRequested += (_, _) =>
            _application.Dispatcher.BeginInvoke(Shutdown);

        _trayService.Initialize("Clipboard Vault");

        _hotkeyService.HotkeyPressed += OnHotkeyPressed;
        RegisterDefaultHotkeys();

        OpenOrUnlock(showWindowOnSuccess: true);
        return true;
    }

    private void OnLockOrUnlockRequested()
    {
        if (_vaultKeyManager.IsUnlocked)
        {
            _vaultKeyManager.Lock();
            _mainWindow?.Hide();
            UpdateTrayVaultState();
            _trayService.ShowNotification("Clipboard Vault", "Хранилище заблокировано.");
            return;
        }

        OpenOrUnlock(showWindowOnSuccess: true);
    }

    private void OpenOrUnlock(bool showWindowOnSuccess)
    {
        if (_isShuttingDown || _isUnlockDialogOpen)
        {
            return;
        }

        if (_vaultKeyManager.IsUnlocked)
        {
            UpdateTrayVaultState();
            if (showWindowOnSuccess)
            {
                ShowMainWindow();
            }

            return;
        }

        _isUnlockDialogOpen = true;
        try
        {
            while (!_vaultKeyManager.IsUnlocked && !_isShuttingDown)
            {
                if (!_vaultKeyManager.IsVaultInitialized)
                {
                    var setupWindow = new VaultSetupWindow(_vaultKeyManager);
                    bool? setupResult = setupWindow.ShowDialog();
                    if (setupResult != true)
                    {
                        break;
                    }

                    continue;
                }

                VaultProtectionMode? mode = _vaultKeyManager.ProtectionMode;
                if (mode == VaultProtectionMode.DpapiCurrentUser)
                {
                    VaultUnlockResult dpapiResult = _vaultKeyManager.TryUnlockWithDpapi();
                    if (dpapiResult.Status == VaultUnlockStatus.Success)
                    {
                        break;
                    }

                    bool reset = AppMessageBox.Confirm(
                        "Ошибка хранилища",
                        (dpapiResult.ErrorMessage ?? "Не удалось открыть хранилище.") +
                        "\n\nСбросить повреждённое хранилище и создать новое?",
                        confirmText: "Сбросить",
                        cancelText: "Отмена",
                        kind: AppMessageKind.Error,
                        isDangerConfirm: true);

                    if (reset)
                    {
                        _vaultKeyManager.ResetVault();
                        continue;
                    }

                    break;
                }

                if (mode == VaultProtectionMode.Password)
                {
                    var unlockWindow = new VaultUnlockWindow(_vaultKeyManager);
                    bool? unlockResult = unlockWindow.ShowDialog();
                    if (unlockResult == true)
                    {
                        break;
                    }

                    if (unlockWindow.ResetRequested)
                    {
                        continue;
                    }

                    break;
                }

                // Неизвестный или повреждённый формат
                bool resetCorrupted = AppMessageBox.Confirm(
                    "Повреждённое хранилище",
                    "Не удалось определить режим защиты хранилища.\n\nСбросить хранилище и создать новое?",
                    confirmText: "Сбросить",
                    cancelText: "Отмена",
                    kind: AppMessageKind.Error,
                    isDangerConfirm: true);

                if (resetCorrupted)
                {
                    _vaultKeyManager.ResetVault();
                    continue;
                }

                break;
            }
        }
        finally
        {
            _isUnlockDialogOpen = false;
            UpdateTrayVaultState();
        }

        if (_vaultKeyManager.IsUnlocked && showWindowOnSuccess)
        {
            ShowMainWindow();
        }
    }

    private void UpdateTrayVaultState()
    {
        bool isPasswordMode = _vaultKeyManager.IsVaultInitialized &&
                              _vaultKeyManager.ProtectionMode == VaultProtectionMode.Password;
        _trayService.SetVaultState(isPasswordMode, _vaultKeyManager.IsUnlocked);
    }

    private void RegisterDefaultHotkeys()
    {
        var bindings = new Dictionary<HotkeyAction, HotkeyGesture>
        {
            [HotkeyAction.SaveClipboard] = new(HotkeyModifiers.Alt, VkC, "Alt+C"),
            [HotkeyAction.PasteLatest] = new(HotkeyModifiers.Alt, VkV, "Alt+V"),
            [HotkeyAction.OpenHistory] = new(HotkeyModifiers.Win | HotkeyModifiers.Alt, VkV, "Win+Alt+V")
        };

        IReadOnlyList<HotkeyRegistrationResult> results = _hotkeyService.RegisterAll(bindings);
        var errors = results.Where(r => !r.Success).Select(r => r.ErrorMessage).Where(m => m is not null).ToList();

        if (errors.Count > 0)
        {
            string message = "Не удалось зарегистрировать некоторые горячие клавиши:\n\n• "
                + string.Join("\n• ", errors)
                + "\n\nПереназначение сочетаний будет доступно в настройках на этапе 7.";
            AppMessageBox.Show("Конфликт горячих клавиш", message, AppMessageKind.Warning);
        }
    }

    private void OnHotkeyPressed(object? sender, HotkeyAction action)
    {
        _application.Dispatcher.BeginInvoke(() =>
        {
            if (!_vaultKeyManager.IsUnlocked)
            {
                OpenOrUnlock(showWindowOnSuccess: action == HotkeyAction.OpenHistory);
                if (!_vaultKeyManager.IsUnlocked)
                {
                    return;
                }
            }

            switch (action)
            {
                case HotkeyAction.SaveClipboard:
                    _trayService.ShowNotification(
                        "Clipboard Vault",
                        "Нажато Alt+C (сохранение в историю будет добавлено на этапе 3).");
                    break;
                case HotkeyAction.PasteLatest:
                    _trayService.ShowNotification(
                        "Clipboard Vault",
                        "Нажато Alt+V (вставка из истории будет добавлена на этапе 3).");
                    break;
                case HotkeyAction.OpenHistory:
                    ShowMainWindow();
                    break;
            }
        });
    }

    private void ShowMainWindow()
    {
        if (_isShuttingDown)
        {
            return;
        }

        if (_mainWindow is null)
        {
            _mainWindow = new MainWindow();
            _application.MainWindow = _mainWindow;
        }

        _mainWindow.UpdateVaultStatus(
            _vaultKeyManager.IsUnlocked,
            _vaultKeyManager.ProtectionMode,
            VaultStoragePaths.VaultDirectory);

        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }

        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }

        _mainWindow.Activate();
    }

    public void Shutdown()
    {
        if (_isShuttingDown)
        {
            return;
        }

        _isShuttingDown = true;

        if (_mainWindow is not null)
        {
            _mainWindow.AllowClose = true;
            _mainWindow.Close();
        }

        Dispose();
        _application.Shutdown();
    }

    public void Dispose()
    {
        _hotkeyService.Dispose();
        _trayService.Dispose();
        _vaultKeyManager.Dispose();
        _singleInstanceService.Dispose();
    }

    private static Icon? LoadTrayIcon()
    {
        try
        {
            var resourceInfo = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (resourceInfo is null)
            {
                return null;
            }

            using Stream stream = resourceInfo.Stream;
            return new Icon(stream);
        }
        catch
        {
            return null;
        }
    }
}

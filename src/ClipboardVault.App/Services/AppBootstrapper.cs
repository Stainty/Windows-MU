using System.Drawing;
using System.IO;
using System.Windows;
using ClipboardVault.App.Views;
using ClipboardVault.Core.History;
using ClipboardVault.Core.Hotkeys;
using ClipboardVault.Core.Services;
using ClipboardVault.Core.Vault;
using ClipboardVault.Infrastructure.Hotkeys;
using ClipboardVault.Infrastructure.Services;
using ClipboardVault.Infrastructure.Tray;
using ClipboardVault.Infrastructure.Vault;

namespace ClipboardVault.App.Services;

/// <summary>
/// Управляет жизненным циклом приложения: single-instance, треем, горячими клавишами, хранилищем и историей.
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
    private readonly HistoryService _historyService;
    private readonly IClipboardService _clipboardService;
    private readonly IForegroundWindowService _foregroundWindowService;
    private readonly ITemporaryFileService _temporaryFileService;
    private MainWindow? _mainWindow;
    private HistoryWindow? _historyWindow;
    private bool _isShuttingDown;
    private bool _isUnlockDialogOpen;

    public AppBootstrapper(Application application)
    {
        _application = application;
        _singleInstanceService = new SingleInstanceService();
        _trayService = new WindowsTrayService(LoadTrayIcon);
        _hotkeyService = new GlobalHotkeyService();
        _vaultKeyManager = new VaultKeyManager();
        var crypto = new AeadVaultCrypto();
        var repository = new VaultFileRepository(crypto);
        _historyService = new HistoryService(_vaultKeyManager, repository);
        _clipboardService = new WindowsClipboardService();
        _foregroundWindowService = new ForegroundWindowService();
        _temporaryFileService = new TemporaryFileService(_clipboardService);
    }

    public bool Start()
    {
        if (!_singleInstanceService.TryAcquirePrimaryInstance())
        {
            _singleInstanceService.SignalPrimaryInstance();
            return false;
        }

        _temporaryFileService.CleanupStaleDirectoriesOnStartup(_clipboardService.TryGetCurrentFileDropPaths());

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
            _historyService.ClearInMemory();
            _historyWindow?.ClearHistoryView();
            _historyWindow?.Hide();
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
            EnsureHistoryLoaded();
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

        if (_vaultKeyManager.IsUnlocked)
        {
            EnsureHistoryLoaded();
            if (showWindowOnSuccess)
            {
                ShowMainWindow();
            }
        }
    }

    private void EnsureHistoryLoaded()
    {
        try
        {
            _historyService.Load();
        }
        catch (Exception ex)
        {
            AppMessageBox.Show(
                "Ошибка чтения истории",
                $"Не удалось загрузить индекс истории: {ex.Message}",
                AppMessageKind.Error,
                _mainWindow);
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
        IntPtr targetWindow = action is HotkeyAction.PasteLatest or HotkeyAction.OpenHistory
            ? _foregroundWindowService.GetCurrentForegroundWindow()
            : IntPtr.Zero;

        _application.Dispatcher.BeginInvoke(async () =>
        {
            if (!_vaultKeyManager.IsUnlocked)
            {
                OpenOrUnlock(showWindowOnSuccess: false);
                if (!_vaultKeyManager.IsUnlocked)
                {
                    _trayService.ShowNotification(
                        "Clipboard Vault",
                        "Хранилище заблокировано.",
                        isError: true);
                    return;
                }
            }

            switch (action)
            {
                case HotkeyAction.SaveClipboard:
                    await HandleCopyAndSaveAsync();
                    break;
                case HotkeyAction.PasteLatest:
                    await HandlePasteLatestAsync(targetWindow);
                    break;
                case HotkeyAction.OpenHistory:
                    ShowHistoryWindow(targetWindow);
                    break;
            }
        });
    }

    private async Task HandleCopyAndSaveAsync()
    {
        bool copied = await Task.Run(() => _foregroundWindowService.CopySelection());
        if (!copied)
        {
            _trayService.ShowNotification(
                "Clipboard Vault",
                "Ничего не выделено или активное приложение не обновило буфер обмена.",
                isError: true);
            return;
        }

        ClipboardContentReadResult readResult = _clipboardService.TryGetContent();
        if (readResult.Status != ClipboardReadStatus.Success)
        {
            _trayService.ShowNotification(
                "Clipboard Vault",
                readResult.ErrorMessage ?? "Не удалось прочитать буфер обмена.",
                isError: true);
            return;
        }

        try
        {
            SaveEntryResult saveResult;
            if (readResult.Kind == ClipboardContentKind.FileGroup && readResult.FilePaths is not null)
            {
                saveResult = await _historyService.SaveFileGroupAsync(readResult.FilePaths);
                RefreshViewsIfCreated();
                string message = saveResult.MovedExistingToTop
                    ? "Группа файлов уже есть в истории — перемещена наверх."
                    : $"Сохранено файлов: {saveResult.Entry.Files.Count} ({saveResult.Entry.PayloadSizeBytes} Б).";
                _trayService.ShowNotification("Clipboard Vault", message);
            }
            else if (readResult.Kind == ClipboardContentKind.Text && readResult.Text is not null)
            {
                saveResult = _historyService.SaveText(readResult.Text);
                RefreshViewsIfCreated();
                string message = saveResult.MovedExistingToTop
                    ? "Запись уже есть в истории — перемещена наверх."
                    : $"Выделение сохранено в историю ({saveResult.Entry.PayloadSizeBytes} Б).";
                _trayService.ShowNotification("Clipboard Vault", message);
            }
        }
        catch (Exception ex)
        {
            _trayService.ShowNotification(
                "Ошибка сохранения",
                $"Не удалось сохранить запись: {ex.Message}",
                isError: true);
        }
    }

    private async Task HandlePasteLatestAsync(IntPtr targetWindow)
    {
        ClipboardEntry? latest = _historyService.GetLatestEntry();
        if (latest is null)
        {
            _trayService.ShowNotification(
                "Clipboard Vault",
                "История пуста — нечего вставлять.",
                isError: true);
            return;
        }

        await PasteEntryToTargetAsync(latest, targetWindow);
    }

    private async Task PasteEntryToTargetAsync(ClipboardEntry entry, IntPtr targetWindow)
    {
        bool prepared = await PrepareEntryInClipboardAsync(entry, showModalErrorOwner: null);
        if (!prepared)
        {
            return;
        }

        await Task.Run(() =>
        {
            bool pasted = _foregroundWindowService.RestoreFocusAndPaste(targetWindow);
            if (!pasted)
            {
                _application.Dispatcher.BeginInvoke(() =>
                    _trayService.ShowNotification(
                        "Clipboard Vault",
                        "Не удалось отправить вставку в активное окно.",
                        isError: true));
            }
        });
    }

    private async Task<bool> PrepareEntryInClipboardAsync(ClipboardEntry entry, Window? showModalErrorOwner)
    {
        if (entry.Type == ClipboardEntryType.FileGroup)
        {
            string? stagingDir = null;
            try
            {
                stagingDir = _temporaryFileService.CreateStagingDirectory();
                IReadOnlyList<string> tempPaths = await _historyService.DecryptFileGroupToDirectoryAsync(entry, stagingDir);

                ClipboardWriteResult writeResult = _clipboardService.TrySetFileDropList(tempPaths);
                if (!writeResult.Success)
                {
                    TryDeleteDirectoryBestEffort(stagingDir);
                    ShowClipboardError(writeResult.ErrorMessage ?? "Не удалось поместить файлы в буфер обмена.", showModalErrorOwner);
                    return false;
                }

                _temporaryFileService.TrackActiveStagingDirectory(stagingDir);
                return true;
            }
            catch (Exception ex)
            {
                if (stagingDir is not null)
                {
                    TryDeleteDirectoryBestEffort(stagingDir);
                }

                ShowClipboardError($"Не удалось расшифровать файлы: {ex.Message}", showModalErrorOwner);
                return false;
            }
        }

        string text;
        try
        {
            text = _historyService.LoadTextContent(entry);
        }
        catch (Exception ex)
        {
            ShowClipboardError($"Не удалось расшифровать запись: {ex.Message}", showModalErrorOwner);
            return false;
        }

        ClipboardWriteResult textWriteResult = _clipboardService.TrySetText(text);
        if (!textWriteResult.Success)
        {
            ShowClipboardError(textWriteResult.ErrorMessage ?? "Не удалось поместить текст в буфер обмена.", showModalErrorOwner);
            return false;
        }

        return true;
    }

    private void ShowClipboardError(string message, Window? modalOwner)
    {
        if (modalOwner is { IsVisible: true })
        {
            AppMessageBox.Show("Ошибка буфера обмена", message, AppMessageKind.Error, modalOwner);
        }
        else
        {
            _trayService.ShowNotification("Clipboard Vault", message, isError: true);
        }
    }

    private static void TryDeleteDirectoryBestEffort(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Очистка при ошибке расшифровки — best-effort.
        }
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
            _mainWindow.ConfigureHandlers(() => ShowHistoryWindow(IntPtr.Zero));
            _application.MainWindow = _mainWindow;
        }

        RefreshViewsIfCreated();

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

    private void ShowHistoryWindow(IntPtr targetWindow)
    {
        if (_isShuttingDown)
        {
            return;
        }

        EnsureHistoryLoaded();

        if (_historyWindow is null)
        {
            _historyWindow = new HistoryWindow();
            _historyWindow.ConfigureHandlers(
                query => _historyService.Search(query),
                entry => _historyService.LoadTextContent(entry),
                entry => PrepareEntryInClipboardAsync(entry, _historyWindow),
                PasteEntryToTargetAsync,
                (id, newText) =>
                {
                    _historyService.UpdateText(id, newText);
                    RefreshMainWindowOnly();
                },
                id =>
                {
                    _historyService.TogglePin(id);
                    RefreshMainWindowOnly();
                },
                id =>
                {
                    _historyService.DeleteEntry(id);
                    RefreshMainWindowOnly();
                },
                () =>
                {
                    _historyService.ClearAll();
                    RefreshMainWindowOnly();
                });
        }

        _historyWindow.ShowForTarget(targetWindow, _historyService.Entries);
    }

    private void RefreshMainWindowOnly()
    {
        IReadOnlyList<ClipboardEntry> entries = _historyService.Entries;
        _mainWindow?.UpdateVaultStatus(
            _vaultKeyManager.IsUnlocked,
            _vaultKeyManager.ProtectionMode,
            entries.Count,
            VaultStoragePaths.VaultDirectory);
    }

    private void RefreshViewsIfCreated()
    {
        IReadOnlyList<ClipboardEntry> entries = _historyService.Entries;
        _mainWindow?.UpdateVaultStatus(
            _vaultKeyManager.IsUnlocked,
            _vaultKeyManager.ProtectionMode,
            entries.Count,
            VaultStoragePaths.VaultDirectory);

        if (_historyWindow is { IsVisible: true })
        {
            _historyWindow.RefreshCurrentFilter();
        }
    }

    public void Shutdown()
    {
        if (_isShuttingDown)
        {
            return;
        }

        _isShuttingDown = true;

        if (_historyWindow is not null)
        {
            _historyWindow.AllowClose = true;
            _historyWindow.Close();
        }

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
        _temporaryFileService.Dispose();
        _historyService.ClearInMemory();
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

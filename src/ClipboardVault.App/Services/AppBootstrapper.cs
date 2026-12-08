using System.Drawing;
using System.IO;
using System.Windows;
using ClipboardVault.App.Views;
using ClipboardVault.Core.History;
using ClipboardVault.Core.Hotkeys;
using ClipboardVault.Core.Services;
using ClipboardVault.Core.Settings;
using ClipboardVault.Core.Vault;
using ClipboardVault.Infrastructure.Hotkeys;
using ClipboardVault.Infrastructure.Services;
using ClipboardVault.Infrastructure.Settings;
using ClipboardVault.Infrastructure.Tray;
using ClipboardVault.Infrastructure.Vault;

namespace ClipboardVault.App.Services;

/// <summary>
/// Управляет жизненным циклом приложения: single-instance, треем, горячими клавишами, хранилищем и историей.
/// </summary>
public sealed class AppBootstrapper : IDisposable
{
    private readonly Application _application;
    private readonly ISingleInstanceService _singleInstanceService;
    private readonly ITrayService _trayService;
    private readonly IHotkeyService _hotkeyService;
    private readonly IVaultKeyManager _vaultKeyManager;
    private readonly HistoryService _historyService;
    private readonly IClipboardService _clipboardService;
    private readonly IForegroundWindowService _foregroundWindowService;
    private readonly ITemporaryFileService _temporaryFileService;
    private readonly ISettingsStore _settingsStore;
    private readonly IAutostartService _autostartService;
    private AppSettings _settings;
    private MainWindow? _mainWindow;
    private HistoryWindow? _historyWindow;
    private QuickClipboardWindow? _quickClipboardWindow;
    private SettingsWindow? _settingsWindow;
    private Window? _activeModalDialog;
    private bool _isShuttingDown;
    private bool _isUnlockDialogOpen;
    private bool _isCopyOrPasteBusy;

    public AppBootstrapper(Application application)
    {
        _application = application;
        _singleInstanceService = new SingleInstanceService();
        _trayService = new WindowsTrayService(LoadTrayIcon);
        _hotkeyService = new GlobalHotkeyService();

        var crypto = new AeadVaultCrypto();
        _vaultKeyManager = new VaultKeyManager(crypto);
        var repository = new VaultFileRepository(crypto);
        _historyService = new HistoryService(_vaultKeyManager, repository, SafeDiagnosticLogger.Instance);
        _clipboardService = new WindowsClipboardService();
        _foregroundWindowService = new ForegroundWindowService();
        _temporaryFileService = new TemporaryFileService(_clipboardService);
        _settingsStore = new JsonSettingsStore();
        _autostartService = new WindowsAutostartService();
        _settings = _settingsStore.Load();
        _historyService.SetStorageLimitBytes(_settings.MaxStorageBytes);
    }

    public bool Start()
    {
        if (!_singleInstanceService.TryAcquirePrimaryInstance())
        {
            _singleInstanceService.SignalPrimaryInstance();
            return false;
        }

        _clipboardService.TryGetCurrentFileDropPaths(out IReadOnlyList<string>? currentDropPaths);
        _temporaryFileService.CleanupStaleDirectoriesOnStartup(currentDropPaths);

        _singleInstanceService.SecondInstanceSignaled += (_, _) =>
            _application.Dispatcher.BeginInvoke(() => OpenOrUnlock(showWindowOnSuccess: true));

        _trayService.OpenRequested += (_, _) =>
            _application.Dispatcher.BeginInvoke(() => OpenOrUnlock(showWindowOnSuccess: true));

        _trayService.SettingsRequested += (_, _) =>
            _application.Dispatcher.BeginInvoke(ShowSettingsWindow);

        _trayService.LockOrUnlockRequested += (_, _) =>
            _application.Dispatcher.BeginInvoke(OnLockOrUnlockRequested);

        _trayService.ExitRequested += (_, _) =>
            _application.Dispatcher.BeginInvoke(Shutdown);

        _trayService.Initialize("Clipboard Vault");

        _hotkeyService.HotkeyPressed += OnHotkeyPressed;
        RegisterHotkeysFromSettings(showWarningOnConflict: true);

        bool isAutostart = Environment.GetCommandLineArgs()
            .Any(arg => string.Equals(arg, "--autostart", StringComparison.OrdinalIgnoreCase));
        OpenOrUnlock(showWindowOnSuccess: !isAutostart);
        return true;
    }

    private void OnLockOrUnlockRequested()
    {
        if (_isUnlockDialogOpen)
        {
            _activeModalDialog?.Activate();
            return;
        }

        if (_vaultKeyManager.IsUnlocked)
        {
            _vaultKeyManager.Lock();
            _historyService.ClearInMemory();
            _temporaryFileService.CleanupAllOnLockOrExit();
            _historyWindow?.ClearHistoryView();
            _historyWindow?.Hide();
            _quickClipboardWindow?.Hide();
            _mainWindow?.Hide();
            UpdateTrayVaultState();
            _trayService.ShowNotification("Clipboard Vault", "Хранилище заблокировано.");
            return;
        }

        OpenOrUnlock(showWindowOnSuccess: true);
    }

    private void OpenOrUnlock(bool showWindowOnSuccess)
    {
        if (_isShuttingDown)
        {
            return;
        }

        if (_isUnlockDialogOpen)
        {
            _activeModalDialog?.Activate();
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
                    bool? setupResult = ShowModalTracked(setupWindow);
                    if (setupResult != true)
                    {
                        break;
                    }

                    continue;
                }

                _vaultKeyManager.TryGetProtectionMode(out VaultProtectionMode? mode, out bool modeIoError);
                if (modeIoError)
                {
                    bool retry = AppMessageBox.Confirm(
                        "Хранилище временно занято",
                        "Файл конфигурации хранилища временно занят другим процессом.\n\nПовторить попытку открытия?",
                        confirmText: "Повторить",
                        cancelText: "Отмена",
                        kind: AppMessageKind.Warning,
                        onDialogStateChanged: SetTrackedModal);

                    if (retry)
                    {
                        continue;
                    }

                    break;
                }

                if (mode == VaultProtectionMode.DpapiCurrentUser)
                {
                    VaultUnlockResult dpapiResult = _vaultKeyManager.TryUnlockWithDpapi();
                    if (dpapiResult.Status == VaultUnlockStatus.Success)
                    {
                        break;
                    }

                    if (dpapiResult.Status == VaultUnlockStatus.IoError)
                    {
                        bool retry = AppMessageBox.Confirm(
                            "Хранилище временно занято",
                            dpapiResult.ErrorMessage ?? "Файл конфигурации хранилища временно недоступен.",
                            confirmText: "Повторить",
                            cancelText: "Отмена",
                            kind: AppMessageKind.Warning,
                            onDialogStateChanged: SetTrackedModal);

                        if (retry)
                        {
                            continue;
                        }

                        break;
                    }

                    bool reset = AppMessageBox.Confirm(
                        "Ошибка хранилища",
                        (dpapiResult.ErrorMessage ?? "Не удалось открыть хранилище.") +
                        "\n\nСбросить повреждённое хранилище и создать новое?",
                        confirmText: "Сбросить",
                        cancelText: "Отмена",
                        kind: AppMessageKind.Error,
                        isDangerConfirm: true,
                        onDialogStateChanged: SetTrackedModal);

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
                    bool? unlockResult = ShowModalTracked(unlockWindow);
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
                    isDangerConfirm: true,
                    onDialogStateChanged: SetTrackedModal);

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
            _activeModalDialog = null;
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

    private void SetTrackedModal(Window? dialog)
    {
        _activeModalDialog = dialog;
    }

    private bool? ShowModalTracked(Window dialog)
    {
        _activeModalDialog = dialog;
        try
        {
            return dialog.ShowDialog();
        }
        finally
        {
            if (ReferenceEquals(_activeModalDialog, dialog))
            {
                _activeModalDialog = null;
            }
        }
    }

    private void EnsureHistoryLoaded()
    {
        if (_historyService.IsLoaded)
        {
            return;
        }

        try
        {
            _historyService.Load();
        }
        catch (Exception ex)
        {
            SafeDiagnosticLogger.LogError("history-load", ex);
            AppMessageBox.Show(
                "Ошибка чтения истории",
                $"Не удалось загрузить индекс истории: {ex.Message}",
                AppMessageKind.Error,
                _mainWindow,
                SetTrackedModal);
        }
    }

    private void UpdateTrayVaultState()
    {
        bool isPasswordMode = _vaultKeyManager.IsVaultInitialized &&
                              _vaultKeyManager.ProtectionMode == VaultProtectionMode.Password;
        _trayService.SetVaultState(isPasswordMode, _vaultKeyManager.IsUnlocked);
    }

    private IReadOnlyList<HotkeyRegistrationResult> RegisterHotkeysFromSettings(bool showWarningOnConflict)
    {
        IReadOnlyList<HotkeyRegistrationResult> results = _hotkeyService.RegisterAll(_settings.ToHotkeyBindings());
        if (showWarningOnConflict)
        {
            var errors = results.Where(r => !r.Success).Select(r => r.ErrorMessage).Where(m => m is not null).ToList();
            if (errors.Count > 0)
            {
                string message = "Не удалось зарегистрировать некоторые горячие клавиши:\n\n• "
                    + string.Join("\n• ", errors)
                    + "\n\nВы можете переназначить сочетания в окне «Настройки».";
                AppMessageBox.Show("Конфликт горячих клавиш", message, AppMessageKind.Warning, onDialogStateChanged: SetTrackedModal);
            }
        }

        return results;
    }

    private void ShowSettingsWindow()
    {
        if (_isShuttingDown || _isUnlockDialogOpen)
        {
            _activeModalDialog?.Activate();
            return;
        }

        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        StorageUsageInfo usage = _vaultKeyManager.IsUnlocked
            ? _historyService.GetStorageUsage()
            : new StorageUsageInfo(0, 0, _settings.MaxStorageBytes);

        _settingsWindow = new SettingsWindow(
            _settings,
            usage,
            _vaultKeyManager,
            _autostartService,
            ApplyUpdatedSettings,
            () =>
            {
                UpdateTrayVaultState();
                RefreshMainWindowOnly();
            });

        if (_mainWindow is { IsVisible: true })
        {
            _settingsWindow.Owner = _mainWindow;
            _settingsWindow.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        _hotkeyService.UnregisterAll();
        bool? saved = false;
        try
        {
            saved = ShowModalTracked(_settingsWindow);
        }
        finally
        {
            _settingsWindow = null;
            if (saved != true && !_isShuttingDown)
            {
                RegisterHotkeysFromSettings(showWarningOnConflict: false);
            }
        }
    }

    private IReadOnlyList<HotkeyRegistrationResult> ApplyUpdatedSettings(AppSettings updated)
    {
        IReadOnlyList<HotkeyRegistrationResult> regResults = _hotkeyService.RegisterAll(updated.ToHotkeyBindings());
        if (regResults.Any(r => !r.Success))
        {
            _hotkeyService.UnregisterAll();
            return regResults;
        }

        _settings = updated;
        _settingsStore.Save(_settings);
        _historyService.SetStorageLimitBytes(_settings.MaxStorageBytes);
        _historyWindow?.SetSaveHotkeyDisplay(_settings.SaveClipboardHotkey.DisplayName);
        RefreshMainWindowOnly();
        return regResults;
    }

    private void OnHotkeyPressed(object? sender, HotkeyAction action)
    {
        IntPtr targetWindow = action is HotkeyAction.PasteLatest or HotkeyAction.OpenHistory or HotkeyAction.OpenQuickClipboard
            ? _foregroundWindowService.GetCurrentForegroundWindow()
            : IntPtr.Zero;

        _application.Dispatcher.BeginInvoke(async () =>
        {
            if (_isShuttingDown || _isUnlockDialogOpen || _settingsWindow is { IsVisible: true })
            {
                return;
            }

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
                    if (_isCopyOrPasteBusy)
                    {
                        return;
                    }

                    _isCopyOrPasteBusy = true;
                    try
                    {
                        await HandleCopyAndSaveAsync();
                    }
                    finally
                    {
                        _isCopyOrPasteBusy = false;
                    }
                    break;

                case HotkeyAction.PasteLatest:
                    if (_isCopyOrPasteBusy)
                    {
                        return;
                    }

                    _isCopyOrPasteBusy = true;
                    try
                    {
                        await HandlePasteLatestAsync(targetWindow);
                    }
                    finally
                    {
                        _isCopyOrPasteBusy = false;
                    }
                    break;

                case HotkeyAction.OpenHistory:
                    ShowHistoryWindow(targetWindow);
                    break;

                case HotkeyAction.OpenQuickClipboard:
                    ShowQuickClipboardWindow(targetWindow);
                    break;
            }
        });
    }

    private async Task HandleCopyAndSaveAsync()
    {
        CopySelectionOutcome copyOutcome = await Task.Run(() => _foregroundWindowService.CopySelection());
        if (copyOutcome == CopySelectionOutcome.Failed)
        {
            _trayService.ShowNotification(
                "Clipboard Vault",
                "Не удалось выполнить копирование в активном окне.",
                isError: true);
            return;
        }

        ClipboardContentReadResult readResult = _clipboardService.TryGetContent();
        if (readResult.Status != ClipboardReadStatus.Success)
        {
            string emptyOrError = copyOutcome == CopySelectionOutcome.FallbackExistingClipboard &&
                                  readResult.Status == ClipboardReadStatus.Empty
                ? "Ничего не выделено и буфер обмена пуст."
                : readResult.ErrorMessage ?? "Не удалось прочитать буфер обмена.";

            _trayService.ShowNotification("Clipboard Vault", emptyOrError, isError: true);
            return;
        }

        try
        {
            SaveEntryResult saveResult;
            if (readResult.Kind == ClipboardContentKind.FileGroup && readResult.FilePaths is not null)
            {
                saveResult = await _historyService.SaveFileGroupAsync(readResult.FilePaths);
                await RefreshViewsIfCreatedAsync();
                string message = saveResult.MovedExistingToTop
                    ? "Группа файлов уже есть в истории — перемещена наверх."
                    : $"Сохранено файлов: {saveResult.Entry.Files.Count} ({saveResult.Entry.PayloadSizeBytes} Б).";
                _trayService.ShowNotification("Clipboard Vault", message);
            }
            else if (readResult.Kind == ClipboardContentKind.Text && readResult.Text is not null)
            {
                saveResult = _historyService.SaveText(readResult.Text);
                await RefreshViewsIfCreatedAsync();
                string message = saveResult.MovedExistingToTop
                    ? "Запись уже есть в истории — перемещена наверх."
                    : $"Выделение сохранено в историю ({saveResult.Entry.PayloadSizeBytes} Б).";
                _trayService.ShowNotification("Clipboard Vault", message);
            }
        }
        catch (OperationCanceledException)
        {
            _trayService.ShowNotification("Clipboard Vault", "Сохранение отменено из-за блокировки хранилища.", isError: true);
        }
        catch (Exception ex)
        {
            SafeDiagnosticLogger.LogError("copy-and-save", ex);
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

        // Возвращаем фокус целевому окну на UI-потоке, затем отправляем Ctrl+V.
        bool activated = _foregroundWindowService.ActivateTargetWindow(targetWindow);
        if (!activated)
        {
            _trayService.ShowNotification(
                "Clipboard Vault",
                "Не удалось активировать целевое окно для вставки.",
                isError: true);
            return;
        }

        await Task.Run(() =>
        {
            bool pasted = _foregroundWindowService.SendPasteShortcut();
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
                SafeDiagnosticLogger.LogError("prepare-filegroup-clipboard", ex);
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
            SafeDiagnosticLogger.LogError("prepare-text-clipboard", ex);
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
            _mainWindow.ConfigureHandlers(
                () => ShowHistoryWindow(IntPtr.Zero),
                ShowSettingsWindow);
            _application.MainWindow = _mainWindow;
        }

        RefreshMainWindowOnly();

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
                (query, ct) => _historyService.SearchAsync(query, ct),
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

        _historyWindow.SetSaveHotkeyDisplay(_settings.SaveClipboardHotkey.DisplayName);
        _historyWindow.ShowForTarget(targetWindow, _historyService.Entries);
    }

    private void ShowQuickClipboardWindow(IntPtr targetWindow)
    {
        if (_isShuttingDown)
        {
            return;
        }

        EnsureHistoryLoaded();

        if (_quickClipboardWindow is null)
        {
            _quickClipboardWindow = new QuickClipboardWindow();
            _quickClipboardWindow.ConfigureHandler(PasteEntryToTargetAsync);
        }

        _quickClipboardWindow.ShowNearCursor(targetWindow, _historyService.Entries);
    }

    private void RefreshMainWindowOnly()
    {
        IReadOnlyList<ClipboardEntry> entries = _historyService.Entries;
        _mainWindow?.UpdateVaultStatus(
            _vaultKeyManager.IsUnlocked,
            _vaultKeyManager.ProtectionMode,
            entries.Count,
            _historyService.GetStorageUsage(),
            _settings,
            VaultStoragePaths.VaultDirectory);
    }

    private async Task RefreshViewsIfCreatedAsync()
    {
        RefreshMainWindowOnly();

        if (_historyWindow is { IsVisible: true })
        {
            await _historyWindow.RefreshCurrentFilterAsync();
        }
    }

    public void Shutdown()
    {
        if (_isShuttingDown)
        {
            return;
        }

        _isShuttingDown = true;

        if (_activeModalDialog is { IsVisible: true })
        {
            try
            {
                _activeModalDialog.Close();
            }
            catch
            {
                // Игнорируем, если диалог уже закрывается.
            }
        }

        if (_quickClipboardWindow is not null)
        {
            _quickClipboardWindow.AllowClose = true;
            _quickClipboardWindow.Close();
        }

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
        _historyService.Dispose();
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

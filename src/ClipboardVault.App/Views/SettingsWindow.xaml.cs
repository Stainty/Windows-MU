using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ClipboardVault.Core.Formatting;
using ClipboardVault.Core.History;
using ClipboardVault.Core.Hotkeys;
using ClipboardVault.Core.Services;
using ClipboardVault.Core.Settings;
using ClipboardVault.Core.Vault;
using ClipboardVault.Infrastructure.Services;

namespace ClipboardVault.App.Views;

public partial class SettingsWindow : Window
{
    private readonly IVaultKeyManager _vaultKeyManager;
    private readonly IAutostartService _autostartService;
    private readonly Func<AppSettings, IReadOnlyList<HotkeyRegistrationResult>> _applySettingsFunc;
    private readonly Action? _onProtectionModeChanged;

    private HotkeyGesture _saveGesture;
    private HotkeyGesture _pasteGesture;
    private HotkeyGesture _historyGesture;
    private HotkeyGesture _quickClipboardGesture;
    private AutostartMode _initialAutostartMode = AutostartMode.None;
    private bool _autostartLoaded;
    private bool _userChangedAutostart;
    private bool _isSuppressingAutostartChecked;
    private bool _isBusy;

    public SettingsWindow(
        AppSettings currentSettings,
        StorageUsageInfo usage,
        IVaultKeyManager vaultKeyManager,
        IAutostartService autostartService,
        Func<AppSettings, IReadOnlyList<HotkeyRegistrationResult>> applySettingsFunc,
        Action? onProtectionModeChanged = null)
    {
        _vaultKeyManager = vaultKeyManager;
        _autostartService = autostartService;
        _applySettingsFunc = applySettingsFunc;
        _onProtectionModeChanged = onProtectionModeChanged;

        InitializeComponent();

        MaxHeight = Math.Max(460, SystemParameters.WorkArea.Height * 0.90);
        ContentScrollViewer.MaxHeight = Math.Max(260, SystemParameters.WorkArea.Height * 0.90 - 110);

        _saveGesture = currentSettings.SaveClipboardHotkey;
        _pasteGesture = currentSettings.PasteLatestHotkey;
        _historyGesture = currentSettings.OpenHistoryHotkey;
        _quickClipboardGesture = currentSettings.QuickClipboardHotkey;

        SaveHotkeyTextBox.Text = _saveGesture.DisplayName;
        PasteHotkeyTextBox.Text = _pasteGesture.DisplayName;
        HistoryHotkeyTextBox.Text = _historyGesture.DisplayName;
        QuickClipboardHotkeyTextBox.Text = _quickClipboardGesture.DisplayName;

        long limitMb = Math.Max(1, currentSettings.MaxStorageBytes / (1024L * 1024L));
        MaxStorageMbTextBox.Text = limitMb.ToString();

        UsageSummaryTextBlock.Text =
            $"Занято: {ByteSizeFormatter.Format(usage.UsedBytes)} (закреплено: {ByteSizeFormatter.Format(usage.PinnedBytes)}) • " +
            $"Лимит: {ByteSizeFormatter.Format(usage.LimitBytes)} • Свободно: {ByteSizeFormatter.Format(usage.FreeBytes)}";

        PinnedWarningTextBlock.Visibility = usage.IsPinnedOverLimit ? Visibility.Visible : Visibility.Collapsed;

        _isSuppressingAutostartChecked = true;
        NoAutostartRadioButton.IsChecked = true;
        _isSuppressingAutostartChecked = false;

        if (_vaultKeyManager.IsUnlocked)
        {
            ChangePasswordCard.Visibility = Visibility.Visible;
            RefreshPasswordSectionUi();
        }

        Loaded += OnWindowLoaded;
        Closing += (_, e) =>
        {
            if (_isBusy)
            {
                e.Cancel = true;
            }
        };
    }

    private void OnAutostartRadioChecked(object sender, RoutedEventArgs e)
    {
        if (!_isSuppressingAutostartChecked)
        {
            _userChangedAutostart = true;
        }
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _initialAutostartMode = await _autostartService.GetCurrentModeAsync();
            _autostartLoaded = true;

            if (_userChangedAutostart)
            {
                return;
            }

            _isSuppressingAutostartChecked = true;
            try
            {
                switch (_initialAutostartMode)
                {
                    case AutostartMode.TaskSchedulerFastStartup:
                        TaskSchedulerRadioButton.IsChecked = true;
                        break;
                    case AutostartMode.RegistryRun:
                        RegistryRunRadioButton.IsChecked = true;
                        break;
                    default:
                        NoAutostartRadioButton.IsChecked = true;
                        break;
                }
            }
            finally
            {
                _isSuppressingAutostartChecked = false;
            }
        }
        catch (Exception ex)
        {
            SafeDiagnosticLogger.LogError("settings-autostart-load", ex);
            _autostartLoaded = true;
        }
    }

    private void RefreshPasswordSectionUi()
    {
        bool isPasswordMode = _vaultKeyManager.ProtectionMode == VaultProtectionMode.Password;
        OldPasswordRow.Visibility = isPasswordMode ? Visibility.Visible : Visibility.Collapsed;
        PasswordSectionTitleTextBlock.Text = isPasswordMode
            ? "Смена пароля хранилища"
            : "Установить пароль хранилища";
        PasswordSectionHintTextBlock.Text = isPasswordMode
            ? "При смене пароля текущие записи сохраняются без перешифрования."
            : "Сейчас хранилище защищено через Windows DPAPI. Вы можете включить защиту паролем без потери данных.";
        ChangePasswordButton.Content = isPasswordMode ? "Сменить пароль" : "Установить пароль";
    }

    private void OnPasswordBoxPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnChangePasswordClick(sender, e);
        }
    }

    private void OnHotkeyBoxPreviewKeyDown(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key is Key.Tab or Key.Escape or Key.Enter)
        {
            return;
        }

        e.Handled = true;
        HideError();

        if (key is Key.Back or Key.Delete)
        {
            ResetHotkeyToDefault(sender);
            return;
        }

        if (IsModifierKey(key))
        {
            return;
        }

        HotkeyModifiers hkMods = GetCurrentKeyboardModifiers();
        if (hkMods == HotkeyModifiers.None)
        {
            ShowError("Используйте хотя бы один модификатор (Alt, Ctrl, Shift или Win).");
            return;
        }

        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk <= 0)
        {
            return;
        }

        string display = BuildDisplayName(hkMods, key.ToString());
        AssignBinding(sender, new HotkeyGesture(hkMods, vk, display, BindingInputKind.Keyboard, MouseBindingButton.None));
    }

    private void ResetHotkeyToDefault(object sender)
    {
        var defaults = new AppSettings();
        if (ReferenceEquals(sender, SaveHotkeyTextBox))
        {
            AssignBinding(sender, defaults.SaveClipboardHotkey);
        }
        else if (ReferenceEquals(sender, PasteHotkeyTextBox))
        {
            AssignBinding(sender, defaults.PasteLatestHotkey);
        }
        else if (ReferenceEquals(sender, HistoryHotkeyTextBox))
        {
            AssignBinding(sender, defaults.OpenHistoryHotkey);
        }
        else if (ReferenceEquals(sender, QuickClipboardHotkeyTextBox))
        {
            AssignBinding(sender, defaults.QuickClipboardHotkey);
        }
    }

    private void OnHotkeyBoxPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        HotkeyModifiers hkMods = GetCurrentKeyboardModifiers();
        if (e.ChangedButton == MouseButton.Left && hkMods == HotkeyModifiers.None)
        {
            return;
        }

        e.Handled = true;
        HideError();

        if (sender is TextBox tb)
        {
            tb.Focus();
        }

        MouseBindingButton mouseBtn = e.ChangedButton switch
        {
            MouseButton.Left => MouseBindingButton.Left,
            MouseButton.Middle => MouseBindingButton.Middle,
            MouseButton.XButton1 => MouseBindingButton.XButton1,
            MouseButton.XButton2 => MouseBindingButton.XButton2,
            MouseButton.Right => MouseBindingButton.Right,
            _ => MouseBindingButton.None
        };

        if (mouseBtn == MouseBindingButton.None)
        {
            return;
        }

        if (mouseBtn == MouseBindingButton.Right && hkMods == HotkeyModifiers.None)
        {
            ShowError("Правая кнопка мыши допустима только с модификатором (Alt, Ctrl, Shift или Win), чтобы не блокировать контекстное меню.");
            return;
        }

        string buttonLabel = mouseBtn switch
        {
            MouseBindingButton.Left => "ЛКМ",
            MouseBindingButton.Middle => "СКМ",
            MouseBindingButton.XButton1 => "Mouse4",
            MouseBindingButton.XButton2 => "Mouse5",
            MouseBindingButton.Right => "ПКМ",
            _ => mouseBtn.ToString()
        };

        string display = BuildDisplayName(hkMods, buttonLabel);
        AssignBinding(sender, new HotkeyGesture(hkMods, 0, display, BindingInputKind.Mouse, mouseBtn));
    }

    private static HotkeyModifiers GetCurrentKeyboardModifiers()
    {
        ModifierKeys mods = Keyboard.Modifiers;
        HotkeyModifiers hkMods = HotkeyModifiers.None;
        if (mods.HasFlag(ModifierKeys.Alt))
        {
            hkMods |= HotkeyModifiers.Alt;
        }

        if (mods.HasFlag(ModifierKeys.Control))
        {
            hkMods |= HotkeyModifiers.Control;
        }

        if (mods.HasFlag(ModifierKeys.Shift))
        {
            hkMods |= HotkeyModifiers.Shift;
        }

        if (mods.HasFlag(ModifierKeys.Windows))
        {
            hkMods |= HotkeyModifiers.Win;
        }

        return hkMods;
    }

    private void AssignBinding(object sender, HotkeyGesture gesture)
    {
        if (ReferenceEquals(sender, SaveHotkeyTextBox))
        {
            _saveGesture = gesture;
            SaveHotkeyTextBox.Text = gesture.DisplayName;
        }
        else if (ReferenceEquals(sender, PasteHotkeyTextBox))
        {
            _pasteGesture = gesture;
            PasteHotkeyTextBox.Text = gesture.DisplayName;
        }
        else if (ReferenceEquals(sender, HistoryHotkeyTextBox))
        {
            _historyGesture = gesture;
            HistoryHotkeyTextBox.Text = gesture.DisplayName;
        }
        else if (ReferenceEquals(sender, QuickClipboardHotkeyTextBox))
        {
            _quickClipboardGesture = gesture;
            QuickClipboardHotkeyTextBox.Text = gesture.DisplayName;
        }
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        HideError();

        if (HasDuplicateHotkeys())
        {
            ShowError("Горячие клавиши не могут совпадать. Задайте разные сочетания.");
            return;
        }

        if (!long.TryParse(MaxStorageMbTextBox.Text.Trim(), out long limitMb) || limitMb < 1 || limitMb > 10240)
        {
            ShowError("Укажите корректный максимальный объём хранилища от 1 до 10240 МБ.");
            return;
        }

        var updatedSettings = new AppSettings
        {
            MaxStorageBytes = limitMb * 1024L * 1024L,
            SaveClipboardHotkey = _saveGesture,
            PasteLatestHotkey = _pasteGesture,
            OpenHistoryHotkey = _historyGesture,
            QuickClipboardHotkey = _quickClipboardGesture
        };

        AutostartMode selectedMode = TaskSchedulerRadioButton.IsChecked == true
            ? AutostartMode.TaskSchedulerFastStartup
            : RegistryRunRadioButton.IsChecked == true
                ? AutostartMode.RegistryRun
                : AutostartMode.None;

        _isBusy = true;
        SaveButton.IsEnabled = false;
        CancelButton.IsEnabled = false;
        CloseCaptionButton.IsEnabled = false;
        SaveButton.Content = "Сохранение...";

        try
        {
            if ((_autostartLoaded && selectedMode != _initialAutostartMode) || _userChangedAutostart)
            {
                await _autostartService.SetModeAsync(selectedMode);
                _initialAutostartMode = selectedMode;
                _userChangedAutostart = false;
            }

            IReadOnlyList<HotkeyRegistrationResult> hotkeyResults = _applySettingsFunc(updatedSettings);
            var failedHotkeys = hotkeyResults
                .Where(r => !r.Success)
                .Select(r => r.ErrorMessage)
                .Where(m => m is not null)
                .ToList();

            if (failedHotkeys.Count > 0)
            {
                ShowError("Конфликт горячих клавиш:\n• " + string.Join("\n• ", failedHotkeys));
                return;
            }

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            SafeDiagnosticLogger.LogError("settings-save", ex);
            ShowError($"Не удалось сохранить настройки: {ex.Message}");
        }
        finally
        {
            _isBusy = false;
            SaveButton.IsEnabled = true;
            CancelButton.IsEnabled = true;
            CloseCaptionButton.IsEnabled = true;
            SaveButton.Content = "Сохранить";
        }
    }

    private async void OnChangePasswordClick(object sender, RoutedEventArgs e)
    {
        HideError();

        bool isPasswordMode = _vaultKeyManager.ProtectionMode == VaultProtectionMode.Password;
        string oldPassword = OldPasswordBox.Password;
        string newPassword = NewPasswordBox.Password;
        string confirm = ConfirmNewPasswordBox.Password;

        if (isPasswordMode && string.IsNullOrEmpty(oldPassword))
        {
            ShowError("Введите текущий пароль.");
            return;
        }

        if (string.IsNullOrEmpty(newPassword) || newPassword.Length < 4)
        {
            ShowError("Новый пароль должен содержать не менее 4 символов.");
            return;
        }

        if (!string.Equals(newPassword, confirm, StringComparison.Ordinal))
        {
            ShowError("Новый пароль и подтверждение не совпадают.");
            return;
        }

        _isBusy = true;
        ChangePasswordButton.IsEnabled = false;
        SaveButton.IsEnabled = false;
        CancelButton.IsEnabled = false;
        CloseCaptionButton.IsEnabled = false;
        ChangePasswordButton.Content = "Сохранение...";

        try
        {
            VaultUnlockResult result = await Task.Run(() => isPasswordMode
                ? _vaultKeyManager.ChangePassword(oldPassword, newPassword)
                : _vaultKeyManager.EnablePasswordProtection(newPassword));

            if (result.Status == VaultUnlockStatus.Success)
            {
                OldPasswordBox.Password = string.Empty;
                NewPasswordBox.Password = string.Empty;
                ConfirmNewPasswordBox.Password = string.Empty;
                RefreshPasswordSectionUi();
                _onProtectionModeChanged?.Invoke();

                string message = isPasswordMode
                    ? "Пароль хранилища успешно обновлён."
                    : "Защита паролем включена. При следующем запуске потребуется ввод пароля.";
                AppMessageBox.Show("Пароль сохранён", message, AppMessageKind.Info, this);
            }
            else
            {
                ShowError(result.ErrorMessage ?? "Не удалось обновить пароль.");
            }
        }
        catch (Exception ex)
        {
            SafeDiagnosticLogger.LogError("settings-change-password", ex);
            ShowError($"Не удалось обновить пароль: {ex.Message}");
        }
        finally
        {
            _isBusy = false;
            ChangePasswordButton.IsEnabled = true;
            SaveButton.IsEnabled = true;
            CancelButton.IsEnabled = true;
            CloseCaptionButton.IsEnabled = true;
            RefreshPasswordSectionUi();
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private bool HasDuplicateHotkeys()
    {
        static string KeyOf(HotkeyGesture g) =>
            $"{(int)g.InputKind}:{(int)g.Modifiers}:{g.VirtualKey}:{(int)g.MouseButton}";
        var keys = new[]
        {
            KeyOf(_saveGesture),
            KeyOf(_pasteGesture),
            KeyOf(_historyGesture),
            KeyOf(_quickClipboardGesture)
        };
        return keys.Distinct().Count() != keys.Length;
    }

    private static bool IsModifierKey(Key key) =>
        key is Key.LeftAlt or Key.RightAlt
            or Key.LeftCtrl or Key.RightCtrl
            or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin;

    private static string BuildDisplayName(HotkeyModifiers mods, string keyName)
    {
        var parts = new List<string>();
        if (mods.HasFlag(HotkeyModifiers.Win))
        {
            parts.Add("Win");
        }

        if (mods.HasFlag(HotkeyModifiers.Control))
        {
            parts.Add("Ctrl");
        }

        if (mods.HasFlag(HotkeyModifiers.Alt))
        {
            parts.Add("Alt");
        }

        if (mods.HasFlag(HotkeyModifiers.Shift))
        {
            parts.Add("Shift");
        }

        parts.Add(keyName);
        return string.Join("+", parts);
    }

    private void ShowError(string message)
    {
        ErrorTextBlock.Text = message;
        ErrorTextBlock.Visibility = Visibility.Visible;
    }

    private void HideError()
    {
        ErrorTextBlock.Text = string.Empty;
        ErrorTextBlock.Visibility = Visibility.Collapsed;
    }
}

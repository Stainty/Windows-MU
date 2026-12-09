using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DesktopPresets.App.Models;
using DesktopPresets.App.Services;
using DesktopPresets.App.Win32;
using Button = System.Windows.Controls.Button;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using TextBox = System.Windows.Controls.TextBox;

namespace DesktopPresets.App.Views;

/// <summary>
/// Окно настроек приложения (автозапуск с Windows, быстрый запуск и горячие клавиши).
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly SettingsService _settingsService;
    private readonly StartupService _startupService;
    private readonly ObservableCollection<HotkeyRow> _hotkeyRows = [];
    private bool _fastStartupEnabled;

    private sealed record StartupOption(StartupBehavior Value, string Title);

    private sealed class HotkeyRow : INotifyPropertyChanged
    {
        private uint _modifiers;
        private int _virtualKey;
        private bool _isCapturing;

        public string PresetId { get; init; } = string.Empty;
        public string PresetName { get; init; } = string.Empty;

        public uint Modifiers
        {
            get => _modifiers;
            set
            {
                if (_modifiers != value)
                {
                    _modifiers = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HotkeyDisplay)));
                }
            }
        }

        public int VirtualKey
        {
            get => _virtualKey;
            set
            {
                if (_virtualKey != value)
                {
                    _virtualKey = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HotkeyDisplay)));
                }
            }
        }

        public bool IsCapturing
        {
            get => _isCapturing;
            set
            {
                if (_isCapturing != value)
                {
                    _isCapturing = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HotkeyDisplay)));
                }
            }
        }

        public string HotkeyDisplay => IsCapturing
            ? "Нажмите клавиши…"
            : PresetHotkeyBinding.FormatHotkey(Modifiers, VirtualKey);

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public SettingsWindow(
        AppSettings settings,
        SettingsService settingsService,
        StartupService startupService,
        IReadOnlyList<Preset> presets)
    {
        _settings = settings;
        _settingsService = settingsService;
        _startupService = startupService;

        InitializeComponent();

        StartupBehaviorCombo.ItemsSource = new[]
        {
            new StartupOption(StartupBehavior.ShowQuickSelector, "Показать быстрый селектор"),
            new StartupOption(StartupBehavior.RunDefaultPreset, "Автоматически запустить пресет по умолчанию"),
            new StartupOption(StartupBehavior.StayInTray, "Ничего не делать (остаться в трее)")
        };

        DefaultPresetCombo.ItemsSource = presets;
        if (!string.IsNullOrWhiteSpace(_settings.DefaultPresetId))
        {
            DefaultPresetCombo.SelectedValue = _settings.DefaultPresetId;
        }
        else if (presets.Count > 0)
        {
            DefaultPresetCombo.SelectedIndex = 0;
        }

        _fastStartupEnabled = _startupService.IsFastStartupTaskEnabled();
        AutoStartCheckBox.IsChecked = _settings.AutoStartEnabled;
        StartupBehaviorCombo.SelectedValue = _settings.StartupBehavior;

        LoadHotkeyRows(presets);
        UpdateFastStartupUi();
        UpdateBehaviorEnabledState();
    }

    private void LoadHotkeyRows(IReadOnlyList<Preset> presets)
    {
        _hotkeyRows.Clear();
        foreach (var preset in presets)
        {
            var existing = _settings.HotkeyBindings.FirstOrDefault(b => b.PresetId == preset.Id);
            _hotkeyRows.Add(new HotkeyRow
            {
                PresetId = preset.Id,
                PresetName = preset.Name,
                Modifiers = existing?.Modifiers ?? 0,
                VirtualKey = existing?.VirtualKey ?? 0
            });
        }

        HotkeysItemsControl.ItemsSource = _hotkeyRows;
        NoPresetsHotkeysHint.Visibility = _hotkeyRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnHotkeyBoxGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox { Tag: HotkeyRow row })
        {
            row.IsCapturing = true;
        }
    }

    private void OnHotkeyBoxLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox { Tag: HotkeyRow row })
        {
            row.IsCapturing = false;
        }
    }

    private void OnHotkeyBoxPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox { Tag: HotkeyRow row })
        {
            return;
        }

        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            _ => e.Key
        };

        var mods = GetCurrentModifiers();
        if (key == Key.Tab && mods == 0)
        {
            e.Handled = false;
            return;
        }

        e.Handled = true;

        if (key == Key.Escape)
        {
            row.IsCapturing = false;
            Keyboard.ClearFocus();
            return;
        }

        if (mods == 0 && key is Key.Back or Key.Delete)
        {
            row.Modifiers = 0;
            row.VirtualKey = 0;
            row.IsCapturing = false;
            Keyboard.ClearFocus();
            return;
        }

        if (IsModifierOnlyKey(key))
        {
            return;
        }

        if (mods == 0)
        {
            AppMessageBox.Show(
                "Используйте хотя бы один модификатор (Ctrl, Alt, Shift или Win) вместе с клавишей.",
                "Горячая клавиша",
                MessageBoxButton.OK,
                MessageBoxImage.Information,
                this);
            return;
        }

        var vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk <= 0)
        {
            return;
        }

        var duplicate = _hotkeyRows.FirstOrDefault(r =>
            !ReferenceEquals(r, row) && r.Modifiers == mods && r.VirtualKey == vk);
        if (duplicate is not null)
        {
            AppMessageBox.Show(
                $"Комбинация {PresetHotkeyBinding.FormatHotkey(mods, vk)} уже назначена пресету «{duplicate.PresetName}».",
                "Конфликт горячих клавиш",
                MessageBoxButton.OK,
                MessageBoxImage.Warning,
                this);
            return;
        }

        row.Modifiers = mods;
        row.VirtualKey = vk;
        row.IsCapturing = false;
        Keyboard.ClearFocus();
    }

    private void OnClearHotkeyClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: HotkeyRow row })
        {
            row.Modifiers = 0;
            row.VirtualKey = 0;
        }
    }

    private void OnAssignDefaultHotkeysClick(object sender, RoutedEventArgs e)
    {
        const uint ctrlAlt = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT;
        for (var i = 0; i < _hotkeyRows.Count; i++)
        {
            if (i < 12)
            {
                _hotkeyRows[i].Modifiers = ctrlAlt;
                _hotkeyRows[i].VirtualKey = KeyInterop.VirtualKeyFromKey(Key.F1 + i);
            }
            else
            {
                _hotkeyRows[i].Modifiers = 0;
                _hotkeyRows[i].VirtualKey = 0;
            }
        }
    }

    private static uint GetCurrentModifiers()
    {
        uint mods = 0;
        var pressed = Keyboard.Modifiers;
        if ((pressed & ModifierKeys.Alt) != 0) mods |= NativeMethods.MOD_ALT;
        if ((pressed & ModifierKeys.Control) != 0) mods |= NativeMethods.MOD_CONTROL;
        if ((pressed & ModifierKeys.Shift) != 0) mods |= NativeMethods.MOD_SHIFT;
        if ((pressed & ModifierKeys.Windows) != 0) mods |= NativeMethods.MOD_WIN;
        return mods;
    }

    private static bool IsModifierOnlyKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or
        Key.LeftAlt or Key.RightAlt or
        Key.LeftShift or Key.RightShift or
        Key.LWin or Key.RWin or
        Key.System;

    private void OnAutoStartChanged(object sender, RoutedEventArgs e)
    {
        UpdateBehaviorEnabledState();
    }

    private void OnBehaviorChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateBehaviorEnabledState();
    }

    private void UpdateFastStartupUi()
    {
        if (_fastStartupEnabled)
        {
            FastStartupStatusText.Text = "Статус: включён (запуск при входе без 10-сек. задержки Windows)";
            FastStartupButton.Content = "Отключить";
        }
        else
        {
            FastStartupStatusText.Text = "Статус: не настроен (убирает ~10-сек. задержку реестра Run)";
            FastStartupButton.Content = "Быстрый запуск";
        }
    }

    private void UpdateBehaviorEnabledState()
    {
        var anyAutostart = AutoStartCheckBox.IsChecked == true || _fastStartupEnabled;
        StartupBehaviorCombo.IsEnabled = anyAutostart;

        var isDefaultPresetMode = StartupBehaviorCombo.SelectedValue is StartupBehavior.RunDefaultPreset;
        DefaultPresetCombo.IsEnabled = anyAutostart && isDefaultPresetMode;
    }

    private void OnFastStartupClick(object sender, RoutedEventArgs e)
    {
        if (_fastStartupEnabled)
        {
            var (ok, message) = _startupService.DisableFastStartupTask();
            if (ok)
            {
                _fastStartupEnabled = false;
                UpdateFastStartupUi();
                UpdateBehaviorEnabledState();
                AppMessageBox.Show(message, "Быстрый запуск", MessageBoxButton.OK, MessageBoxImage.Information, this);
            }
            else
            {
                AppMessageBox.Show(message, "Быстрый запуск", MessageBoxButton.OK, MessageBoxImage.Warning, this);
            }
        }
        else
        {
            var (ok, message) = _startupService.EnableFastStartupTask();
            if (ok)
            {
                _fastStartupEnabled = true;
                AutoStartCheckBox.IsChecked = false;

                UpdateFastStartupUi();
                UpdateBehaviorEnabledState();
                AppMessageBox.Show(message, "Быстрый запуск", MessageBoxButton.OK, MessageBoxImage.Information, this);
            }
            else
            {
                AppMessageBox.Show(message, "Быстрый запуск", MessageBoxButton.OK, MessageBoxImage.Warning, this);
            }
        }
    }

    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppPaths.DataDirectory);
        Process.Start(new ProcessStartInfo(AppPaths.DataDirectory) { UseShellExecute = true });
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var autoStart = AutoStartCheckBox.IsChecked == true;
        var behavior = StartupBehaviorCombo.SelectedValue is StartupBehavior selected
            ? selected
            : StartupBehavior.ShowQuickSelector;
        var defaultPresetId = DefaultPresetCombo.SelectedValue as string;

        if ((autoStart || _fastStartupEnabled) && behavior == StartupBehavior.RunDefaultPreset && string.IsNullOrWhiteSpace(defaultPresetId))
        {
            AppMessageBox.Show(
                "Выберите пресет по умолчанию для автоматического запуска при входе в Windows.",
                "Настройки",
                MessageBoxButton.OK,
                MessageBoxImage.Warning,
                this);
            return;
        }

        try
        {
            _startupService.SetEnabled(autoStart);
            _settings.AutoStartEnabled = autoStart;
            _settings.StartupBehavior = behavior;
            _settings.DefaultPresetId = defaultPresetId;
            _settings.HotkeyBindings = _hotkeyRows
                .Where(r => r.VirtualKey > 0 && r.Modifiers != 0)
                .Select(r => new PresetHotkeyBinding
                {
                    PresetId = r.PresetId,
                    Modifiers = r.Modifiers,
                    VirtualKey = r.VirtualKey
                })
                .ToList();

            _settingsService.Save(_settings);

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            AppMessageBox.Show(
                $"Не удалось сохранить настройки: {ex.Message}",
                "Ошибка сохранения",
                MessageBoxButton.OK,
                MessageBoxImage.Error,
                this);
        }
    }
}

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using DesktopPresets.App.Models;
using DesktopPresets.App.Services;

namespace DesktopPresets.App.Views;

/// <summary>
/// Окно настроек приложения (автозапуск с Windows, быстрый запуск и поведение при старте).
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly SettingsService _settingsService;
    private readonly StartupService _startupService;
    private bool _fastStartupEnabled;

    private sealed record StartupOption(StartupBehavior Value, string Title);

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

        UpdateFastStartupUi();
        UpdateBehaviorEnabledState();
    }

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
                _settings.AutoStartEnabled = false;
                AutoStartCheckBox.IsChecked = false;
                _settingsService.Save(_settings);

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

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using DesktopPresets.App.Models;
using DesktopPresets.App.Services;

namespace DesktopPresets.App.Views;

/// <summary>
/// Окно настроек приложения (автозапуск с Windows и поведение при старте).
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly SettingsService _settingsService;
    private readonly StartupService _startupService;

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

        AutoStartCheckBox.IsChecked = _settings.AutoStartEnabled;
        StartupBehaviorCombo.SelectedValue = _settings.StartupBehavior;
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

    private void UpdateBehaviorEnabledState()
    {
        var autoStart = AutoStartCheckBox.IsChecked == true;
        StartupBehaviorCombo.IsEnabled = autoStart;

        var isDefaultPresetMode = StartupBehaviorCombo.SelectedValue is StartupBehavior.RunDefaultPreset;
        DefaultPresetCombo.IsEnabled = autoStart && isDefaultPresetMode;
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

        if (autoStart && behavior == StartupBehavior.RunDefaultPreset && string.IsNullOrWhiteSpace(defaultPresetId))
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

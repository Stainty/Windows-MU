using System.Windows;
using DesktopPresets.App.Models;
using DesktopPresets.App.Services;
using MessageBox = System.Windows.MessageBox;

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

    public SettingsWindow(AppSettings settings, SettingsService settingsService, StartupService startupService)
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

        AutoStartCheckBox.IsChecked = _settings.AutoStartEnabled;
        StartupBehaviorCombo.SelectedValue = _settings.StartupBehavior;
        UpdateBehaviorEnabledState();
    }

    private void OnAutoStartChanged(object sender, RoutedEventArgs e)
    {
        UpdateBehaviorEnabledState();
    }

    private void UpdateBehaviorEnabledState()
    {
        StartupBehaviorCombo.IsEnabled = AutoStartCheckBox.IsChecked == true;
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var autoStart = AutoStartCheckBox.IsChecked == true;
        var behavior = StartupBehaviorCombo.SelectedValue is StartupBehavior selected
            ? selected
            : StartupBehavior.ShowQuickSelector;

        try
        {
            _startupService.SetEnabled(autoStart);
            _settings.AutoStartEnabled = autoStart;
            _settings.StartupBehavior = behavior;
            _settingsService.Save(_settings);

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Не удалось сохранить настройки: {ex.Message}",
                "Ошибка сохранения",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }
}

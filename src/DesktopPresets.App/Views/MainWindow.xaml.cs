using System.ComponentModel;
using System.Windows;

namespace DesktopPresets.App.Views;

/// <summary>
/// Компактное окно со списком временных пресетов (Stage 1).
/// </summary>
public partial class MainWindow : Window
{
    private readonly Action _onOpenSettings;
    private readonly Action _onCreateSnapshot;
    private bool _allowClose;

    public MainWindow(Action onOpenSettings, Action onCreateSnapshot)
    {
        _onOpenSettings = onOpenSettings;
        _onCreateSnapshot = onCreateSnapshot;
        InitializeComponent();

        TemporaryPresetsList.ItemsSource = new[]
        {
            "Разработка (временный пример)",
            "Работа с документами (временный пример)",
            "Отдых / Браузер (временный пример)"
        };
    }

    public void AllowClose()
    {
        _allowClose = true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnClosing(e);
    }

    private void OnCreateSnapshotClick(object sender, RoutedEventArgs e)
    {
        _onCreateSnapshot();
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        _onOpenSettings();
    }

    private void OnHideToTrayClick(object sender, RoutedEventArgs e)
    {
        Hide();
    }
}

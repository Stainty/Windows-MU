using System.Windows;
using System.Windows.Input;
using DesktopPresets.App.Models;
using DesktopPresets.App.Services;
using Button = System.Windows.Controls.Button;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace DesktopPresets.App.Views;

/// <summary>
/// Компактный быстрый селектор (до 9 крупных кнопок пресетов с квадратной сеткой).
/// </summary>
public partial class QuickSelectorWindow : Window
{
    private const int MaxButtons = 9;

    public static readonly DependencyProperty GridColumnsProperty = DependencyProperty.Register(
        nameof(GridColumns),
        typeof(int),
        typeof(QuickSelectorWindow),
        new PropertyMetadata(3));

    public int GridColumns
    {
        get => (int)GetValue(GridColumnsProperty);
        set => SetValue(GridColumnsProperty, value);
    }

    private readonly PresetManager _presetManager;
    private readonly ActivationCoordinator _activationCoordinator;
    private readonly Action _onShowAllPresets;
    private CancellationTokenSource? _cts;

    public QuickSelectorWindow(
        PresetManager presetManager,
        ActivationCoordinator activationCoordinator,
        Action onShowAllPresets)
    {
        _presetManager = presetManager;
        _activationCoordinator = activationCoordinator;
        _onShowAllPresets = onShowAllPresets;

        InitializeComponent();
    }

    public void RefreshButtons()
    {
        var pinned = _presetManager.Presets
            .Where(p => p.IsInQuickSelector)
            .OrderBy(p => p.QuickSelectorOrder)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(MaxButtons)
            .ToList();

        var items = pinned.Count > 0
            ? pinned
            : _presetManager.Presets.Take(MaxButtons).ToList();

        PresetsItemsControl.ItemsSource = items;
        EmptyHintText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        GridColumns = items.Count switch
        {
            <= 1 => 1,
            2 => 2,
            3 => 3,
            4 => 2,
            _ => 3
        };

        Width = GridColumns switch
        {
            1 => 300,
            2 => 420,
            _ => 560
        };
    }

    private async void OnPresetButtonClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Preset preset } || _cts is not null)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        PresetsItemsControl.IsEnabled = false;
        CancelButton.Visibility = Visibility.Visible;

        var progress = new Progress<string>(msg => SubtitleText.Text = msg);

        try
        {
            var report = await _activationCoordinator.ActivateAsync(preset, progress, _cts.Token);
            if (report.HasErrors)
            {
                var details = report.ActionResults
                    .Where(a => a.Status == ActionStepStatus.Failed)
                    .Select(a => $"• {a.Title}: {a.Message}")
                    .Concat(report.WindowResults
                        .Where(w => w.Status != Win32.WindowRestoreStatus.Restored)
                        .Select(w => $"• {w.Spec.DisplayName}: {w.Message}"));

                AppMessageBox.Show(
                    $"Пресет «{preset.Name}» выполнен с замечаниями:\n\n{string.Join("\n", details)}",
                    "Desktop Presets",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning,
                    this);
            }
            else
            {
                Hide();
            }
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            PresetsItemsControl.IsEnabled = true;
            CancelButton.Visibility = Visibility.Collapsed;
            SubtitleText.Text = "Выберите рабочее пространство";
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        SubtitleText.Text = "Отмена…";
    }

    private void OnShowAllPresetsClick(object sender, RoutedEventArgs e)
    {
        Hide();
        _onShowAllPresets();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Hide();
    }

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _cts is null)
        {
            Hide();
        }
    }
}

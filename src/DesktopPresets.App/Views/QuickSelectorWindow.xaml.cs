using System.Windows;
using System.Windows.Input;
using DesktopPresets.App.Models;
using DesktopPresets.App.Services;
using Button = System.Windows.Controls.Button;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MessageBox = System.Windows.MessageBox;

namespace DesktopPresets.App.Views;

/// <summary>
/// Компактный быстрый селектор (до 6 крупных кнопок пресетов).
/// </summary>
public partial class QuickSelectorWindow : Window
{
    private const int MaxButtons = 6;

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
        RefreshButtons();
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

                MessageBox.Show(
                    $"Пресет «{preset.Name}» выполнен с замечаниями:\n\n{string.Join("\n", details)}",
                    "Desktop Presets",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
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

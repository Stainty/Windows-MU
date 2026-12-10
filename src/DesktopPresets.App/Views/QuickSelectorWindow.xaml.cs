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
    private sealed record QuickSelectorCardItem(int Number, Preset Preset);

    private const int MaxButtons = 9;
    private const string DefaultSubtitle = "Выберите рабочее пространство (клавиши 1–9)";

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
    private List<Preset> _visibleItems = [];
    private bool _isShowingDialog;
    private bool _stayOpenUntilClosed;
    private DateTime _shownAtUtc;

    public QuickSelectorWindow(
        PresetManager presetManager,
        ActivationCoordinator activationCoordinator,
        Action onShowAllPresets)
    {
        _presetManager = presetManager;
        _activationCoordinator = activationCoordinator;
        _onShowAllPresets = onShowAllPresets;

        InitializeComponent();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                _shownAtUtc = DateTime.UtcNow;
                SubtitleText.Text = DefaultSubtitle;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
                {
                    if (PresetsItemsControl.ItemContainerGenerator.ContainerFromIndex(0) is FrameworkElement container)
                    {
                        var btn = FindVisualChild<Button>(container);
                        btn?.Focus();
                    }
                });
            }
        };
    }

    public void SetStayOpenUntilClosed(bool stayOpen)
    {
        _stayOpenUntilClosed = stayOpen;
    }

    public void RefreshButtons()
    {
        var pinned = _presetManager.Presets
            .Where(p => p.IsInQuickSelector)
            .OrderBy(p => p.QuickSelectorOrder)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(MaxButtons)
            .ToList();

        _visibleItems = pinned.Count > 0
            ? pinned
            : _presetManager.Presets.Take(MaxButtons).ToList();

        PresetsItemsControl.ItemsSource = _visibleItems
            .Select((preset, index) => new QuickSelectorCardItem(index + 1, preset))
            .ToList();
        EmptyHintText.Visibility = _visibleItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        GridColumns = _visibleItems.Count switch
        {
            <= 1 => 1,
            2 => 2,
            3 => 3,
            4 => 2,
            _ => 3
        };

        Width = GridColumns switch
        {
            1 => 320,
            2 => 440,
            _ => 580
        };
    }

    private async void OnPresetButtonClick(object sender, RoutedEventArgs e)
    {
        var preset = (sender as Button)?.Tag switch
        {
            QuickSelectorCardItem card => card.Preset,
            Preset p => p,
            _ => null
        };

        if (preset is null)
        {
            return;
        }

        await ActivatePresetAsync(preset);
    }

    private async Task ActivatePresetAsync(Preset preset)
    {
        if (_cts is not null || _activationCoordinator.IsActivating)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        PresetsItemsControl.IsEnabled = false;
        CancelButton.Visibility = Visibility.Visible;

        var progress = new Progress<string>(msg => SubtitleText.Text = msg);

        var wasCancelled = false;
        try
        {
            var report = await _activationCoordinator.ActivateAsync(preset, progress, _cts.Token);
            if (report.WasCancelled)
            {
                wasCancelled = true;
                SubtitleText.Text = "Запуск отменён.";
            }
            else if (report.HasErrors)
            {
                var details = report.ActionResults
                    .Where(a => a.Status == ActionStepStatus.Failed)
                    .Select(a => $"• {a.Title}: {a.Message}")
                    .Concat(report.WindowResults
                        .Where(w => w.Status != Win32.WindowRestoreStatus.Restored)
                        .Select(w => $"• {w.Spec.DisplayName}: {w.Message}"));

                _isShowingDialog = true;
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
        catch (Exception ex)
        {
            LoggingService.Error("Ошибка при активации пресета из быстрого селектора", ex);
            _isShowingDialog = true;
            AppMessageBox.Show(
                $"Ошибка при запуске пресета «{preset.Name}»: {ex.Message}",
                "Desktop Presets — ошибка",
                MessageBoxButton.OK,
                MessageBoxImage.Error,
                this);
        }
        finally
        {
            _isShowingDialog = false;
            _cts.Dispose();
            _cts = null;
            PresetsItemsControl.IsEnabled = true;
            CancelButton.Visibility = Visibility.Collapsed;
            if (!wasCancelled)
            {
                SubtitleText.Text = DefaultSubtitle;
            }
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

    private void OnWindowMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Hide();
    }

    private void OnWindowDeactivated(object sender, EventArgs e)
    {
        if (_stayOpenUntilClosed || (DateTime.UtcNow - _shownAtUtc).TotalMilliseconds < 400)
        {
            return;
        }

        if (_cts is null && !_isShowingDialog && IsVisible)
        {
            Hide();
        }
    }

    private async void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _cts is null)
        {
            Hide();
            return;
        }

        if (_cts is not null)
        {
            return;
        }

        var index = e.Key switch
        {
            >= Key.D1 and <= Key.D9 => e.Key - Key.D1,
            >= Key.NumPad1 and <= Key.NumPad9 => e.Key - Key.NumPad1,
            _ => -1
        };

        if (index >= 0 && index < _visibleItems.Count)
        {
            e.Handled = true;
            await ActivatePresetAsync(_visibleItems[index]);
        }
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T typed)
            {
                return typed;
            }

            var nested = FindVisualChild<T>(child);
            if (nested is not null)
            {
                return nested;
            }
        }
        return null;
    }
}

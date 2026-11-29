using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DesktopPresets.App.Models;
using DesktopPresets.App.Services;
using DesktopPresets.App.Win32;
using DragDrop = System.Windows.DragDrop;
using DragDropEffects = System.Windows.DragDropEffects;
using DragEventArgs = System.Windows.DragEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;

namespace DesktopPresets.App.Views;

/// <summary>
/// Главное окно управления пресетами и действиями запуска.
/// </summary>
public partial class MainWindow : Window
{
    private readonly PresetManager _presetManager;
    private readonly ActivationCoordinator _activationCoordinator;
    private readonly ProcessLaunchService _processLaunchService = new();
    private readonly UrlLaunchService _urlLaunchService = new();
    private readonly WindowPlacementService _windowPlacementService = new();
    private readonly Action _onOpenSettings;
    private readonly Action _onCreateSnapshot;
    private readonly Action _onOpenQuickSelector;
    private CancellationTokenSource? _activationCts;
    private bool _allowClose;
    private Point _dragStartPoint;

    public MainWindow(
        PresetManager presetManager,
        ActivationCoordinator activationCoordinator,
        Action onOpenSettings,
        Action onCreateSnapshot,
        Action onOpenQuickSelector)
    {
        _presetManager = presetManager;
        _activationCoordinator = activationCoordinator;
        _onOpenSettings = onOpenSettings;
        _onCreateSnapshot = onCreateSnapshot;
        _onOpenQuickSelector = onOpenQuickSelector;
        InitializeComponent();

        RefreshPresets();
    }

    public void RefreshPresets(string? selectPresetId = null)
    {
        var previousId = selectPresetId ?? (PresetsListBox.SelectedItem as Preset)?.Id;

        PresetsListBox.ItemsSource = null;
        PresetsListBox.ItemsSource = _presetManager.Presets;

        if (previousId is not null)
        {
            var match = _presetManager.Presets.FirstOrDefault(p => p.Id == previousId);
            if (match is not null)
            {
                PresetsListBox.SelectedItem = match;
            }
        }

        if (PresetsListBox.SelectedItem is null && _presetManager.Presets.Count > 0)
        {
            PresetsListBox.SelectedIndex = 0;
        }

        UpdateDetailsPanel();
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

    private void OnPresetSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateDetailsPanel();
    }

    private void OnWindowSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RemoveWindowButton.IsEnabled = PresetWindowsGrid.SelectedItem is WindowSpec;
    }

    private void OnActionSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateActionButtonsState();
    }

    private void UpdateDetailsPanel()
    {
        var selected = PresetsListBox.SelectedItem as Preset;
        var hasPreset = selected is not null;

        RenameButton.IsEnabled = hasPreset;
        DuplicateButton.IsEnabled = hasPreset;
        DeleteButton.IsEnabled = hasPreset;
        AddActionButton.IsEnabled = hasPreset;
        ActivatePresetButton.IsEnabled = hasPreset && _activationCts is null;
        RestoreWindowsButton.IsEnabled = selected is { Windows.Count: > 0 };

        if (selected is null)
        {
            SelectedPresetTitle.Text = "Нет выбранного пресета";
            QuickSelectorCheckBox.IsEnabled = false;
            QuickSelectorCheckBox.IsChecked = false;
            PresetWindowsGrid.ItemsSource = null;
            LaunchActionsGrid.ItemsSource = null;
            RemoveWindowButton.IsEnabled = false;
            UpdateActionButtonsState();
            return;
        }

        SelectedPresetTitle.Text = $"Пресет «{selected.Name}» — действий: {selected.LaunchActions.Count}, окон: {selected.Windows.Count}";
        QuickSelectorCheckBox.IsEnabled = true;
        QuickSelectorCheckBox.IsChecked = selected.IsInQuickSelector;
        PresetWindowsGrid.ItemsSource = null;
        PresetWindowsGrid.ItemsSource = selected.Windows;
        LaunchActionsGrid.ItemsSource = null;
        LaunchActionsGrid.ItemsSource = selected.LaunchActions;

        RemoveWindowButton.IsEnabled = PresetWindowsGrid.SelectedItem is WindowSpec;
        UpdateActionButtonsState();
    }

    private void UpdateActionButtonsState()
    {
        var selectedPreset = PresetsListBox.SelectedItem as Preset;
        var selectedAction = LaunchActionsGrid.SelectedItem as LaunchAction;
        var hasAction = selectedPreset is not null && selectedAction is not null;

        EditActionButton.IsEnabled = hasAction;
        RemoveActionButton.IsEnabled = hasAction;
        RunActionButton.IsEnabled = hasAction;

        if (hasAction && selectedPreset is not null && selectedAction is not null)
        {
            var idx = selectedPreset.LaunchActions.IndexOf(selectedAction);
            MoveActionUpButton.IsEnabled = idx > 0;
            MoveActionDownButton.IsEnabled = idx >= 0 && idx < selectedPreset.LaunchActions.Count - 1;
        }
        else
        {
            MoveActionUpButton.IsEnabled = false;
            MoveActionDownButton.IsEnabled = false;
        }
    }

    private void OnCreateEmptyClick(object sender, RoutedEventArgs e)
    {
        var dialog = new TextPromptDialog("Новый пресет", "Введите название нового пресета:", "Новый пресет")
        {
            Owner = this
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var created = _presetManager.Create(dialog.ResultText, []);
        RefreshPresets(created.Id);
    }

    private void OnRenameClick(object sender, RoutedEventArgs e)
    {
        if (PresetsListBox.SelectedItem is not Preset selected)
        {
            return;
        }

        var dialog = new TextPromptDialog("Переименовать пресет", "Новое название пресета:", selected.Name)
        {
            Owner = this
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        _presetManager.Rename(selected, dialog.ResultText);
        RefreshPresets(selected.Id);
    }

    private void OnDuplicateClick(object sender, RoutedEventArgs e)
    {
        if (PresetsListBox.SelectedItem is not Preset selected)
        {
            return;
        }

        var dialog = new TextPromptDialog("Дублировать пресет", "Название копии пресета:", $"{selected.Name} (копия)")
        {
            Owner = this
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var copy = _presetManager.Duplicate(selected, dialog.ResultText);
        RefreshPresets(copy.Id);
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (PresetsListBox.SelectedItem is not Preset selected)
        {
            return;
        }

        var confirm = AppMessageBox.Show(
            $"Удалить пресет «{selected.Name}»?",
            "Подтверждение удаления",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            this);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        _presetManager.Delete(selected);
        RefreshPresets();
    }

    private void OnRemoveWindowClick(object sender, RoutedEventArgs e)
    {
        if (PresetsListBox.SelectedItem is not Preset selected ||
            PresetWindowsGrid.SelectedItem is not WindowSpec window)
        {
            return;
        }

        _presetManager.RemoveWindow(selected, window);
        RefreshPresets(selected.Id);
    }

    private void OnRestoreWindowsClick(object sender, RoutedEventArgs e)
    {
        if (PresetsListBox.SelectedItem is not Preset selected || selected.Windows.Count == 0)
        {
            return;
        }

        var results = _windowPlacementService.RestoreExistingWindows(selected.Windows);
        var restoredCount = results.Count(r => r.Status == WindowRestoreStatus.Restored);
        var lines = results.Select(r => $"• {r.Spec.DisplayName}: {r.Message}");

        AppMessageBox.Show(
            $"Восстановлено окон: {restoredCount} из {results.Count}\n\n{string.Join("\n", lines)}",
            $"Восстановление окон — {selected.Name}",
            MessageBoxButton.OK,
            restoredCount == results.Count ? MessageBoxImage.Information : MessageBoxImage.Warning,
            this);
    }

    private void OnAddActionClick(object sender, RoutedEventArgs e)
    {
        if (PresetsListBox.SelectedItem is not Preset selected)
        {
            return;
        }

        var dialog = new LaunchActionDialog { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        selected.LaunchActions.Add(dialog.ResultAction);
        _presetManager.Save(selected);
        UpdateDetailsPanel();
        LaunchActionsGrid.SelectedItem = dialog.ResultAction;
    }

    private void OnEditActionClick(object sender, RoutedEventArgs e)
    {
        if (PresetsListBox.SelectedItem is not Preset selected ||
            LaunchActionsGrid.SelectedItem is not LaunchAction action)
        {
            return;
        }

        var dialog = new LaunchActionDialog(action) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var index = selected.LaunchActions.IndexOf(action);
        if (index >= 0)
        {
            selected.LaunchActions[index] = dialog.ResultAction;
            _presetManager.Save(selected);
            UpdateDetailsPanel();
            LaunchActionsGrid.SelectedItem = dialog.ResultAction;
        }
    }

    private void OnRemoveActionClick(object sender, RoutedEventArgs e)
    {
        if (PresetsListBox.SelectedItem is not Preset selected ||
            LaunchActionsGrid.SelectedItem is not LaunchAction action)
        {
            return;
        }

        selected.LaunchActions.Remove(action);
        _presetManager.Save(selected);
        UpdateDetailsPanel();
    }

    private void OnMoveActionUpClick(object sender, RoutedEventArgs e)
    {
        MoveSelectedAction(-1);
    }

    private void OnMoveActionDownClick(object sender, RoutedEventArgs e)
    {
        MoveSelectedAction(1);
    }

    private void MoveSelectedAction(int delta)
    {
        if (PresetsListBox.SelectedItem is not Preset selected ||
            LaunchActionsGrid.SelectedItem is not LaunchAction action)
        {
            return;
        }

        var oldIndex = selected.LaunchActions.IndexOf(action);
        var newIndex = oldIndex + delta;
        if (oldIndex < 0 || newIndex < 0 || newIndex >= selected.LaunchActions.Count)
        {
            return;
        }

        selected.LaunchActions.RemoveAt(oldIndex);
        selected.LaunchActions.Insert(newIndex, action);
        _presetManager.Save(selected);
        UpdateDetailsPanel();
        LaunchActionsGrid.SelectedItem = action;
    }

    private void OnRunActionClick(object sender, RoutedEventArgs e)
    {
        if (LaunchActionsGrid.SelectedItem is not LaunchAction action)
        {
            return;
        }

        var result = action.Kind == LaunchActionKind.Url
            ? _urlLaunchService.Launch(action)
            : _processLaunchService.Launch(action);

        AppMessageBox.Show(
            result.Message,
            result.Success ? "Действие выполнено" : "Ошибка выполнения действия",
            MessageBoxButton.OK,
            result.Success ? MessageBoxImage.Information : MessageBoxImage.Warning,
            this);
    }

    private void OnActionGridMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(null);
    }

    private void OnActionGridMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var diff = _dragStartPoint - e.GetPosition(null);
        if (Math.Abs(diff.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(diff.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        if (LaunchActionsGrid.SelectedItem is LaunchAction action)
        {
            DragDrop.DoDragDrop(LaunchActionsGrid, action, DragDropEffects.Move);
        }
    }

    private void OnActionGridDrop(object sender, DragEventArgs e)
    {
        if (PresetsListBox.SelectedItem is not Preset selected ||
            !e.Data.GetDataPresent(typeof(LaunchAction)))
        {
            return;
        }

        var source = (LaunchAction)e.Data.GetData(typeof(LaunchAction))!;
        var targetRow = FindVisualParent<DataGridRow>(e.OriginalSource as DependencyObject);
        if (targetRow?.Item is not LaunchAction target || ReferenceEquals(source, target))
        {
            return;
        }

        var oldIndex = selected.LaunchActions.IndexOf(source);
        var newIndex = selected.LaunchActions.IndexOf(target);
        if (oldIndex < 0 || newIndex < 0)
        {
            return;
        }

        selected.LaunchActions.RemoveAt(oldIndex);
        selected.LaunchActions.Insert(newIndex, source);
        _presetManager.Save(selected);
        UpdateDetailsPanel();
        LaunchActionsGrid.SelectedItem = source;
    }

    private static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child is not null)
        {
            if (child is T typed)
            {
                return typed;
            }
            child = VisualTreeHelper.GetParent(child);
        }
        return null;
    }

    private async void OnActivatePresetClick(object sender, RoutedEventArgs e)
    {
        if (PresetsListBox.SelectedItem is not Preset selected || _activationCts is not null)
        {
            return;
        }

        _activationCts = new CancellationTokenSource();
        ActivatePresetButton.IsEnabled = false;
        CancelActivationButton.IsEnabled = true;

        var progress = new Progress<string>(msg => ActivationStatusText.Text = msg);

        try
        {
            var report = await _activationCoordinator.ActivateAsync(selected, progress, _activationCts.Token);
            ShowActivationReport(report);
        }
        finally
        {
            _activationCts.Dispose();
            _activationCts = null;
            CancelActivationButton.IsEnabled = false;
            ActivatePresetButton.IsEnabled = PresetsListBox.SelectedItem is Preset;
        }
    }

    private void OnCancelActivationClick(object sender, RoutedEventArgs e)
    {
        _activationCts?.Cancel();
        CancelActivationButton.IsEnabled = false;
        ActivationStatusText.Text = "Отмена активации…";
    }

    private static void ShowActivationReport(ActivationReport report)
    {
        var lines = new List<string>();
        if (report.WasCancelled)
        {
            lines.Add("Активация была отменена пользователем.");
        }

        if (report.ActionResults.Count > 0)
        {
            lines.Add("Действия запуска:");
            lines.AddRange(report.ActionResults.Select(a => $"• {a.Title} ({a.Kind}): {a.Message}"));
        }

        if (report.WindowResults.Count > 0)
        {
            if (lines.Count > 0)
            {
                lines.Add(string.Empty);
            }
            lines.Add("Размещение окон:");
            lines.AddRange(report.WindowResults.Select(w => $"• {w.Spec.DisplayName}: {w.Message}"));
        }

        if (lines.Count == 0)
        {
            lines.Add("Пресет не содержит действий запуска и окон.");
        }

        AppMessageBox.Show(
            string.Join("\n", lines),
            $"Итог активации — {report.PresetName}",
            MessageBoxButton.OK,
            report.HasErrors ? MessageBoxImage.Warning : MessageBoxImage.Information);
    }

    private void OnQuickSelectorCheckBoxClick(object sender, RoutedEventArgs e)
    {
        if (PresetsListBox.SelectedItem is not Preset selected)
        {
            return;
        }

        var wantPin = QuickSelectorCheckBox.IsChecked == true;
        if (wantPin)
        {
            var currentPinnedCount = _presetManager.Presets.Count(p => p.IsInQuickSelector && p.Id != selected.Id);
            if (currentPinnedCount >= 6)
            {
                QuickSelectorCheckBox.IsChecked = false;
                AppMessageBox.Show(
                    "В быстром селекторе может быть закреплено не более 6 пресетов. Сначала снимите отметку с другого пресета.",
                    "Быстрый селектор",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information,
                    this);
                return;
            }
        }

        selected.IsInQuickSelector = wantPin;
        _presetManager.Save(selected);
    }

    private void OnOpenQuickSelectorClick(object sender, RoutedEventArgs e)
    {
        _onOpenQuickSelector();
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

    private void OnMinimizeWindowClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnMaximizeWindowClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnWindowStateChanged(object sender, EventArgs e)
    {
        RootBorder.Margin = WindowState == WindowState.Maximized
            ? new Thickness(7)
            : new Thickness(0);
        MaximizeIcon.Text = WindowState == WindowState.Maximized ? "🗗" : "🗖";
    }
}

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using DesktopPresets.App.Models;
using DesktopPresets.App.Services;
using MessageBox = System.Windows.MessageBox;

namespace DesktopPresets.App.Views;

/// <summary>
/// Главное окно управления пресетами.
/// </summary>
public partial class MainWindow : Window
{
    private readonly PresetManager _presetManager;
    private readonly Action _onOpenSettings;
    private readonly Action _onCreateSnapshot;
    private bool _allowClose;

    public MainWindow(PresetManager presetManager, Action onOpenSettings, Action onCreateSnapshot)
    {
        _presetManager = presetManager;
        _onOpenSettings = onOpenSettings;
        _onCreateSnapshot = onCreateSnapshot;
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

    private void UpdateDetailsPanel()
    {
        var selected = PresetsListBox.SelectedItem as Preset;
        var hasPreset = selected is not null;

        RenameButton.IsEnabled = hasPreset;
        DuplicateButton.IsEnabled = hasPreset;
        DeleteButton.IsEnabled = hasPreset;

        if (selected is null)
        {
            SelectedPresetTitle.Text = "Нет выбранного пресета";
            PresetWindowsGrid.ItemsSource = null;
            RemoveWindowButton.IsEnabled = false;
            return;
        }

        SelectedPresetTitle.Text = $"Окна пресета «{selected.Name}» ({selected.Windows.Count})";
        PresetWindowsGrid.ItemsSource = null;
        PresetWindowsGrid.ItemsSource = selected.Windows;
        RemoveWindowButton.IsEnabled = PresetWindowsGrid.SelectedItem is WindowSpec;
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

        var confirm = MessageBox.Show(
            $"Удалить пресет «{selected.Name}»?",
            "Подтверждение удаления",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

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

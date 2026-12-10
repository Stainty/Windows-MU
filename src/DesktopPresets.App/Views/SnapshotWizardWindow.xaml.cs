using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DesktopPresets.App.Models;
using DesktopPresets.App.Services;
using DesktopPresets.App.Win32;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace DesktopPresets.App.Views;

/// <summary>
/// Мастер «Создать из текущего рабочего стола» с предпросмотром и ручным добавлением.
/// </summary>
public partial class SnapshotWizardWindow : Window
{
    private readonly WindowDiscovery _windowDiscovery = new();
    private readonly ObservableCollection<DiscoveredWindow> _windows = [];

    public string ConfirmedPresetName { get; private set; } = string.Empty;
    public IReadOnlyList<DiscoveredWindow> ConfirmedDiscoveredWindows { get; private set; } = [];

    public SnapshotWizardWindow()
    {
        InitializeComponent();
        WindowsGrid.ItemsSource = _windows;
        RefreshWindows();
    }

    private void RefreshWindows()
    {
        var previousByHwnd = _windows
            .Where(w => w.Hwnd != IntPtr.Zero)
            .GroupBy(w => w.Hwnd)
            .ToDictionary(g => g.Key, g => g.First());

        var previousByIdentity = _windows
            .Where(w => w.Hwnd != IntPtr.Zero)
            .GroupBy(w => $"{w.ExecutablePath}|{w.ProcessName}|{w.Title}", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var manualItems = _windows
            .Where(w => w.Hwnd == IntPtr.Zero)
            .ToList();

        _windows.Clear();
        var discovered = _windowDiscovery.DiscoverUserWindows();
        foreach (var item in discovered)
        {
            if (previousByHwnd.TryGetValue(item.Hwnd, out var prev) ||
                previousByIdentity.TryGetValue($"{item.ExecutablePath}|{item.ProcessName}|{item.Title}", out prev))
            {
                item.IsSelected = prev.IsSelected;
                item.AutoLaunchIfMissing = prev.AutoLaunchIfMissing;
                item.DisplayName = prev.DisplayName;
                if (!string.IsNullOrWhiteSpace(prev.LaunchPath))
                {
                    item.LaunchPath = prev.LaunchPath;
                    item.LaunchArguments = prev.LaunchArguments;
                    item.LaunchWorkingDirectory = prev.LaunchWorkingDirectory;
                    item.LaunchDisplayName = prev.LaunchDisplayName;
                    item.LaunchNote = prev.LaunchNote;
                }
            }

            _windows.Add(item);
        }

        foreach (var manual in manualItems)
        {
            _windows.Add(manual);
        }

        StatusTextBlock.Text = $"Найдено пользовательских окон: {_windows.Count}";
        UpdateSelectAllButtonText();
    }

    private void UpdateSelectAllButtonText()
    {
        var anySelected = _windows.Any(w => w.IsSelected);
        ToggleSelectAllButton.Content = anySelected ? "Снять все" : "Выбрать все";
    }

    private void OnWindowSelectionCheckClick(object sender, RoutedEventArgs e)
    {
        UpdateSelectAllButtonText();
    }

    private void OnToggleSelectAllClick(object sender, RoutedEventArgs e)
    {
        var target = !_windows.Any(w => w.IsSelected);
        foreach (var win in _windows)
        {
            if (!win.IsAccessDenied || !target)
            {
                win.IsSelected = target;
            }
        }

        WindowsGrid.Items.Refresh();
        UpdateSelectAllButtonText();
    }

    private void OnWindowsGridPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Escape &&
            WindowsGrid.Items is IEditableCollectionView { IsEditingItem: true })
        {
            if (e.Key == Key.Enter)
            {
                WindowsGrid.CommitEdit(DataGridEditingUnit.Row, exitEditingMode: true);
            }
            else
            {
                WindowsGrid.CancelEdit(DataGridEditingUnit.Row);
            }

            e.Handled = true;
        }
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        RefreshWindows();
    }

    private void OnAddManualClick(object sender, RoutedEventArgs e)
    {
        var dialog = new LaunchActionDialog
        {
            Owner = this
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var action = dialog.ResultAction;

        if (action.Kind == LaunchActionKind.Exe && !string.IsNullOrWhiteSpace(action.Path))
        {
            var existingMatch = _windows.FirstOrDefault(w =>
                w.Hwnd != IntPtr.Zero &&
                (string.Equals(w.ExecutablePath, action.Path, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(w.LaunchPath, action.Path, StringComparison.OrdinalIgnoreCase)));

            if (existingMatch is not null)
            {
                var answer = AppMessageBox.Show(
                    $"Найдено открытое окно «{existingMatch.Title}» для этого приложения.\n\nНажмите «Да», чтобы выбрать его и применить параметры запуска, или «Нет», чтобы добавить отдельное действие запуска.",
                    "Найдено открытое окно",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question,
                    this);

                if (answer == MessageBoxResult.Cancel)
                {
                    return;
                }

                if (answer == MessageBoxResult.Yes)
                {
                    existingMatch.IsSelected = true;
                    existingMatch.AutoLaunchIfMissing = action.LaunchIfMissing;
                    existingMatch.LaunchPath = action.Path;
                    existingMatch.LaunchArguments = action.Arguments;
                    existingMatch.LaunchWorkingDirectory = action.WorkingDirectory;
                    existingMatch.LaunchNote = "Вручную";
                    WindowsGrid.SelectedItem = existingMatch;
                    WindowsGrid.ScrollIntoView(existingMatch);
                    WindowsGrid.Items.Refresh();
                    UpdateSelectAllButtonText();
                    return;
                }
            }
        }

        var displayName = action.TitleDisplay;
        var manualItem = new DiscoveredWindow
        {
            Hwnd = IntPtr.Zero,
            ProcessId = 0,
            Title = "(Добавлено вручную)",
            DisplayName = displayName,
            ProcessName = action.Kind == LaunchActionKind.Exe && !string.IsNullOrWhiteSpace(action.Path)
                ? Path.GetFileNameWithoutExtension(action.Path)
                : action.KindDisplay,
            ExecutablePath = action.Path,
            LaunchPath = action.Kind == LaunchActionKind.Url ? action.Url : action.Path,
            LaunchArguments = action.Arguments,
            LaunchWorkingDirectory = action.WorkingDirectory,
            LaunchDisplayName = displayName,
            ManualAction = action,
            ClassName = string.Empty,
            MonitorDeviceName = string.Empty,
            MonitorLabel = "Действие запуска",
            WorkAreaRelativeBounds = new RelativeBounds { X = 0.05, Y = 0.05, Width = 0.75, Height = 0.85 },
            ShowState = action.WindowStyle switch
            {
                LaunchWindowStyle.Minimized => WindowShowState.Minimized,
                LaunchWindowStyle.Maximized => WindowShowState.Maximized,
                _ => WindowShowState.Normal
            },
            IsSelected = true,
            AutoLaunchIfMissing = true
        };

        _windows.Add(manualItem);
        WindowsGrid.SelectedItem = manualItem;
        WindowsGrid.ScrollIntoView(manualItem);
        UpdateSelectAllButtonText();
        StatusTextBlock.Text = $"Добавлено вручную: {displayName} (всего в списке: {_windows.Count})";
    }

    private void OnChangeLaunchFileClick(object sender, RoutedEventArgs e)
    {
        if (WindowsGrid.SelectedItem is not DiscoveredWindow selected)
        {
            AppMessageBox.Show(
                "Сначала выберите окно в таблице, для которого нужно указать файл запуска.",
                "Файл запуска",
                MessageBoxButton.OK,
                MessageBoxImage.Information,
                this);
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = $"Выберите файл запуска для «{selected.DisplayName}»",
            Filter = "Приложения и скрипты (*.exe;*.bat;*.cmd;*.lnk)|*.exe;*.bat;*.cmd;*.lnk|Все файлы (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var chosenPath = dialog.FileName;
        var chosenArgs = string.Empty;
        var chosenWorkDir = Path.GetDirectoryName(chosenPath) ?? string.Empty;
        var chosenName = Path.GetFileNameWithoutExtension(chosenPath);

        if (string.Equals(Path.GetExtension(chosenPath), ".lnk", StringComparison.OrdinalIgnoreCase))
        {
            var (ok, shortcut, err) = ShortcutResolver.ResolveShortcut(chosenPath);
            if (!ok || shortcut is null)
            {
                AppMessageBox.Show(err ?? "Не удалось прочитать ярлык.", "Файл запуска", MessageBoxButton.OK, MessageBoxImage.Warning, this);
                return;
            }

            chosenPath = shortcut.TargetPath;
            chosenArgs = shortcut.Arguments;
            chosenWorkDir = shortcut.WorkingDirectory;
            chosenName = shortcut.ShortcutName;
        }

        selected.LaunchPath = chosenPath;
        selected.LaunchArguments = chosenArgs;
        selected.LaunchWorkingDirectory = chosenWorkDir;
        selected.LaunchDisplayName = chosenName;
        selected.AutoLaunchIfMissing = true;
        selected.IsSelected = true;
        selected.LaunchNote = $"Вручную: {Path.GetFileName(chosenPath)}";
        WindowsGrid.Items.Refresh();
        StatusTextBlock.Text = $"Для «{selected.DisplayName}» указан файл запуска: {Path.GetFileName(chosenPath)}";
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        var presetName = PresetNameTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(presetName))
        {
            AppMessageBox.Show(
                "Введите название пресета.",
                "Проверка данных",
                MessageBoxButton.OK,
                MessageBoxImage.Warning,
                this);
            PresetNameTextBox.Focus();
            return;
        }

        var selected = _windows.Where(w => w.IsSelected).ToList();
        if (selected.Count == 0)
        {
            AppMessageBox.Show(
                "Выберите хотя бы одно окно для пресета.",
                "Проверка данных",
                MessageBoxButton.OK,
                MessageBoxImage.Warning,
                this);
            return;
        }

        var hasAutoLaunchBrowser = selected.Any(w =>
            w.AutoLaunchIfMissing &&
            LauncherResolver.IsBrowserProcess(w.ProcessName));

        if (hasAutoLaunchBrowser)
        {
            var confirmBrowser = AppMessageBox.Show(
                "В снимок выбраны окна браузера.\n\nDesktop Presets не сохраняет вкладки и историю браузера, поэтому при автозапуске откроется пустой браузер. Нужные ссылки (URL) можно добавить в пресет отдельно через кнопку добавления URL.\n\nСоздать пресет с выбранными окнами?",
                "Браузеры в снимке",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information,
                this);

            if (confirmBrowser != MessageBoxResult.Yes)
            {
                return;
            }
        }

        ConfirmedPresetName = presetName;
        ConfirmedDiscoveredWindows = selected;

        DialogResult = true;
        Close();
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
        MaximizeIconPath.Data = WindowState == WindowState.Maximized
            ? Geometry.Parse("M 0,3 H 7 V 10 H 0 Z M 2,3 V 0 H 9 V 7 H 7")
            : Geometry.Parse("M 0,0 H 9 V 9 H 0 Z");
    }
}

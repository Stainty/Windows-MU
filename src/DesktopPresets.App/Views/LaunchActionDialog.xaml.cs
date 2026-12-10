using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using DesktopPresets.App.Models;
using DesktopPresets.App.Services;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using OpenFolderDialog = Microsoft.Win32.OpenFolderDialog;

namespace DesktopPresets.App.Views;

/// <summary>
/// Диалог добавления и редактирования действия запуска (EXE, BAT, URL).
/// </summary>
public partial class LaunchActionDialog : Window
{
    private sealed record KindOption(LaunchActionKind Value, string Title);
    private sealed record BrowserOption(UrlBrowser Value, string Title);
    private sealed record WindowStyleOption(LaunchWindowStyle Value, string Title);

    public LaunchAction ResultAction { get; private set; }

    public LaunchActionDialog(LaunchAction? existing = null)
    {
        InitializeComponent();

        KindCombo.ItemsSource = new[]
        {
            new KindOption(LaunchActionKind.Exe, "Приложение (.exe)"),
            new KindOption(LaunchActionKind.Bat, "Пакетный файл (.bat)"),
            new KindOption(LaunchActionKind.Url, "Веб-страница (URL)")
        };

        BrowserCombo.ItemsSource = new[]
        {
            new BrowserOption(UrlBrowser.Default, "Браузер по умолчанию Windows"),
            new BrowserOption(UrlBrowser.Chrome, FormatBrowserOption(UrlBrowser.Chrome, "Google Chrome")),
            new BrowserOption(UrlBrowser.Edge, FormatBrowserOption(UrlBrowser.Edge, "Microsoft Edge")),
            new BrowserOption(UrlBrowser.Firefox, FormatBrowserOption(UrlBrowser.Firefox, "Mozilla Firefox"))
        };

        WindowStyleCombo.ItemsSource = new[]
        {
            new WindowStyleOption(LaunchWindowStyle.Default, "По умолчанию"),
            new WindowStyleOption(LaunchWindowStyle.Normal, "Обычное окно"),
            new WindowStyleOption(LaunchWindowStyle.Maximized, "Развёрнутое"),
            new WindowStyleOption(LaunchWindowStyle.Minimized, "Свёрнутое")
        };

        ResultAction = existing is not null
            ? new LaunchAction
            {
                Id = existing.Id,
                Kind = existing.Kind,
                Path = existing.Path,
                Arguments = existing.Arguments,
                WorkingDirectory = existing.WorkingDirectory,
                LaunchIfMissing = existing.LaunchIfMissing,
                WindowStyle = existing.WindowStyle,
                Name = existing.Name,
                Url = existing.Url,
                Browser = existing.Browser,
                DelayAfterMs = existing.DelayAfterMs
            }
            : new LaunchAction { DelayAfterMs = 500 };

        KindCombo.SelectedValue = ResultAction.Kind;
        PathTextBox.Text = ResultAction.Path;
        ArgumentsTextBox.Text = ResultAction.Arguments;
        WorkingDirTextBox.Text = ResultAction.WorkingDirectory;
        LaunchIfMissingCheckBox.IsChecked = ResultAction.LaunchIfMissing;
        WindowStyleCombo.SelectedValue = ResultAction.WindowStyle;
        UrlNameTextBox.Text = ResultAction.Name;
        UrlTextBox.Text = ResultAction.Url;
        BrowserCombo.SelectedValue = ResultAction.Browser;
        DelaySecondsTextBox.Text = (ResultAction.DelayAfterMs / 1000.0).ToString("0.##", CultureInfo.InvariantCulture);

        UpdateKindVisibility();
    }

    private static string FormatBrowserOption(UrlBrowser browser, string label)
    {
        var found = UrlLaunchService.FindBrowserExecutable(browser) is not null;
        return found ? label : $"{label} (не найден)";
    }

    private void OnKindChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateKindVisibility();
    }

    private void UpdateKindVisibility()
    {
        var kind = KindCombo.SelectedValue is LaunchActionKind k ? k : LaunchActionKind.Exe;
        var isUrl = kind == LaunchActionKind.Url;

        FileActionPanel.Visibility = isUrl ? Visibility.Collapsed : Visibility.Visible;
        UrlActionPanel.Visibility = isUrl ? Visibility.Visible : Visibility.Collapsed;

        FilePathLabel.Text = kind == LaunchActionKind.Bat
            ? "Путь к пакетному файлу (.bat):"
            : "Путь к приложению (.exe):";
        LaunchIfMissingCheckBox.Visibility = kind == LaunchActionKind.Exe
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (IsLoaded && Owner is not null)
        {
            UpdateLayout();
            Top = Math.Max(0, Owner.Top + (Owner.ActualHeight - ActualHeight) / 2);
        }
    }

    private void OnBrowseFileClick(object sender, RoutedEventArgs e)
    {
        var kind = KindCombo.SelectedValue is LaunchActionKind k ? k : LaunchActionKind.Exe;
        var dialog = new OpenFileDialog
        {
            Title = kind == LaunchActionKind.Bat ? "Выберите BAT-файл" : "Выберите приложение (.exe / .lnk)",
            Filter = kind == LaunchActionKind.Bat
                ? "Пакетные файлы (*.bat;*.cmd)|*.bat;*.cmd|Все файлы (*.*)|*.*"
                : "Приложения и ярлыки (*.exe;*.lnk)|*.exe;*.lnk|Все файлы (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog(this) == true)
        {
            var chosen = dialog.FileName;
            if (kind == LaunchActionKind.Exe &&
                string.Equals(Path.GetExtension(chosen), ".lnk", StringComparison.OrdinalIgnoreCase))
            {
                var (ok, shortcut, err) = ShortcutResolver.ResolveShortcut(chosen);
                if (!ok || shortcut is null)
                {
                    AppMessageBox.Show(err ?? "Не удалось прочитать ярлык.", Title, MessageBoxButton.OK, MessageBoxImage.Warning, this);
                    return;
                }

                chosen = shortcut.TargetPath;
                if (!string.IsNullOrWhiteSpace(shortcut.Arguments))
                {
                    ArgumentsTextBox.Text = shortcut.Arguments;
                }
                if (!string.IsNullOrWhiteSpace(shortcut.WorkingDirectory))
                {
                    WorkingDirTextBox.Text = shortcut.WorkingDirectory;
                }
            }

            PathTextBox.Text = chosen;
            if (string.IsNullOrWhiteSpace(WorkingDirTextBox.Text))
            {
                WorkingDirTextBox.Text = Path.GetDirectoryName(chosen) ?? string.Empty;
            }
        }
    }

    private void OnBrowseFolderClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Выберите рабочую директорию"
        };

        if (dialog.ShowDialog(this) == true)
        {
            WorkingDirTextBox.Text = dialog.FolderName;
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var kind = KindCombo.SelectedValue is LaunchActionKind k ? k : LaunchActionKind.Exe;

        var delayRaw = DelaySecondsTextBox.Text.Trim().Replace(',', '.');
        if (!double.TryParse(delayRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out var delaySec) || delaySec < 0)
        {
            AppMessageBox.Show("Задержка должна быть неотрицательным числом (в секундах).", Title, MessageBoxButton.OK, MessageBoxImage.Warning, this);
            DelaySecondsTextBox.Focus();
            return;
        }

        ResultAction.Kind = kind;
        ResultAction.DelayAfterMs = (int)Math.Round(delaySec * 1000.0);

        if (kind == LaunchActionKind.Url)
        {
            var url = UrlTextBox.Text.Trim();
            var (isValid, _, error) = UrlLaunchService.ValidateHttpUrl(url);
            if (!isValid)
            {
                AppMessageBox.Show(error ?? "Некорректный URL.", Title, MessageBoxButton.OK, MessageBoxImage.Warning, this);
                UrlTextBox.Focus();
                return;
            }

            var name = UrlNameTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                AppMessageBox.Show("Введите понятное название для URL-действия.", Title, MessageBoxButton.OK, MessageBoxImage.Warning, this);
                UrlNameTextBox.Focus();
                return;
            }

            ResultAction.Name = name;
            ResultAction.Url = url;
            ResultAction.Browser = BrowserCombo.SelectedValue is UrlBrowser b ? b : UrlBrowser.Default;
            ResultAction.Path = string.Empty;
            ResultAction.Arguments = string.Empty;
            ResultAction.WorkingDirectory = string.Empty;
        }
        else
        {
            var path = PathTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(path))
            {
                AppMessageBox.Show("Укажите путь к файлу.", Title, MessageBoxButton.OK, MessageBoxImage.Warning, this);
                PathTextBox.Focus();
                return;
            }

            ResultAction.Path = path;
            ResultAction.Name = Path.GetFileName(path);
            ResultAction.Arguments = ArgumentsTextBox.Text.Trim();
            ResultAction.WorkingDirectory = WorkingDirTextBox.Text.Trim();
            ResultAction.LaunchIfMissing = kind == LaunchActionKind.Exe && LaunchIfMissingCheckBox.IsChecked == true;
            ResultAction.WindowStyle = WindowStyleCombo.SelectedValue is LaunchWindowStyle ws ? ws : LaunchWindowStyle.Default;
            ResultAction.Url = string.Empty;
        }

        DialogResult = true;
        Close();
    }
}

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using ClipboardVault.App.Views;
using ClipboardVault.Core.History;
using ClipboardVault.Core.Vault;

namespace ClipboardVault.App;

/// <summary>
/// Главное окно приложения с минимальным списком текстовой истории и предпросмотром.
/// </summary>
public partial class MainWindow : Window
{
    private Func<ClipboardEntry, string>? _loadContentFunc;
    private Func<string, bool>? _copyToClipboardFunc;

    public bool AllowClose { get; set; }

    public MainWindow()
    {
        InitializeComponent();
        StateChanged += OnWindowStateChanged;
        Closing += OnWindowClosing;
    }

    public void ConfigureHandlers(
        Func<ClipboardEntry, string> loadContentFunc,
        Func<string, bool> copyToClipboardFunc)
    {
        _loadContentFunc = loadContentFunc;
        _copyToClipboardFunc = copyToClipboardFunc;
    }

    public void UpdateVaultStatus(bool isUnlocked, VaultProtectionMode? mode, int entryCount)
    {
        string modeLabel = mode switch
        {
            VaultProtectionMode.DpapiCurrentUser => "без пароля (DPAPI)",
            VaultProtectionMode.Password => "с паролем (Argon2id)",
            _ => "не настроено"
        };

        string stateLabel = isUnlocked ? "разблокировано" : "заблокировано";
        VaultStatusTextBlock.Text = $"Хранилище: {stateLabel} • Режим: {modeLabel} • Записей: {entryCount}";
    }

    public void SetEntries(IReadOnlyList<ClipboardEntry> entries)
    {
        var items = entries.Select(e => new EntryListItem(e)).ToList();
        EntriesListBox.ItemsSource = items;
        EmptyListTextBlock.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (items.Count > 0)
        {
            EntriesListBox.SelectedIndex = 0;
        }
        else
        {
            PreviewMetaTextBlock.Text = string.Empty;
            PreviewTextBox.Text = "Выберите запись слева для просмотра содержимого.";
            CopySelectedButton.IsEnabled = false;
        }
    }

    public void ClearHistoryView()
    {
        EntriesListBox.ItemsSource = null;
        EmptyListTextBlock.Visibility = Visibility.Visible;
        PreviewMetaTextBlock.Text = string.Empty;
        PreviewTextBox.Text = "Хранилище заблокировано.";
        CopySelectedButton.IsEnabled = false;
    }

    private void OnEntrySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EntriesListBox.SelectedItem is not EntryListItem item || _loadContentFunc is null)
        {
            PreviewMetaTextBlock.Text = string.Empty;
            PreviewTextBox.Text = "Выберите запись слева для просмотра содержимого.";
            CopySelectedButton.IsEnabled = false;
            return;
        }

        try
        {
            string fullText = _loadContentFunc(item.Entry);
            PreviewMetaTextBlock.Text = $"{item.DateDisplay} • {item.SizeDisplay}";
            PreviewTextBox.Text = fullText;
            CopySelectedButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            PreviewMetaTextBlock.Text = "Ошибка расшифровки";
            PreviewTextBox.Text = $"Не удалось расшифровать запись: {ex.Message}";
            CopySelectedButton.IsEnabled = false;
        }
    }

    private void OnCopySelectedClick(object sender, RoutedEventArgs e)
    {
        if (_copyToClipboardFunc is null || string.IsNullOrEmpty(PreviewTextBox.Text))
        {
            return;
        }

        if (_copyToClipboardFunc(PreviewTextBox.Text))
        {
            AppMessageBox.Show("Буфер обмена", "Текст скопирован в системный буфер обмена.", AppMessageKind.Info, this);
        }
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            RootBorder.Margin = new Thickness(7);
            MaximizeButton.Content = "❐";
            MaximizeButton.ToolTip = "Восстановить";
        }
        else
        {
            RootBorder.Margin = new Thickness(0);
            MaximizeButton.Content = "□";
            MaximizeButton.ToolTip = "Развернуть";
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
        }
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private sealed class EntryListItem
    {
        public ClipboardEntry Entry { get; }
        public string DateDisplay { get; }
        public string SizeDisplay { get; }
        public string PreviewText { get; }

        public EntryListItem(ClipboardEntry entry)
        {
            Entry = entry;
            DateDisplay = entry.CreatedAtUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss");
            SizeDisplay = FormatBytes(entry.PayloadSizeBytes);
            PreviewText = string.IsNullOrEmpty(entry.PreviewText) ? "(пустая строка)" : entry.PreviewText;
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 1024)
            {
                return $"{bytes} Б";
            }

            double kb = bytes / 1024.0;
            return kb < 1024 ? $"{kb:F1} КБ" : $"{kb / 1024.0:F2} МБ";
        }
    }
}

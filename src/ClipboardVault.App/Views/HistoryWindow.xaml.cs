using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ClipboardVault.Core.History;

namespace ClipboardVault.App.Views;

public partial class HistoryWindow : Window
{
    private Func<ClipboardEntry, string>? _loadContentFunc;
    private Func<ClipboardEntry, Task<bool>>? _copyEntryToClipboardFunc;
    private Func<ClipboardEntry, IntPtr, Task>? _pasteEntryAction;
    private IntPtr _targetWindowHandle;

    public bool AllowClose { get; set; }

    public HistoryWindow()
    {
        InitializeComponent();
        StateChanged += OnWindowStateChanged;
        Closing += OnWindowClosing;
    }

    public void ConfigureHandlers(
        Func<ClipboardEntry, string> loadContentFunc,
        Func<ClipboardEntry, Task<bool>> copyEntryToClipboardFunc,
        Func<ClipboardEntry, IntPtr, Task> pasteEntryAction)
    {
        _loadContentFunc = loadContentFunc;
        _copyEntryToClipboardFunc = copyEntryToClipboardFunc;
        _pasteEntryAction = pasteEntryAction;
    }

    public void ShowForTarget(IntPtr targetWindowHandle, IReadOnlyList<ClipboardEntry> entries)
    {
        _targetWindowHandle = targetWindowHandle;
        SetEntries(entries);

        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        EntriesListBox.Focus();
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
            PasteSelectedButton.IsEnabled = false;
        }
    }

    public void ClearHistoryView()
    {
        EntriesListBox.ItemsSource = null;
        EmptyListTextBlock.Visibility = Visibility.Visible;
        PreviewMetaTextBlock.Text = string.Empty;
        PreviewTextBox.Text = "Хранилище заблокировано.";
        CopySelectedButton.IsEnabled = false;
        PasteSelectedButton.IsEnabled = false;
    }

    private void OnEntrySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EntriesListBox.SelectedItem is not EntryListItem item || _loadContentFunc is null)
        {
            PreviewMetaTextBlock.Text = string.Empty;
            PreviewTextBox.Text = "Выберите запись слева для просмотра содержимого.";
            CopySelectedButton.IsEnabled = false;
            PasteSelectedButton.IsEnabled = false;
            return;
        }

        try
        {
            if (item.Entry.Type == ClipboardEntryType.FileGroup)
            {
                var sb = new StringBuilder();
                sb.AppendLine($"Группа файлов ({item.Entry.Files.Count} шт., общий размер: {item.SizeDisplay}):");
                sb.AppendLine();
                foreach (StoredFileItem file in item.Entry.Files)
                {
                    sb.AppendLine($"• {file.FileName} — {FormatBytes(file.SizeBytes)}");
                }

                PreviewMetaTextBlock.Text = $"{item.DateDisplay} • {item.SizeDisplay}";
                PreviewTextBox.Text = sb.ToString();
                CopySelectedButton.IsEnabled = true;
                PasteSelectedButton.IsEnabled = _targetWindowHandle != IntPtr.Zero;
                return;
            }

            string fullText = _loadContentFunc(item.Entry);
            PreviewMetaTextBlock.Text = $"{item.DateDisplay} • {item.SizeDisplay}";
            PreviewTextBox.Text = fullText;
            CopySelectedButton.IsEnabled = true;
            PasteSelectedButton.IsEnabled = _targetWindowHandle != IntPtr.Zero;
        }
        catch (Exception ex)
        {
            PreviewMetaTextBlock.Text = "Ошибка расшифровки";
            PreviewTextBox.Text = $"Не удалось расшифровать запись: {ex.Message}";
            CopySelectedButton.IsEnabled = false;
            PasteSelectedButton.IsEnabled = false;
        }
    }

    private void OnEntriesDoubleClick(object sender, MouseButtonEventArgs e)
    {
        PasteSelected();
    }

    private void OnPasteSelectedClick(object sender, RoutedEventArgs e)
    {
        PasteSelected();
    }

    private async void PasteSelected()
    {
        if (EntriesListBox.SelectedItem is not EntryListItem item || _pasteEntryAction is null)
        {
            return;
        }

        IntPtr target = _targetWindowHandle;
        Hide();
        await _pasteEntryAction(item.Entry, target);
    }

    private async void OnCopySelectedClick(object sender, RoutedEventArgs e)
    {
        if (EntriesListBox.SelectedItem is not EntryListItem item || _copyEntryToClipboardFunc is null)
        {
            return;
        }

        CopySelectedButton.IsEnabled = false;
        try
        {
            if (await _copyEntryToClipboardFunc(item.Entry))
            {
                string message = item.Entry.Type == ClipboardEntryType.FileGroup
                    ? "Файлы помещены в системный буфер обмена."
                    : "Текст скопирован в системный буфер обмена.";
                AppMessageBox.Show("Буфер обмена", message, AppMessageKind.Info, this);
            }
        }
        finally
        {
            CopySelectedButton.IsEnabled = EntriesListBox.SelectedItem is EntryListItem;
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Hide();
        }
        else if (e.Key == Key.Enter && EntriesListBox.SelectedItem is EntryListItem)
        {
            e.Handled = true;
            PasteSelected();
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
        Hide();
    }

    private sealed class EntryListItem
    {
        private static readonly Brush TextBadgeBrush = new SolidColorBrush(Color.FromRgb(37, 99, 235));
        private static readonly Brush FileBadgeBrush = new SolidColorBrush(Color.FromRgb(13, 148, 136));

        public ClipboardEntry Entry { get; }
        public string TypeLabel { get; }
        public Brush TypeBadgeBrush { get; }
        public string DateDisplay { get; }
        public string SizeDisplay { get; }
        public string PreviewText { get; }

        public EntryListItem(ClipboardEntry entry)
        {
            Entry = entry;
            if (entry.Type == ClipboardEntryType.FileGroup)
            {
                TypeLabel = entry.Files.Count == 1 ? "Файл" : $"Файлы ({entry.Files.Count})";
                TypeBadgeBrush = FileBadgeBrush;
            }
            else
            {
                TypeLabel = "Текст";
                TypeBadgeBrush = TextBadgeBrush;
            }

            DateDisplay = entry.CreatedAtUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss");
            SizeDisplay = FormatBytes(entry.PayloadSizeBytes);
            PreviewText = string.IsNullOrEmpty(entry.PreviewText) ? "(пустая строка)" : entry.PreviewText;
        }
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

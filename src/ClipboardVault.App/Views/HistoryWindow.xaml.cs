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
    private Func<string?, IReadOnlyList<ClipboardEntry>>? _searchFunc;
    private Func<ClipboardEntry, string>? _loadContentFunc;
    private Func<ClipboardEntry, Task<bool>>? _copyEntryToClipboardFunc;
    private Func<ClipboardEntry, IntPtr, Task>? _pasteEntryAction;
    private Action<Guid, string>? _updateTextAction;
    private Action<Guid>? _togglePinAction;
    private Action<Guid>? _deleteEntryAction;
    private Action? _clearAllAction;

    private IntPtr _targetWindowHandle;
    private bool _isEditing;
    private string _originalEditText = string.Empty;

    public bool AllowClose { get; set; }

    public HistoryWindow()
    {
        InitializeComponent();
        StateChanged += OnWindowStateChanged;
        Closing += OnWindowClosing;
    }

    public void ConfigureHandlers(
        Func<string?, IReadOnlyList<ClipboardEntry>> searchFunc,
        Func<ClipboardEntry, string> loadContentFunc,
        Func<ClipboardEntry, Task<bool>> copyEntryToClipboardFunc,
        Func<ClipboardEntry, IntPtr, Task> pasteEntryAction,
        Action<Guid, string> updateTextAction,
        Action<Guid> togglePinAction,
        Action<Guid> deleteEntryAction,
        Action clearAllAction)
    {
        _searchFunc = searchFunc;
        _loadContentFunc = loadContentFunc;
        _copyEntryToClipboardFunc = copyEntryToClipboardFunc;
        _pasteEntryAction = pasteEntryAction;
        _updateTextAction = updateTextAction;
        _togglePinAction = togglePinAction;
        _deleteEntryAction = deleteEntryAction;
        _clearAllAction = clearAllAction;
    }

    public void ShowForTarget(IntPtr targetWindowHandle, IReadOnlyList<ClipboardEntry> entries)
    {
        _targetWindowHandle = targetWindowHandle;
        ExitEditMode(restoreOriginalText: false);
        SearchTextBox.Text = string.Empty;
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

    public void RefreshCurrentFilter(Guid? selectEntryId = null)
    {
        if (_searchFunc is null)
        {
            return;
        }

        IReadOnlyList<ClipboardEntry> filtered = _searchFunc(SearchTextBox.Text);
        SetEntries(filtered, selectEntryId);
    }

    public void SetEntries(IReadOnlyList<ClipboardEntry> entries, Guid? selectEntryId = null)
    {
        var items = entries.Select(e => new EntryListItem(e)).ToList();
        EntriesListBox.ItemsSource = items;
        CountTextBlock.Text = $"Записей: {items.Count}";
        ClearAllButton.IsEnabled = items.Count > 0 || !string.IsNullOrWhiteSpace(SearchTextBox.Text);

        if (items.Count == 0)
        {
            EmptyListTextBlock.Text = string.IsNullOrWhiteSpace(SearchTextBox.Text)
                ? "История пуста.\nВыделите текст или файлы и нажмите Alt+C."
                : "По вашему запросу ничего не найдено.";
            EmptyListTextBlock.Visibility = Visibility.Visible;
            ResetPreview();
            return;
        }

        EmptyListTextBlock.Visibility = Visibility.Collapsed;

        int indexToSelect = 0;
        if (selectEntryId.HasValue)
        {
            int foundIndex = items.FindIndex(i => i.Entry.Id == selectEntryId.Value);
            if (foundIndex >= 0)
            {
                indexToSelect = foundIndex;
            }
        }

        EntriesListBox.SelectedIndex = indexToSelect;
    }

    public void ClearHistoryView()
    {
        ExitEditMode(restoreOriginalText: false);
        EntriesListBox.ItemsSource = null;
        CountTextBlock.Text = "Записей: 0";
        EmptyListTextBlock.Text = "Хранилище заблокировано.";
        EmptyListTextBlock.Visibility = Visibility.Visible;
        ResetPreview();
        PreviewTextBox.Text = "Хранилище заблокировано.";
    }

    private void ResetPreview()
    {
        PreviewMetaTextBlock.Text = string.Empty;
        PreviewTextBox.Text = "Выберите запись слева для просмотра содержимого.";
        CopySelectedButton.IsEnabled = false;
        PasteSelectedButton.IsEnabled = false;
        PinButton.IsEnabled = false;
        PinButton.Content = "Закрепить";
        EditButton.IsEnabled = false;
        DeleteButton.IsEnabled = false;
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholderTextBlock.Visibility = string.IsNullOrEmpty(SearchTextBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        ExitEditMode(restoreOriginalText: false);
        Guid? selectedId = (EntriesListBox.SelectedItem as EntryListItem)?.Entry.Id;
        RefreshCurrentFilter(selectedId);
    }

    private void OnEntrySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ExitEditMode(restoreOriginalText: false);

        if (EntriesListBox.SelectedItem is not EntryListItem item || _loadContentFunc is null)
        {
            ResetPreview();
            return;
        }

        PinButton.IsEnabled = true;
        PinButton.Content = item.Entry.IsPinned ? "Открепить" : "Закрепить";
        DeleteButton.IsEnabled = true;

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
                EditButton.IsEnabled = false;
                CopySelectedButton.IsEnabled = true;
                PasteSelectedButton.IsEnabled = _targetWindowHandle != IntPtr.Zero;
                return;
            }

            string fullText = _loadContentFunc(item.Entry);
            PreviewMetaTextBlock.Text = $"{item.DateDisplay} • {item.SizeDisplay}";
            PreviewTextBox.Text = fullText;
            EditButton.IsEnabled = true;
            CopySelectedButton.IsEnabled = true;
            PasteSelectedButton.IsEnabled = _targetWindowHandle != IntPtr.Zero;
        }
        catch (Exception ex)
        {
            PreviewMetaTextBlock.Text = "Ошибка расшифровки";
            PreviewTextBox.Text = $"Не удалось расшифровать запись: {ex.Message}";
            EditButton.IsEnabled = false;
            CopySelectedButton.IsEnabled = false;
            PasteSelectedButton.IsEnabled = false;
        }
    }

    private void OnEditClick(object sender, RoutedEventArgs e)
    {
        if (EntriesListBox.SelectedItem is not EntryListItem item || item.Entry.Type != ClipboardEntryType.Text)
        {
            return;
        }

        _isEditing = true;
        _originalEditText = PreviewTextBox.Text;
        PreviewTextBox.IsReadOnly = false;
        PreviewBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(59, 130, 246));
        EditActionsPanel.Visibility = Visibility.Visible;
        EditButton.IsEnabled = false;
        PasteSelectedButton.IsEnabled = false;
        CopySelectedButton.IsEnabled = false;
        PreviewTextBox.Focus();
        PreviewTextBox.CaretIndex = PreviewTextBox.Text.Length;
    }

    private void OnSaveEditClick(object sender, RoutedEventArgs e)
    {
        if (EntriesListBox.SelectedItem is not EntryListItem item || _updateTextAction is null)
        {
            return;
        }

        string updatedText = PreviewTextBox.Text;
        try
        {
            _updateTextAction(item.Entry.Id, updatedText);
            ExitEditMode(restoreOriginalText: false);
            RefreshCurrentFilter(item.Entry.Id);
        }
        catch (Exception ex)
        {
            AppMessageBox.Show("Ошибка сохранения", $"Не удалось сохранить изменения: {ex.Message}", AppMessageKind.Error, this);
        }
    }

    private void OnCancelEditClick(object sender, RoutedEventArgs e)
    {
        ExitEditMode(restoreOriginalText: true);
    }

    private void ExitEditMode(bool restoreOriginalText)
    {
        if (!_isEditing)
        {
            return;
        }

        _isEditing = false;
        PreviewTextBox.IsReadOnly = true;
        PreviewBorder.SetResourceReference(Border.BorderBrushProperty, "ThemeInnerPanelBorderBrush");
        EditActionsPanel.Visibility = Visibility.Collapsed;

        if (restoreOriginalText)
        {
            PreviewTextBox.Text = _originalEditText;
        }

        if (EntriesListBox.SelectedItem is EntryListItem item)
        {
            EditButton.IsEnabled = item.Entry.Type == ClipboardEntryType.Text;
            CopySelectedButton.IsEnabled = true;
            PasteSelectedButton.IsEnabled = _targetWindowHandle != IntPtr.Zero;
        }
    }

    private void OnPinToggleClick(object sender, RoutedEventArgs e)
    {
        if (EntriesListBox.SelectedItem is not EntryListItem item || _togglePinAction is null)
        {
            return;
        }

        try
        {
            _togglePinAction(item.Entry.Id);
            RefreshCurrentFilter(item.Entry.Id);
        }
        catch (Exception ex)
        {
            AppMessageBox.Show("Ошибка", $"Не удалось изменить закрепление: {ex.Message}", AppMessageKind.Error, this);
        }
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (EntriesListBox.SelectedItem is not EntryListItem item || _deleteEntryAction is null)
        {
            return;
        }

        bool confirmed = AppMessageBox.Confirm(
            "Удаление записи",
            "Удалить выбранную запись из зашифрованного хранилища?",
            confirmText: "Удалить",
            cancelText: "Отмена",
            kind: AppMessageKind.Warning,
            isDangerConfirm: true,
            owner: this);

        if (!confirmed)
        {
            return;
        }

        try
        {
            _deleteEntryAction(item.Entry.Id);
            RefreshCurrentFilter();
        }
        catch (Exception ex)
        {
            AppMessageBox.Show("Ошибка удаления", $"Не удалось удалить запись: {ex.Message}", AppMessageKind.Error, this);
        }
    }

    private void OnClearAllClick(object sender, RoutedEventArgs e)
    {
        if (_clearAllAction is null)
        {
            return;
        }

        bool confirmed = AppMessageBox.Confirm(
            "Очистка всей истории",
            "Удалить ВСЕ записи из истории, включая закреплённые?\n\nЭто действие необратимо.",
            confirmText: "Очистить всё",
            cancelText: "Отмена",
            kind: AppMessageKind.Warning,
            isDangerConfirm: true,
            owner: this);

        if (!confirmed)
        {
            return;
        }

        try
        {
            _clearAllAction();
            SearchTextBox.Text = string.Empty;
            RefreshCurrentFilter();
        }
        catch (Exception ex)
        {
            AppMessageBox.Show("Ошибка очистки", $"Не удалось очистить историю: {ex.Message}", AppMessageKind.Error, this);
        }
    }

    private void OnEntriesDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (!_isEditing)
        {
            PasteSelected();
        }
    }

    private void OnPasteSelectedClick(object sender, RoutedEventArgs e)
    {
        PasteSelected();
    }

    private async void PasteSelected()
    {
        if (_isEditing || EntriesListBox.SelectedItem is not EntryListItem item || _pasteEntryAction is null)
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
            CopySelectedButton.IsEnabled = EntriesListBox.SelectedItem is EntryListItem && !_isEditing;
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (_isEditing)
            {
                ExitEditMode(restoreOriginalText: true);
            }
            else
            {
                Hide();
            }
        }
        else if (e.Key == Key.Enter && !_isEditing && EntriesListBox.SelectedItem is EntryListItem)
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
        public Visibility PinBadgeVisibility { get; }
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

            PinBadgeVisibility = entry.IsPinned ? Visibility.Visible : Visibility.Collapsed;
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

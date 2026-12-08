using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ClipboardVault.App.Models;
using ClipboardVault.Core.Formatting;
using ClipboardVault.Core.History;

namespace ClipboardVault.App.Views;

public partial class HistoryWindow : Window
{
    private Func<string?, CancellationToken, Task<IReadOnlyList<ClipboardEntry>>>? _searchFunc;
    private Func<ClipboardEntry, string>? _loadContentFunc;
    private Func<ClipboardEntry, Task<bool>>? _copyEntryToClipboardFunc;
    private Func<ClipboardEntry, IntPtr, Task>? _pasteEntryAction;
    private Action<Guid, string>? _updateTextAction;
    private Action<Guid>? _togglePinAction;
    private Action<Guid>? _deleteEntryAction;
    private Action? _clearAllAction;

    private IntPtr _targetWindowHandle;
    private bool _isEditing;
    private bool _suppressSelectionGuard;
    private string _originalEditText = string.Empty;
    private string _saveHotkeyDisplay = "Alt+C";
    private EntryListItem? _editingItem;
    private CancellationTokenSource? _searchCts;
    private CancellationTokenSource? _statusCts;

    public bool AllowClose { get; set; }

    public HistoryWindow()
    {
        InitializeComponent();
        StateChanged += OnWindowStateChanged;
        Closing += OnWindowClosing;
    }

    public void ConfigureHandlers(
        Func<string?, CancellationToken, Task<IReadOnlyList<ClipboardEntry>>> searchFunc,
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

    public void SetSaveHotkeyDisplay(string displayName)
    {
        _saveHotkeyDisplay = displayName;
        if (EmptyListTextBlock.Visibility == Visibility.Visible && string.IsNullOrWhiteSpace(SearchTextBox.Text))
        {
            EmptyListTextBlock.Text = $"История пуста.\nВыделите текст или файлы и нажмите {_saveHotkeyDisplay}.";
        }
    }

    public void ShowForTarget(IntPtr targetWindowHandle, IReadOnlyList<ClipboardEntry> entries)
    {
        _targetWindowHandle = targetWindowHandle;
        ListHeaderTextBlock.Text = targetWindowHandle != IntPtr.Zero
            ? "Записи (Enter или двойной клик — вставить)"
            : "Записи истории";
        ExitEditMode(restoreOriginalText: false);
        _searchCts?.Cancel();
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

    public async Task RefreshCurrentFilterAsync(Guid? selectEntryId = null)
    {
        if (_searchFunc is null)
        {
            return;
        }

        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        CancellationToken token = _searchCts.Token;

        string query = SearchTextBox.Text;
        try
        {
            IReadOnlyList<ClipboardEntry> filtered = await _searchFunc(query, token);
            if (!token.IsCancellationRequested)
            {
                SetEntries(filtered, selectEntryId);
            }
        }
        catch (OperationCanceledException)
        {
            // Поиск отменён новым вводом.
        }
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
                ? $"История пуста.\nВыделите текст или файлы и нажмите {_saveHotkeyDisplay}."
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
        _searchCts?.Cancel();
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

    private async void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholderTextBlock.Visibility = string.IsNullOrEmpty(SearchTextBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        ExitEditMode(restoreOriginalText: false);

        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        CancellationToken token = _searchCts.Token;

        try
        {
            await Task.Delay(150, token);
            await RefreshCurrentFilterAsync((EntriesListBox.SelectedItem as EntryListItem)?.Entry.Id);
        }
        catch (OperationCanceledException)
        {
            // Отменено новым вводом.
        }
    }

    private void OnEntrySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionGuard)
        {
            return;
        }

        if (_isEditing && _editingItem is not null && !ReferenceEquals(EntriesListBox.SelectedItem, _editingItem))
        {
            bool discard = AppMessageBox.Confirm(
                "Несохранённые изменения",
                "Текст был изменён, но не сохранён. Отменить изменения и перейти к другой записи?",
                confirmText: "Отменить изменения",
                cancelText: "Продолжить правку",
                kind: AppMessageKind.Warning,
                owner: this);

            if (!discard)
            {
                _suppressSelectionGuard = true;
                EntriesListBox.SelectedItem = _editingItem;
                _suppressSelectionGuard = false;
                return;
            }
        }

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
                    sb.AppendLine($"• {file.FileName} — {ByteSizeFormatter.Format(file.SizeBytes)}");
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
        _editingItem = item;
        _originalEditText = PreviewTextBox.Text;
        PreviewTextBox.IsReadOnly = false;
        PreviewBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(59, 130, 246));
        EditActionsPanel.Visibility = Visibility.Visible;
        NormalActionsPanel.Visibility = Visibility.Collapsed;
        InlineStatusTextBlock.Visibility = Visibility.Collapsed;
        EditButton.IsEnabled = false;
        PreviewTextBox.Focus();
        PreviewTextBox.CaretIndex = PreviewTextBox.Text.Length;
    }

    private async void OnSaveEditClick(object sender, RoutedEventArgs e)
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
            await RefreshCurrentFilterAsync(item.Entry.Id);
            ShowInlineStatus("Изменения сохранены");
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
        _editingItem = null;
        PreviewTextBox.IsReadOnly = true;
        PreviewBorder.SetResourceReference(Border.BorderBrushProperty, "ThemeInnerPanelBorderBrush");
        EditActionsPanel.Visibility = Visibility.Collapsed;
        NormalActionsPanel.Visibility = Visibility.Visible;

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

    private async void OnPinToggleClick(object sender, RoutedEventArgs e)
    {
        if (EntriesListBox.SelectedItem is not EntryListItem item || _togglePinAction is null)
        {
            return;
        }

        try
        {
            _togglePinAction(item.Entry.Id);
            await RefreshCurrentFilterAsync(item.Entry.Id);
        }
        catch (Exception ex)
        {
            AppMessageBox.Show("Ошибка", $"Не удалось изменить закрепление: {ex.Message}", AppMessageKind.Error, this);
        }
    }

    private async void OnDeleteClick(object sender, RoutedEventArgs e)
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
            await RefreshCurrentFilterAsync();
        }
        catch (Exception ex)
        {
            AppMessageBox.Show("Ошибка удаления", $"Не удалось удалить запись: {ex.Message}", AppMessageKind.Error, this);
        }
    }

    private async void OnClearAllClick(object sender, RoutedEventArgs e)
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
            await RefreshCurrentFilterAsync();
        }
        catch (Exception ex)
        {
            AppMessageBox.Show("Ошибка очистки", $"Не удалось очистить историю: {ex.Message}", AppMessageKind.Error, this);
        }
    }

    private void OnEntriesDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (!_isEditing && _targetWindowHandle != IntPtr.Zero)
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
        if (_isEditing || _targetWindowHandle == IntPtr.Zero ||
            EntriesListBox.SelectedItem is not EntryListItem item || _pasteEntryAction is null)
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
                    ? "Файлы помещены в буфер обмена"
                    : "Текст скопирован в буфер обмена";
                ShowInlineStatus(message);
            }
        }
        finally
        {
            CopySelectedButton.IsEnabled = EntriesListBox.SelectedItem is EntryListItem && !_isEditing;
        }
    }

    private async void ShowInlineStatus(string message)
    {
        _statusCts?.Cancel();
        _statusCts?.Dispose();
        _statusCts = new CancellationTokenSource();
        CancellationToken token = _statusCts.Token;

        InlineStatusTextBlock.Text = message;
        InlineStatusTextBlock.Visibility = Visibility.Visible;

        try
        {
            await Task.Delay(3000, token);
            if (!token.IsCancellationRequested)
            {
                InlineStatusTextBlock.Visibility = Visibility.Collapsed;
            }
        }
        catch (OperationCanceledException)
        {
            // Обновлено новым сообщением.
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

            return;
        }

        if (e.Key == Key.Enter && !_isEditing && _targetWindowHandle != IntPtr.Zero &&
            EntriesListBox.SelectedItem is EntryListItem)
        {
            bool focusInListOrSearch = EntriesListBox.IsKeyboardFocusWithin || SearchTextBox.IsKeyboardFocusWithin;
            if (focusInListOrSearch)
            {
                e.Handled = true;
                PasteSelected();
            }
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
}

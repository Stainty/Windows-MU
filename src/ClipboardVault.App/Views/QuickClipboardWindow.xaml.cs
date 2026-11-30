using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ClipboardVault.Core.History;

namespace ClipboardVault.App.Views;

public partial class QuickClipboardWindow : Window
{
    private readonly List<QuickItemViewModel> _items = new();
    private Func<ClipboardEntry, IntPtr, Task>? _pasteEntryAction;
    private IntPtr _targetWindowHandle;
    private bool _isSyncingScroll;
    private int _selectedIndex;

    public bool AllowClose { get; set; }

    public QuickClipboardWindow()
    {
        InitializeComponent();
        Deactivated += (_, _) => HidePopup();
        Closing += OnWindowClosing;
    }

    public void ConfigureHandler(Func<ClipboardEntry, IntPtr, Task> pasteEntryAction)
    {
        _pasteEntryAction = pasteEntryAction;
    }

    public void ShowNearCursor(IntPtr targetWindowHandle, IReadOnlyList<ClipboardEntry> entries)
    {
        _targetWindowHandle = targetWindowHandle;
        _items.Clear();

        foreach (ClipboardEntry entry in entries)
        {
            _items.Add(new QuickItemViewModel(entry));
        }

        ItemsList.ItemsSource = null;
        ItemsList.ItemsSource = _items;

        EmptyHintTextBlock.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _selectedIndex = _items.Count > 0 ? 0 : -1;
        UpdateSelectionStates();

        PanelScrollViewer.ScrollToVerticalOffset(0);
        UpdateLayout();
        PositionNearCursor();

        if (!IsVisible)
        {
            Show();
        }

        Activate();
        Focus();
        Dispatcher.BeginInvoke(SyncExternalScrollBar);
    }

    private void PositionNearCursor()
    {
        if (!NativeMethods.GetCursorPos(out POINT cursor))
        {
            return;
        }

        IntPtr monitor = NativeMethods.MonitorFromPoint(cursor, 2 /* MONITOR_DEFAULTTONEAREST */);
        var monitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(monitor, ref monitorInfo))
        {
            return;
        }

        double scaleX = 1.0;
        double scaleY = 1.0;
        PresentationSource? source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            Matrix m = source.CompositionTarget.TransformFromDevice;
            scaleX = m.M11;
            scaleY = m.M22;
        }

        double cursorX = cursor.X * scaleX;
        double cursorY = cursor.Y * scaleY;
        double workLeft = monitorInfo.rcWork.Left * scaleX;
        double workTop = monitorInfo.rcWork.Top * scaleY;
        double workRight = monitorInfo.rcWork.Right * scaleX;
        double workBottom = monitorInfo.rcWork.Bottom * scaleY;

        double width = ActualWidth > 0 ? ActualWidth : Width;
        double height = ActualHeight > 0 ? ActualHeight : 200;

        double targetX = cursorX + 12;
        double targetY = cursorY + 12;

        if (targetX + width > workRight)
        {
            targetX = Math.Max(workLeft, cursorX - width - 8);
        }

        if (targetY + height > workBottom)
        {
            targetY = Math.Max(workTop, cursorY - height - 8);
        }

        Left = Math.Max(workLeft, targetX);
        Top = Math.Max(workTop, targetY);
    }

    private void OnPanelScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        SyncExternalScrollBar();
    }

    private void SyncExternalScrollBar()
    {
        if (_isSyncingScroll)
        {
            return;
        }

        _isSyncingScroll = true;
        try
        {
            double scrollable = PanelScrollViewer.ScrollableHeight;
            if (scrollable > 0.5)
            {
                ExternalScrollBar.Maximum = scrollable;
                ExternalScrollBar.ViewportSize = PanelScrollViewer.ViewportHeight;
                ExternalScrollBar.Value = PanelScrollViewer.VerticalOffset;
                ExternalScrollBar.Visibility = Visibility.Visible;
            }
            else
            {
                ExternalScrollBar.Visibility = Visibility.Collapsed;
            }
        }
        finally
        {
            _isSyncingScroll = false;
        }
    }

    private void OnExternalScrollBarValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isSyncingScroll)
        {
            return;
        }

        _isSyncingScroll = true;
        try
        {
            PanelScrollViewer.ScrollToVerticalOffset(e.NewValue);
        }
        finally
        {
            _isSyncingScroll = false;
        }
    }

    private async void OnItemClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is Border { DataContext: QuickItemViewModel vm })
        {
            await PasteItemAsync(vm.Entry);
        }
    }

    private async void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            HidePopup();
        }
        else if (e.Key == Key.Down && _items.Count > 0)
        {
            e.Handled = true;
            _selectedIndex = Math.Min(_items.Count - 1, _selectedIndex + 1);
            UpdateSelectionStates();
            ScrollSelectedIntoView();
        }
        else if (e.Key == Key.Up && _items.Count > 0)
        {
            e.Handled = true;
            _selectedIndex = Math.Max(0, _selectedIndex - 1);
            UpdateSelectionStates();
            ScrollSelectedIntoView();
        }
        else if (e.Key == Key.Enter && _selectedIndex >= 0 && _selectedIndex < _items.Count)
        {
            e.Handled = true;
            await PasteItemAsync(_items[_selectedIndex].Entry);
        }
    }

    private void UpdateSelectionStates()
    {
        for (int i = 0; i < _items.Count; i++)
        {
            _items[i].IsSelected = i == _selectedIndex;
        }
    }

    private void ScrollSelectedIntoView()
    {
        if (_selectedIndex < 0)
        {
            return;
        }

        const double itemHeight = 61.0; // 56 + 5 margin
        double itemTop = _selectedIndex * itemHeight;
        double itemBottom = itemTop + itemHeight;
        double viewTop = PanelScrollViewer.VerticalOffset;
        double viewBottom = viewTop + PanelScrollViewer.ViewportHeight;

        if (itemTop < viewTop)
        {
            PanelScrollViewer.ScrollToVerticalOffset(itemTop);
        }
        else if (itemBottom > viewBottom)
        {
            PanelScrollViewer.ScrollToVerticalOffset(itemBottom - PanelScrollViewer.ViewportHeight);
        }
    }

    private async Task PasteItemAsync(ClipboardEntry entry)
    {
        IntPtr target = _targetWindowHandle;
        HidePopup();

        if (_pasteEntryAction is not null)
        {
            await _pasteEntryAction(entry, target);
        }
    }

    private void HidePopup()
    {
        if (IsVisible)
        {
            Hide();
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

    private sealed class QuickItemViewModel : INotifyPropertyChanged
    {
        private static readonly Brush TextBadgeBrush = new SolidColorBrush(Color.FromRgb(37, 99, 235));
        private static readonly Brush FileBadgeBrush = new SolidColorBrush(Color.FromRgb(13, 148, 136));
        private bool _isSelected;

        public ClipboardEntry Entry { get; }
        public string TypeLabel { get; }
        public Brush TypeBadgeBrush { get; }
        public Visibility PinBadgeVisibility { get; }
        public string TimeDisplay { get; }
        public string PreviewText { get; }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public QuickItemViewModel(ClipboardEntry entry)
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
            TimeDisplay = entry.CreatedAtUtc.ToLocalTime().ToString("HH:mm");
            PreviewText = string.IsNullOrEmpty(entry.PreviewText) ? "(пустая строка)" : entry.PreviewText;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private static class NativeMethods
    {
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        public static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
    }
}

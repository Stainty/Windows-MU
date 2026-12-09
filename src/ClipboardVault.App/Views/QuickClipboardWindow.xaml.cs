using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using ClipboardVault.App.Models;
using ClipboardVault.Core.History;

namespace ClipboardVault.App.Views;

public partial class QuickClipboardWindow : Window
{
    private const int WhMouseLl = 14;
    private const int WmLButtonDown = 0x0201;
    private const int WmRButtonDown = 0x0204;
    private const int WmMButtonDown = 0x0207;

    private readonly List<EntryListItem> _items = new();
    private readonly NativeMethods.LowLevelMouseProc _outsideMouseProc;
    private Func<ClipboardEntry, IntPtr, Task>? _pasteEntryAction;
    private IntPtr _targetWindowHandle;
    private IntPtr _outsideMouseHook;
    private IntPtr _windowHwnd;
    private bool _isSyncingScroll;
    private int _selectedIndex;

    public bool AllowClose { get; set; }

    public QuickClipboardWindow()
    {
        InitializeComponent();
        _outsideMouseProc = OutsideMouseHookCallback;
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
            _items.Add(new EntryListItem(entry));
        }

        ItemsList.ItemsSource = null;
        ItemsList.ItemsSource = _items;

        EmptyHintTextBlock.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _selectedIndex = _items.Count > 0 ? 0 : -1;
        UpdateSelectionStates();

        PanelScrollViewer.ScrollToVerticalOffset(0);
        if (!IsVisible)
        {
            Show();
        }

        UpdateLayout();
        _windowHwnd = new WindowInteropHelper(this).Handle;
        PositionNearCursorPhysical();
        InstallOutsideClickHook();

        if (_windowHwnd != IntPtr.Zero)
        {
            NativeMethods.SetForegroundWindow(_windowHwnd);
        }

        Activate();
        Focus();
        Dispatcher.BeginInvoke(SyncExternalScrollBar);
    }

    private void PositionNearCursorPhysical()
    {
        if (!NativeMethods.GetCursorPos(out POINT cursor))
        {
            return;
        }

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        IntPtr monitor = NativeMethods.MonitorFromPoint(cursor, 2 /* MONITOR_DEFAULTTONEAREST */);
        var monitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(monitor, ref monitorInfo))
        {
            return;
        }

        double windowScale = GetWindowScale(hwnd, monitor);
        int physWidth = Math.Max(1, (int)Math.Round((ActualWidth > 0 ? ActualWidth : 324) * windowScale));
        int physHeight = Math.Max(1, (int)Math.Round((ActualHeight > 0 ? ActualHeight : 210) * windowScale));
        int offset = (int)Math.Round(12 * windowScale);

        int physX = cursor.X + offset;
        int physY = cursor.Y + offset;

        if (physX + physWidth > monitorInfo.rcWork.Right)
        {
            physX = Math.Max(monitorInfo.rcWork.Left, cursor.X - physWidth - offset);
        }

        if (physY + physHeight > monitorInfo.rcWork.Bottom)
        {
            physY = Math.Max(monitorInfo.rcWork.Top, cursor.Y - physHeight - offset);
        }

        physX = Math.Max(monitorInfo.rcWork.Left, physX);
        physY = Math.Max(monitorInfo.rcWork.Top, physY);

        const uint swpNoSize = 0x0001;
        const uint swpNoZOrder = 0x0004;
        const uint swpNoActivate = 0x0010;
        NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, physX, physY, 0, 0, swpNoSize | swpNoZOrder | swpNoActivate);
    }

    private static double GetWindowScale(IntPtr hwnd, IntPtr hMonitor)
    {
        try
        {
            uint winDpi = NativeMethods.GetDpiForWindow(hwnd);
            if (winDpi >= 96)
            {
                return winDpi / 96.0;
            }
        }
        catch
        {
            // Fallback ниже.
        }

        try
        {
            int hr = NativeMethods.GetDpiForMonitor(hMonitor, 0 /* MDT_EFFECTIVE_DPI */, out uint dpiX, out _);
            if (hr == 0 && dpiX >= 96)
            {
                return dpiX / 96.0;
            }
        }
        catch
        {
            // Fallback для систем без shcore.dll.
        }

        return 1.0;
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
        if (sender is Border { DataContext: EntryListItem vm })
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
        else
        {
            int numberIndex = GetNumberKeyIndex(e.Key);
            if (numberIndex >= 0 && numberIndex < _items.Count)
            {
                e.Handled = true;
                await PasteItemAsync(_items[numberIndex].Entry);
            }
        }
    }

    private static int GetNumberKeyIndex(Key key) => key switch
    {
        Key.D1 or Key.NumPad1 => 0,
        Key.D2 or Key.NumPad2 => 1,
        Key.D3 or Key.NumPad3 => 2,
        Key.D4 or Key.NumPad4 => 3,
        Key.D5 or Key.NumPad5 => 4,
        Key.D6 or Key.NumPad6 => 5,
        Key.D7 or Key.NumPad7 => 6,
        Key.D8 or Key.NumPad8 => 7,
        Key.D9 or Key.NumPad9 => 8,
        _ => -1
    };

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

    private void InstallOutsideClickHook()
    {
        if (_outsideMouseHook != IntPtr.Zero)
        {
            return;
        }

        using Process currentProcess = Process.GetCurrentProcess();
        using ProcessModule? mainModule = currentProcess.MainModule;
        IntPtr moduleHandle = mainModule is not null
            ? NativeMethods.GetModuleHandle(mainModule.ModuleName)
            : IntPtr.Zero;

        _outsideMouseHook = NativeMethods.SetWindowsHookEx(WhMouseLl, _outsideMouseProc, moduleHandle, 0);
    }

    private void UninstallOutsideClickHook()
    {
        if (_outsideMouseHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_outsideMouseHook);
            _outsideMouseHook = IntPtr.Zero;
        }
    }

    private IntPtr OutsideMouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _windowHwnd != IntPtr.Zero)
        {
            int msg = wParam.ToInt32();
            if (msg is WmLButtonDown or WmRButtonDown or WmMButtonDown)
            {
                var hookStruct = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                if (NativeMethods.GetWindowRect(_windowHwnd, out RECT rect))
                {
                    bool inside = hookStruct.Pt.X >= rect.Left &&
                                  hookStruct.Pt.X <= rect.Right &&
                                  hookStruct.Pt.Y >= rect.Top &&
                                  hookStruct.Pt.Y <= rect.Bottom;
                    if (!inside)
                    {
                        Dispatcher.BeginInvoke(HidePopup);
                    }
                }
            }
        }

        return NativeMethods.CallNextHookEx(_outsideMouseHook, nCode, wParam, lParam);
    }

    private void HidePopup()
    {
        UninstallOutsideClickHook();
        if (IsVisible)
        {
            Hide();
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        UninstallOutsideClickHook();
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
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

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT Pt;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr DwExtraInfo;
    }

    private static class NativeMethods
    {
        public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        public static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("shcore.dll")]
        public static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll")]
        public static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr GetModuleHandle(string? lpModuleName);
    }
}

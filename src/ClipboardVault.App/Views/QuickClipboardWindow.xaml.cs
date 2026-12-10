using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using ClipboardVault.App.Models;
using ClipboardVault.Core.History;
using ClipboardVault.Infrastructure.Services;

namespace ClipboardVault.App.Views;

public partial class QuickClipboardWindow : Window
{
    private const int WhMouseLl = 14;
    private const int WmLButtonDown = 0x0201;
    private const int WmRButtonDown = 0x0204;
    private const int WmMButtonDown = 0x0207;
    private const int VkLButton = 0x01;
    private const int VkRButton = 0x02;
    private const int VkMButton = 0x04;

    private readonly List<EntryListItem> _items = new();
    private readonly NativeMethods.LowLevelMouseProc _outsideMouseProc;
    private readonly DispatcherTimer _outsideWatchTimer;
    private Func<ClipboardEntry, IntPtr, Task>? _pasteEntryAction;
    private IntPtr _targetWindowHandle;
    private IntPtr _outsideMouseHook;
    private IntPtr _windowHwnd;
    private bool _isSyncingScroll;
    private bool _wasActivatedOnShow;
    private bool _prevMouseButtonsDown;
    private DateTime _shownAtUtc;
    private int _selectedIndex;

    public bool AllowClose { get; set; }

    public QuickClipboardWindow()
    {
        InitializeComponent();
        _outsideMouseProc = OutsideMouseHookCallback;
        _outsideWatchTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(80)
        };
        _outsideWatchTimer.Tick += OnOutsideWatchTick;
        Deactivated += (_, _) => HidePopup("deactivated");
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

        _shownAtUtc = DateTime.UtcNow;
        _prevMouseButtonsDown = IsAnyMouseButtonDown();
        _wasActivatedOnShow = ForceForegroundActivation(_windowHwnd);
        _outsideWatchTimer.Start();

        Activate();
        Focus();
        Dispatcher.BeginInvoke(SyncExternalScrollBar);

        SafeDiagnosticLogger.LogEvent(
            "quick-popup-show",
            $"hwnd=0x{_windowHwnd.ToInt64():X} hook={(_outsideMouseHook != IntPtr.Zero)} activated={_wasActivatedOnShow} fgMatch={NativeMethods.GetForegroundWindow() == _windowHwnd}");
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

    private void OnOutsideWatchTick(object? sender, EventArgs e)
    {
        if (!IsVisible || _windowHwnd == IntPtr.Zero)
        {
            _outsideWatchTimer.Stop();
            return;
        }

        bool anyDown = IsAnyMouseButtonDown();
        bool justPressed = anyDown && !_prevMouseButtonsDown;
        _prevMouseButtonsDown = anyDown;

        if (justPressed &&
            NativeMethods.GetCursorPos(out POINT pt) &&
            NativeMethods.GetWindowRect(_windowHwnd, out RECT rect))
        {
            bool inside = pt.X >= rect.Left && pt.X <= rect.Right && pt.Y >= rect.Top && pt.Y <= rect.Bottom;
            if (!inside)
            {
                HidePopup("timer-outside-click");
                return;
            }
        }

        if (_wasActivatedOnShow &&
            (DateTime.UtcNow - _shownAtUtc).TotalMilliseconds > 180 &&
            NativeMethods.GetForegroundWindow() != _windowHwnd)
        {
            HidePopup("timer-foreground-changed");
        }
    }

    private static bool IsAnyMouseButtonDown()
    {
        return (NativeMethods.GetAsyncKeyState(VkLButton) & 0x8000) != 0 ||
               (NativeMethods.GetAsyncKeyState(VkRButton) & 0x8000) != 0 ||
               (NativeMethods.GetAsyncKeyState(VkMButton) & 0x8000) != 0;
    }

    private static bool ForceForegroundActivation(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        if (NativeMethods.GetForegroundWindow() == hwnd)
        {
            return true;
        }

        if (NativeMethods.SetForegroundWindow(hwnd))
        {
            return true;
        }

        IntPtr currentFg = NativeMethods.GetForegroundWindow();
        uint currentThread = NativeMethods.GetCurrentThreadId();
        uint fgThread = currentFg != IntPtr.Zero ? NativeMethods.GetWindowThreadProcessId(currentFg, out _) : 0;

        bool attached = false;
        try
        {
            if (fgThread != 0 && fgThread != currentThread)
            {
                attached = NativeMethods.AttachThreadInput(currentThread, fgThread, true);
            }

            NativeMethods.BringWindowToTop(hwnd);
            return NativeMethods.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
            {
                NativeMethods.AttachThreadInput(currentThread, fgThread, false);
            }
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
        if (_outsideMouseHook == IntPtr.Zero)
        {
            SafeDiagnosticLogger.LogError("quick-popup-hook", new Win32Exception(Marshal.GetLastWin32Error()));
        }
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
        if (nCode >= 0 && _windowHwnd != IntPtr.Zero && IsVisible)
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
                        Dispatcher.BeginInvoke(() => HidePopup("hook-outside-click"));
                    }
                }
            }
        }

        return NativeMethods.CallNextHookEx(_outsideMouseHook, nCode, wParam, lParam);
    }

    private void HidePopup(string reason = "manual")
    {
        _outsideWatchTimer.Stop();
        UninstallOutsideClickHook();
        if (IsVisible)
        {
            SafeDiagnosticLogger.LogEvent("quick-popup-hide", $"reason={reason}");
            Hide();
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        _outsideWatchTimer.Stop();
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

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);
    }
}

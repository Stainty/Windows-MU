using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FastFolders.Core.Desktop;
using FastFolders.Core.Models;
using FastFolders.Core.Storage;
using WpfPoint = System.Windows.Point;
using WpfColor = System.Windows.Media.Color;
using WpfDragEventArgs = System.Windows.DragEventArgs;
using WpfDataFormats = System.Windows.DataFormats;
using WpfDragDropEffects = System.Windows.DragDropEffects;

namespace FastFolders.App.Views
{
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int x; public int y; }

    public class FolderItemViewModel : System.ComponentModel.INotifyPropertyChanged
    {
        public string Id { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string TargetPath { get; set; } = "";
        public ItemKind Kind { get; set; } = ItemKind.StoredFile;
        public ImageSource? IconSource { get; set; }
        public bool IsMissing { get; set; } = false;
        public string ToolTipText => IsMissing ? $"{DisplayName} (файл недоступен)" : DisplayName;

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(IsSelected)));
                }
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    public partial class HoverPanelWindow : Window
    {
        public ObservableCollection<FolderItemViewModel> Items { get; } = new();
        public DesktopItemInfo CurrentIconInfo { get; private set; }
        public string CurrentFolderId { get; private set; } = "";

        // Счётчик активных взаимодействий (контекстное меню, модальный диалог, импорт).
        // Пока он больше нуля, hover-панель не должна закрываться: иначе диалог остаётся
        // без видимого владельца и пользователь его не видит.
        private int _interactionDepth;
        public bool IsInteracting => _interactionDepth > 0;

        public void BeginInteraction() => _interactionDepth++;
        public void EndInteraction()
        {
            if (_interactionDepth > 0) _interactionDepth--;
        }

        private WpfPoint _dragStartPoint;
        private bool _isDragging = false;
        private bool _internalDropHandled = false;
        private bool _isSyncingScroll = false;
        private FolderItemViewModel? _lastAnchorItem;

        private IDropTargetHelper? _dropHelper;
        private bool _isDragInWindow = false;
        private IntPtr _windowHwnd = IntPtr.Zero;
        private int _showSessionId = 0;

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("dwmapi.dll")]
        static extern int DwmFlush();

        const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;
        const int DWMWA_CLOAK = 13;

        [DllImport("user32.dll")]
        static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("shcore.dll")]
        static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll")]
        static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("user32.dll")]
        static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [StructLayout(LayoutKind.Sequential)]
        struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int left; public int top; public int right; public int bottom; }

        const int GWL_EXSTYLE = -20;
        const int WS_EX_NOACTIVATE = 0x08000000;
        const int WS_EX_TOOLWINDOW = 0x00000080;

        private LibraryManager? _library;
        private bool _openItemOnSingleClick = false;
        private readonly Action<AppConfig> _configSavedHandler;
        public event Action<string>? FolderContentsChanged;
        public event Action? PanelCloseRequested;

        public HoverPanelWindow(LibraryManager? library = null)
        {
            _library = library;
            InitializeComponent();
            ItemsList.ItemsSource = Items;
            _openItemOnSingleClick = ConfigManager.LoadConfig().OpenItemOnSingleClick;
            _configSavedHandler = cfg => _openItemOnSingleClick = cfg.OpenItemOnSingleClick;
            ConfigManager.ConfigSaved += _configSavedHandler;
        }

        protected override void OnClosed(EventArgs e)
        {
            ConfigManager.ConfigSaved -= _configSavedHandler;
            base.OnClosed(e);
        }

        public void SetLibrary(LibraryManager library)
        {
            _library = library;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            // Make window non-activating and a tool window so it doesn't steal focus from active applications
            var helper = new WindowInteropHelper(this);
            _windowHwnd = helper.Handle;
            int exStyle = GetWindowLong(helper.Handle, GWL_EXSTYLE);
            SetWindowLong(helper.Handle, GWL_EXSTYLE, exStyle | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);

            try
            {
                int disableTransitions = 1;
                DwmSetWindowAttribute(_windowHwnd, DWMWA_TRANSITIONS_FORCEDISABLED, ref disableTransitions, sizeof(int));
            }
            catch { }

            try
            {
                _dropHelper = (IDropTargetHelper)new DragDropHelper();
            }
            catch { }
        }

        public void SetFolderData(string folderId, string folderName, FolderStyle style, IList<FolderItemViewModel> items)
        {
            CurrentFolderId = folderId;

            if (style == FolderStyle.Windows)
            {
                PanelBorder.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(170, 240, 206, 108));
            }
            else
            {
                PanelBorder.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(100, 0, 162, 255));
            }

            ItemsList.ItemsSource = null;
            Items.Clear();
            foreach (var item in items)
            {
                item.IsSelected = false;
                Items.Add(item);
            }
            ItemsList.ItemsSource = Items;
            _lastAnchorItem = null;

            TxtEmptyHint.Visibility = (Items.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
            PanelScrollViewer.ScrollToTop();
        }

        private bool SetCloaked(bool cloaked)
        {
            if (_windowHwnd == IntPtr.Zero) return false;
            try
            {
                int val = cloaked ? 1 : 0;
                return DwmSetWindowAttribute(_windowHwnd, DWMWA_CLOAK, ref val, sizeof(int)) == 0;
            }
            catch
            {
                return false;
            }
        }

        private void SetNoActivate(bool noActivate)
        {
            if (_windowHwnd == IntPtr.Zero) return;
            int exStyle = GetWindowLong(_windowHwnd, GWL_EXSTYLE);
            int target = noActivate
                ? (exStyle | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW)
                : ((exStyle & ~WS_EX_NOACTIVATE) | WS_EX_TOOLWINDOW);
            if (target != exStyle)
            {
                SetWindowLong(_windowHwnd, GWL_EXSTYLE, target);
            }
        }

        public void HidePanel()
        {
            _showSessionId++;
            SetCloaked(true);
            SetNoActivate(true);
            RootGrid.BeginAnimation(OpacityProperty, null);
            RootGrid.Opacity = 0.0;
            RootGrid.CacheMode = null;
            ItemsList.ItemsSource = null;
            Items.Clear();
            this.Hide();
        }

        public void ShowWithAnimation(int fadeDurationMs)
        {
            int sessionId = ++_showSessionId;
            SetNoActivate(true);
            RootGrid.BeginAnimation(OpacityProperty, null);
            this.Opacity = 1.0;

            bool cloaked = SetCloaked(true);
            RootGrid.Opacity = (fadeDurationMs <= 0 && cloaked) ? 1.0 : 0.0;

            if (fadeDurationMs > 0)
            {
                RootGrid.CacheMode ??= new BitmapCache { EnableClearType = true };
            }
            else
            {
                RootGrid.CacheMode = null;
            }

            this.Show();
            this.UpdateLayout();
            PositionNear(CurrentIconInfo);

            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
            {
                if (sessionId != _showSessionId || !this.IsVisible)
                {
                    return;
                }

                try { DwmFlush(); } catch { }

                SetCloaked(false);

                if (fadeDurationMs <= 0)
                {
                    RootGrid.Opacity = 1.0;
                    RootGrid.CacheMode = null;
                    return;
                }

                var anim = new System.Windows.Media.Animation.DoubleAnimation(
                    0.0,
                    1.0,
                    TimeSpan.FromMilliseconds(fadeDurationMs))
                {
                    EasingFunction = new System.Windows.Media.Animation.CubicEase
                    {
                        EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut
                    }
                };
                anim.Completed += (_, _) =>
                {
                    if (sessionId == _showSessionId)
                    {
                        RootGrid.CacheMode = null;
                    }
                };
                RootGrid.BeginAnimation(OpacityProperty, anim);
            }));
        }

        private void PanelScrollViewer_ScrollChanged(object sender, System.Windows.Controls.ScrollChangedEventArgs e)
        {
            if (_isSyncingScroll) return;
            _isSyncingScroll = true;
            try
            {
                if (PanelScrollViewer.ScrollableHeight > 0.5)
                {
                    ExternalScrollBar.Maximum = PanelScrollViewer.ScrollableHeight;
                    ExternalScrollBar.ViewportSize = PanelScrollViewer.ViewportHeight;
                    ExternalScrollBar.SmallChange = 24;
                    ExternalScrollBar.LargeChange = Math.Max(48, PanelScrollViewer.ViewportHeight * 0.8);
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

        private void ExternalScrollBar_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isSyncingScroll) return;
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

        private void Panel_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // Allow keyboard shortcuts (Ctrl+A, Esc, Enter, Delete) once the user explicitly clicks inside the panel
            SetNoActivate(false);
            if (_windowHwnd != IntPtr.Zero)
            {
                SetForegroundWindow(_windowHwnd);
            }
            this.Focus();

            if (e.OriginalSource is DependencyObject dep)
            {
                var parent = dep as FrameworkElement;
                bool isItem = false;
                while (parent != null)
                {
                    if (parent.DataContext is FolderItemViewModel)
                    {
                        isItem = true;
                        break;
                    }
                    parent = VisualTreeHelper.GetParent(parent) as FrameworkElement;
                }

                if (!isItem)
                {
                    foreach (var item in Items) item.IsSelected = false;
                    _lastAnchorItem = null;
                }
            }
        }

        private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.A && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                foreach (var it in Items) it.IsSelected = true;
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                foreach (var it in Items) it.IsSelected = false;
                _lastAnchorItem = null;
                PanelCloseRequested?.Invoke();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                var selected = Items.Where(i => i.IsSelected).ToList();
                foreach (var it in selected) OpenItem(it);
                e.Handled = true;
            }
            else if (e.Key == Key.Delete)
            {
                var selected = Items.Where(i => i.IsSelected).ToList();
                if (selected.Count > 0)
                {
                    DeleteItemsWithConfirmation(selected);
                    e.Handled = true;
                }
            }
            else if (e.Key == Key.Left || e.Key == Key.Right || e.Key == Key.Up || e.Key == Key.Down)
            {
                if (Items.Count == 0) return;

                int currentIndex = _lastAnchorItem != null ? Items.IndexOf(_lastAnchorItem) : -1;
                if (currentIndex < 0)
                {
                    currentIndex = Items.ToList().FindIndex(i => i.IsSelected);
                }

                int delta = e.Key switch
                {
                    Key.Left => -1,
                    Key.Right => 1,
                    Key.Up => -4,
                    Key.Down => 4,
                    _ => 0
                };

                int nextIndex = currentIndex < 0
                    ? 0
                    : Math.Clamp(currentIndex + delta, 0, Items.Count - 1);

                for (int i = 0; i < Items.Count; i++)
                {
                    Items[i].IsSelected = (i == nextIndex);
                }
                _lastAnchorItem = Items[nextIndex];
                e.Handled = true;
            }
        }

        private void GetMonitorDpiScale(IntPtr hMonitor, out double scaleX, out double scaleY)
        {
            scaleX = 1.0;
            scaleY = 1.0;
            try
            {
                if (hMonitor != IntPtr.Zero && GetDpiForMonitor(hMonitor, 0 /* MDT_EFFECTIVE_DPI */, out uint dpiX, out uint dpiY) == 0)
                {
                    if (dpiX > 0) scaleX = dpiX / 96.0;
                    if (dpiY > 0) scaleY = dpiY / 96.0;
                    return;
                }
            }
            catch { }

            var src = PresentationSource.FromVisual(this);
            if (src?.CompositionTarget != null)
            {
                scaleX = src.CompositionTarget.TransformToDevice.M11;
                scaleY = src.CompositionTarget.TransformToDevice.M22;
            }
        }

        public void PositionNear(DesktopItemInfo iconInfo)
        {
            CurrentIconInfo = iconInfo;

            // Ensure dimensions measured for current items in WPF DIP
            Measure(new System.Windows.Size(320, double.PositiveInfinity));
            double panelW = (this.IsVisible && this.ActualWidth > 0) ? this.ActualWidth : (this.Width > 0 ? this.Width : 320);
            double panelH = (this.IsVisible && this.ActualHeight > 0) ? this.ActualHeight : (DesiredSize.Height > 0 ? DesiredSize.Height : 240);

            // Get monitor info (physical pixels) and convert to WPF DIP
            POINT iconCenter = new POINT
            {
                x = (iconInfo.ScreenLeft + iconInfo.ScreenRight) / 2,
                y = (iconInfo.ScreenTop + iconInfo.ScreenBottom) / 2
            };

            IntPtr hMonitor = MonitorFromPoint(iconCenter, 2 /* MONITOR_DEFAULTTONEAREST */);
            MONITORINFO mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            GetMonitorInfo(hMonitor, ref mi);

            GetMonitorDpiScale(hMonitor, out double scaleX, out double scaleY);

            // Clamp within work area in physical pixels and position via SetWindowPos for exact Per-Monitor DPI accuracy
            int physPanelW = Math.Max(1, (int)Math.Round(panelW * scaleX));
            int physPanelH = Math.Max(1, (int)Math.Round(panelH * scaleY));

            int physX = iconInfo.ScreenRight + 4;
            int physY = iconInfo.ScreenTop;

            if (physX + physPanelW > mi.rcWork.right)
            {
                int leftCandidate = iconInfo.ScreenLeft - physPanelW - 4;
                if (leftCandidate >= mi.rcWork.left)
                {
                    physX = leftCandidate;
                }
                else
                {
                    physX = Math.Max(mi.rcWork.left + 4, Math.Min(iconInfo.ScreenLeft, mi.rcWork.right - physPanelW - 4));
                    int belowY = iconInfo.ScreenBottom + 4;
                    int aboveY = iconInfo.ScreenTop - physPanelH - 4;
                    physY = (belowY + physPanelH <= mi.rcWork.bottom) ? belowY : Math.Max(mi.rcWork.top + 4, aboveY);
                }
            }

            if (physX < mi.rcWork.left + 4) physX = mi.rcWork.left + 4;
            if (physX + physPanelW > mi.rcWork.right - 4) physX = Math.Max(mi.rcWork.left + 4, mi.rcWork.right - physPanelW - 4);
            if (physY + physPanelH > mi.rcWork.bottom - 4) physY = mi.rcWork.bottom - physPanelH - 4;
            if (physY < mi.rcWork.top + 4) physY = mi.rcWork.top + 4;

            if (_windowHwnd != IntPtr.Zero)
            {
                // SWP_NOSIZE (0x0001) | SWP_NOZORDER (0x0004) | SWP_NOACTIVATE (0x0010)
                SetWindowPos(_windowHwnd, IntPtr.Zero, physX, physY, 0, 0, 0x0001 | 0x0004 | 0x0010);
            }
            else
            {
                this.Left = physX / scaleX;
                this.Top = physY / scaleY;
            }
        }

        public bool IsCursorOverPanelOrBridge(int screenX, int screenY)
        {
            if (!this.IsVisible || _windowHwnd == IntPtr.Zero) return false;
            if (!GetWindowRect(_windowHwnd, out RECT winRect) || winRect.right <= winRect.left) return false;

            const int margin = 8;
            if (screenX >= winRect.left && screenX <= winRect.right &&
                screenY >= winRect.top && screenY <= winRect.bottom)
            {
                return true;
            }

            // Narrow bridge between the active icon and its open panel
            if (winRect.left > CurrentIconInfo.ScreenRight)
            {
                if (screenX >= CurrentIconInfo.ScreenRight - 2 && screenX <= winRect.left + 2 &&
                    screenY >= Math.Max(CurrentIconInfo.ScreenTop, winRect.top) - margin &&
                    screenY <= Math.Min(CurrentIconInfo.ScreenBottom, winRect.bottom) + margin)
                    return true;
            }
            else if (winRect.right < CurrentIconInfo.ScreenLeft)
            {
                if (screenX >= winRect.right - 2 && screenX <= CurrentIconInfo.ScreenLeft + 2 &&
                    screenY >= Math.Max(CurrentIconInfo.ScreenTop, winRect.top) - margin &&
                    screenY <= Math.Min(CurrentIconInfo.ScreenBottom, winRect.bottom) + margin)
                    return true;
            }
            else if (winRect.top > CurrentIconInfo.ScreenBottom)
            {
                if (screenX >= Math.Max(CurrentIconInfo.ScreenLeft, winRect.left) - margin &&
                    screenX <= Math.Min(CurrentIconInfo.ScreenRight, winRect.right) + margin &&
                    screenY >= CurrentIconInfo.ScreenBottom - 2 && screenY <= winRect.top + 2)
                    return true;
            }
            else if (winRect.bottom < CurrentIconInfo.ScreenTop)
            {
                if (screenX >= Math.Max(CurrentIconInfo.ScreenLeft, winRect.left) - margin &&
                    screenX <= Math.Min(CurrentIconInfo.ScreenRight, winRect.right) + margin &&
                    screenY >= winRect.bottom - 2 && screenY <= CurrentIconInfo.ScreenTop + 2)
                    return true;
            }

            return false;
        }

        public bool IsCursorInsideUnion(int screenX, int screenY)
        {
            // All coordinates here are in physical screen pixels
            const int margin = 12;

            // 1. Icon rectangle with margin
            if (screenX >= CurrentIconInfo.ScreenLeft - margin && screenX <= CurrentIconInfo.ScreenRight + margin &&
                screenY >= CurrentIconInfo.ScreenTop - margin && screenY <= CurrentIconInfo.ScreenBottom + margin)
            {
                return true;
            }

            // 2. Panel rectangle with margin (strictly physical pixels via GetWindowRect)
            double pLeft, pTop, pRight, pBottom;
            if (_windowHwnd != IntPtr.Zero && GetWindowRect(_windowHwnd, out RECT winRect) && winRect.right > winRect.left)
            {
                pLeft = winRect.left;
                pTop = winRect.top;
                pRight = winRect.right;
                pBottom = winRect.bottom;
            }
            else
            {
                POINT iconCenter = new POINT
                {
                    x = (CurrentIconInfo.ScreenLeft + CurrentIconInfo.ScreenRight) / 2,
                    y = (CurrentIconInfo.ScreenTop + CurrentIconInfo.ScreenBottom) / 2
                };
                IntPtr hMonitor = MonitorFromPoint(iconCenter, 2);
                GetMonitorDpiScale(hMonitor, out double scaleX, out double scaleY);
                pLeft = this.Left * scaleX;
                pTop = this.Top * scaleY;
                double pW = (this.ActualWidth > 0 ? this.ActualWidth : (this.Width > 0 ? this.Width : 320)) * scaleX;
                double pH = (this.ActualHeight > 0 ? this.ActualHeight : (this.DesiredSize.Height > 0 ? this.DesiredSize.Height : 240)) * scaleY;
                pRight = pLeft + pW;
                pBottom = pTop + pH;
            }

            if (screenX >= pLeft - margin && screenX <= pRight + margin &&
                screenY >= pTop - margin && screenY <= pBottom + margin)
            {
                return true;
            }

            // 3. Narrow bridges connecting icon and panel (horizontal or vertical)
            if (pLeft > CurrentIconInfo.ScreenRight)
            {
                double bridgeMinX = CurrentIconInfo.ScreenRight - margin;
                double bridgeMaxX = pLeft + margin;
                double bridgeMinY = Math.Max(CurrentIconInfo.ScreenTop, pTop) - margin;
                double bridgeMaxY = Math.Min(CurrentIconInfo.ScreenBottom, pBottom) + margin;
                if (screenX >= bridgeMinX && screenX <= bridgeMaxX && screenY >= bridgeMinY && screenY <= bridgeMaxY)
                    return true;
            }
            else if (pRight < CurrentIconInfo.ScreenLeft)
            {
                double bridgeMinX = pRight - margin;
                double bridgeMaxX = CurrentIconInfo.ScreenLeft + margin;
                double bridgeMinY = Math.Max(CurrentIconInfo.ScreenTop, pTop) - margin;
                double bridgeMaxY = Math.Min(CurrentIconInfo.ScreenBottom, pBottom) + margin;
                if (screenX >= bridgeMinX && screenX <= bridgeMaxX && screenY >= bridgeMinY && screenY <= bridgeMaxY)
                    return true;
            }

            if (pTop > CurrentIconInfo.ScreenBottom)
            {
                double bridgeMinX = Math.Max(CurrentIconInfo.ScreenLeft, pLeft) - margin;
                double bridgeMaxX = Math.Min(CurrentIconInfo.ScreenRight, pRight) + margin;
                double bridgeMinY = CurrentIconInfo.ScreenBottom - margin;
                double bridgeMaxY = pTop + margin;
                if (screenX >= bridgeMinX && screenX <= bridgeMaxX && screenY >= bridgeMinY && screenY <= bridgeMaxY)
                    return true;
            }
            else if (pBottom < CurrentIconInfo.ScreenTop)
            {
                double bridgeMinX = Math.Max(CurrentIconInfo.ScreenLeft, pLeft) - margin;
                double bridgeMaxX = Math.Min(CurrentIconInfo.ScreenRight, pRight) + margin;
                double bridgeMinY = pBottom - margin;
                double bridgeMaxY = CurrentIconInfo.ScreenTop + margin;
                if (screenX >= bridgeMinX && screenX <= bridgeMaxX && screenY >= bridgeMinY && screenY <= bridgeMaxY)
                    return true;
            }

            return false;
        }

        private void Panel_DragEnter(object sender, WpfDragEventArgs e)
        {
            bool isInternal = e.Data.GetDataPresent("FastFolders.SourceFolderId") &&
                string.Equals(e.Data.GetData("FastFolders.SourceFolderId") as string, CurrentFolderId, StringComparison.OrdinalIgnoreCase);

            if (isInternal)
            {
                e.Effects = WpfDragDropEffects.Move;
                e.Handled = true;
                return;
            }

            if (e.Data.GetDataPresent(WpfDataFormats.FileDrop))
            {
                bool isCopy = (e.KeyStates & DragDropKeyStates.ControlKey) == DragDropKeyStates.ControlKey;
                e.Effects = isCopy ? WpfDragDropEffects.Copy : WpfDragDropEffects.Move;
                e.Handled = true;
            }
            else
            {
                e.Effects = WpfDragDropEffects.None;
            }

            if (_dropHelper != null && _windowHwnd != IntPtr.Zero)
            {
                GetCursorPos(out POINT pt);
                _dropHelper.DragEnter(_windowHwnd, e.Data, ref pt, (uint)e.Effects);
                _isDragInWindow = true;
            }
        }

        private void Panel_DragOver(object sender, WpfDragEventArgs e)
        {
            bool isInternal = e.Data.GetDataPresent("FastFolders.SourceFolderId") &&
                string.Equals(e.Data.GetData("FastFolders.SourceFolderId") as string, CurrentFolderId, StringComparison.OrdinalIgnoreCase);

            if (isInternal)
            {
                e.Effects = WpfDragDropEffects.Move;
                e.Handled = true;
                return;
            }

            if (e.Data.GetDataPresent(WpfDataFormats.FileDrop))
            {
                bool isCopy = (e.KeyStates & DragDropKeyStates.ControlKey) == DragDropKeyStates.ControlKey;
                e.Effects = isCopy ? WpfDragDropEffects.Copy : WpfDragDropEffects.Move;
                e.Handled = true;
            }
            else
            {
                e.Effects = WpfDragDropEffects.None;
            }

            if (_dropHelper != null)
            {
                GetCursorPos(out POINT pt);
                if (!_isDragInWindow && _windowHwnd != IntPtr.Zero)
                {
                    _dropHelper.DragEnter(_windowHwnd, e.Data, ref pt, (uint)e.Effects);
                    _isDragInWindow = true;
                }
                else
                {
                    _dropHelper.DragOver(ref pt, (uint)e.Effects);
                }
            }
        }

        private void Panel_DragLeave(object sender, WpfDragEventArgs e)
        {
            if (_dropHelper != null && _isDragInWindow)
            {
                GetCursorPos(out POINT pt);
                bool outside = _windowHwnd != IntPtr.Zero && GetWindowRect(_windowHwnd, out RECT wr)
                    ? (pt.x < wr.left || pt.x > wr.right || pt.y < wr.top || pt.y > wr.bottom)
                    : true;

                if (outside)
                {
                    _dropHelper.DragLeave();
                    _isDragInWindow = false;
                }
            }
        }

        private void Panel_Drop(object sender, WpfDragEventArgs e)
        {
            if (_library == null || string.IsNullOrEmpty(CurrentFolderId)) return;

            bool isInternal = e.Data.GetDataPresent("FastFolders.SourceFolderId") &&
                string.Equals(e.Data.GetData("FastFolders.SourceFolderId") as string, CurrentFolderId, StringComparison.OrdinalIgnoreCase);

            if (isInternal)
            {
                _internalDropHandled = true;
                e.Effects = WpfDragDropEffects.Move;
                e.Handled = true;

                string[]? itemIds = null;
                if (e.Data.GetDataPresent("FastFolders.Items"))
                {
                    itemIds = e.Data.GetData("FastFolders.Items") as string[];
                }
                else if (e.Data.GetDataPresent("FastFolders.Item"))
                {
                    string? singleId = e.Data.GetData("FastFolders.Item") as string;
                    if (!string.IsNullOrEmpty(singleId)) itemIds = new[] { singleId };
                }

                if (itemIds != null && itemIds.Length > 0)
                {
                    bool reordered = false;
                    foreach (var id in itemIds)
                    {
                        var item = Items.FirstOrDefault(i => i.Id == id);
                        if (item != null)
                        {
                            int oldIndex = Items.IndexOf(item);
                            int lastIndex = Items.Count - 1;
                            if (oldIndex >= 0 && oldIndex != lastIndex)
                            {
                                Items.Move(oldIndex, lastIndex);
                                reordered = true;
                            }
                        }
                    }

                    if (reordered)
                    {
                        _library.Database.UpdateItemsOrder(Items.Select(i => i.Id).ToList());
                        FolderContentsChanged?.Invoke(CurrentFolderId);
                    }
                }
                return;
            }

            bool isCopy = (e.KeyStates & DragDropKeyStates.ControlKey) == DragDropKeyStates.ControlKey;
            e.Effects = isCopy ? WpfDragDropEffects.Copy : WpfDragDropEffects.Move;

            if (_dropHelper != null && _isDragInWindow)
            {
                GetCursorPos(out POINT pt);
                _dropHelper.Drop(e.Data, ref pt, (uint)e.Effects);
                _isDragInWindow = false;
            }

            if (e.Data.GetDataPresent(WpfDataFormats.FileDrop))
            {
                var files = e.Data.GetData(WpfDataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0)
                {
                    e.Handled = true;
                    var lib = _library;
                    string folderId = CurrentFolderId;
                    BeginInteraction();
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try
                        {
                            lib.Storage.ImportPaths(
                                folderId,
                                files,
                                exePath => Dispatcher.Invoke(() => PromptExecutableAction(exePath)),
                                keepOriginal: isCopy);
                        }
                        finally
                        {
                            Dispatcher.InvokeAsync(() =>
                            {
                                try
                                {
                                    if (CurrentFolderId == folderId)
                                    {
                                        ReloadFolderItems();
                                    }
                                    FolderContentsChanged?.Invoke(folderId);
                                }
                                finally
                                {
                                    EndInteraction();
                                }
                            });
                        }
                    });
                }
            }
        }

        private void Item_DragOver(object sender, WpfDragEventArgs e)
        {
            bool isInternal = (e.Data.GetDataPresent("FastFolders.SourceFolderId") &&
                string.Equals(e.Data.GetData("FastFolders.SourceFolderId") as string, CurrentFolderId, StringComparison.OrdinalIgnoreCase)) ||
                e.Data.GetDataPresent("FastFolders.Item") ||
                e.Data.GetDataPresent("FastFolders.Items");

            if (isInternal)
            {
                e.Effects = WpfDragDropEffects.Move;
                e.Handled = true;
            }
            else if (e.Data.GetDataPresent(WpfDataFormats.FileDrop))
            {
                Panel_DragOver(sender, e);
            }
        }

        private void Item_Drop(object sender, WpfDragEventArgs e)
        {
            if (_library == null || string.IsNullOrEmpty(CurrentFolderId)) return;

            bool isInternal = (e.Data.GetDataPresent("FastFolders.SourceFolderId") &&
                string.Equals(e.Data.GetData("FastFolders.SourceFolderId") as string, CurrentFolderId, StringComparison.OrdinalIgnoreCase)) ||
                e.Data.GetDataPresent("FastFolders.Item") ||
                e.Data.GetDataPresent("FastFolders.Items");

            if (isInternal &&
                sender is FrameworkElement targetEl &&
                targetEl.DataContext is FolderItemViewModel targetItem)
            {
                string[]? itemIds = null;
                if (e.Data.GetDataPresent("FastFolders.Items"))
                {
                    itemIds = e.Data.GetData("FastFolders.Items") as string[];
                }
                else if (e.Data.GetDataPresent("FastFolders.Item"))
                {
                    string? singleId = e.Data.GetData("FastFolders.Item") as string;
                    if (!string.IsNullOrEmpty(singleId)) itemIds = new[] { singleId };
                }

                if (itemIds != null && itemIds.Length > 0)
                {
                    _internalDropHandled = true;
                    e.Effects = WpfDragDropEffects.Move;
                    e.Handled = true;

                    // If dropped onto itself, do nothing
                    if (itemIds.Length == 1 && itemIds[0] == targetItem.Id)
                    {
                        return;
                    }

                    int targetIndex = Items.IndexOf(targetItem);
                    if (targetIndex >= 0)
                    {
                        var itemsToMove = itemIds.Select(id => Items.FirstOrDefault(i => i.Id == id))
                                                .Where(it => it != null && it != targetItem)
                                                .ToList();

                        foreach (var moveItem in itemsToMove)
                        {
                            int oldIndex = Items.IndexOf(moveItem!);
                            if (oldIndex >= 0)
                            {
                                targetIndex = Items.IndexOf(targetItem);
                                Items.Move(oldIndex, targetIndex);
                            }
                        }

                        _library.Database.UpdateItemsOrder(Items.Select(i => i.Id).ToList());
                        FolderContentsChanged?.Invoke(CurrentFolderId);
                    }
                    return;
                }
            }

            // Fallback to regular drop
            Panel_Drop(sender, e);
        }

        public void ReloadFolderItems()
        {
            if (_library == null || string.IsNullOrEmpty(CurrentFolderId)) return;

            var dbItems = _library.Database.GetItemsByFolderId(CurrentFolderId);
            Items.Clear();

            foreach (var item in dbItems)
            {
                string targetPath = _library.GetItemFullPath(item);
                bool exists = !string.IsNullOrEmpty(targetPath) && (File.Exists(targetPath) || Directory.Exists(targetPath));
                if (!exists)
                {
                    if (!item.IsMissing)
                    {
                        _library.Database.SetItemMissing(item.Id, true);
                    }
                }
                else if (item.IsMissing)
                {
                    _library.Database.SetItemMissing(item.Id, false);
                }

                // Clean up any spurious "(2)" from prior internal drag duplicate re-imports
                string displayName = item.DisplayName;
                if (exists && displayName.EndsWith(" (2)", StringComparison.OrdinalIgnoreCase))
                {
                    string baseName = displayName.Substring(0, displayName.Length - 4);
                    string fileBaseName = Path.GetFileNameWithoutExtension(targetPath);
                    if (string.Equals(baseName, fileBaseName, StringComparison.OrdinalIgnoreCase))
                    {
                        bool conflict = dbItems.Any(other => other.Id != item.Id && string.Equals(other.DisplayName, baseName, StringComparison.OrdinalIgnoreCase));
                        if (!conflict)
                        {
                            displayName = baseName;
                            _library.Database.UpdateItemDisplayName(item.Id, baseName);
                        }
                    }
                }

                Items.Add(new FolderItemViewModel
                {
                    Id = item.Id,
                    DisplayName = displayName,
                    TargetPath = targetPath,
                    Kind = item.Kind,
                    IsMissing = !exists,
                    IconSource = exists ? ExtractSystemIcon(targetPath) : null
                });
            }

            TxtEmptyHint.Visibility = (Items.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
        }

        private bool PromptExecutableAction(string exePath)
        {
            string fileName = Path.GetFileName(exePath);

            // Панель не должна исчезнуть, пока пользователь отвечает на вопрос импорта.
            BeginInteraction();
            try
            {
                return UiDialogs.Confirm(
                    this,
                    $"Вы переносите исполняемый файл \"{fileName}\".\n\n" +
                    "Рекомендуется создать ярлык на программу, чтобы сохранить доступ к её файлам и зависимостям.\n\n" +
                    "Создать ярлык в FastFolder (Да) или переместить файл целиком (Нет)?",
                    "Импорт программы",
                    defaultNo: false);
            }
            finally
            {
                EndInteraction();
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool DestroyIcon(IntPtr hIcon);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        public static BitmapSource? ExtractSystemIcon(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return null;

                SHFILEINFO shfi = new SHFILEINFO();
                IntPtr hIcon = SHGetFileInfo(
                    path,
                    0,
                    ref shfi,
                    (uint)Marshal.SizeOf(shfi),
                    0x000000100 /* SHGFI_ICON */ | 0x000000000 /* SHGFI_LARGEICON */);

                if (shfi.hIcon != IntPtr.Zero)
                {
                    var img = Imaging.CreateBitmapSourceFromHIcon(
                        shfi.hIcon,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    DestroyIcon(shfi.hIcon);
                    img.Freeze();
                    return img;
                }
            }
            catch { }
            return null;
        }

        private void Item_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _dragStartPoint = e.GetPosition(null);
            _isDragging = false;

            if (sender is FrameworkElement element && element.DataContext is FolderItemViewModel item)
            {
                if (!_openItemOnSingleClick && e.ClickCount == 2)
                {
                    OpenItem(item);
                    e.Handled = true;
                    return;
                }

                bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
                bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;

                if (ctrl)
                {
                    item.IsSelected = !item.IsSelected;
                    _lastAnchorItem = item;
                }
                else if (shift && _lastAnchorItem != null && Items.Contains(_lastAnchorItem))
                {
                    int start = Items.IndexOf(_lastAnchorItem);
                    int end = Items.IndexOf(item);
                    int min = Math.Min(start, end);
                    int max = Math.Max(start, end);
                    for (int i = 0; i < Items.Count; i++)
                    {
                        Items[i].IsSelected = (i >= min && i <= max);
                    }
                }
                else
                {
                    if (!item.IsSelected)
                    {
                        foreach (var it in Items)
                        {
                            if (it != item) it.IsSelected = false;
                        }
                        item.IsSelected = true;
                        _lastAnchorItem = item;
                    }
                }
            }
        }

        private void Item_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed && !_isDragging)
            {
                WpfPoint currentPos = e.GetPosition(null);
                System.Windows.Vector diff = _dragStartPoint - currentPos;

                if (Math.Abs(diff.X) > SystemParameters.MinimumHorizontalDragDistance ||
                    Math.Abs(diff.Y) > SystemParameters.MinimumVerticalDragDistance)
                {
                    if (sender is FrameworkElement element && element.DataContext is FolderItemViewModel clickedItem)
                    {
                        var selectedItems = Items.Where(i => i.IsSelected).ToList();
                        if (!selectedItems.Contains(clickedItem))
                        {
                            foreach (var it in Items) it.IsSelected = false;
                            clickedItem.IsSelected = true;
                            selectedItems = new List<FolderItemViewModel> { clickedItem };
                        }

                        var validPaths = selectedItems
                            .Select(i => i.TargetPath)
                            .Where(p => File.Exists(p) || Directory.Exists(p))
                            .ToArray();

                        if (validPaths.Length > 0)
                        {
                            _isDragging = true;
                            var data = new System.Windows.DataObject(System.Windows.DataFormats.FileDrop, validPaths);
                            data.SetData("FastFolders.Items", selectedItems.Select(i => i.Id).ToArray());
                            data.SetData("FastFolders.SourceFolderId", CurrentFolderId);
                            if (selectedItems.Count == 1)
                            {
                                data.SetData("FastFolders.Item", selectedItems[0].Id);
                            }

                            _internalDropHandled = false;
                            var effect = System.Windows.DragDrop.DoDragDrop(element, data, System.Windows.DragDropEffects.Copy | System.Windows.DragDropEffects.Move);
                            _isDragging = false;

                            if (_internalDropHandled)
                            {
                                _internalDropHandled = false;
                                return;
                            }

                            // If moved out or physical path no longer exists, prune from DB and panel
                            bool anyRemoved = false;
                            foreach (var it in selectedItems)
                            {
                                if (effect == System.Windows.DragDropEffects.Move || (!File.Exists(it.TargetPath) && !Directory.Exists(it.TargetPath)))
                                {
                                    _library?.Database.DeleteItem(it.Id);
                                    Items.Remove(it);
                                    anyRemoved = true;
                                }
                            }

                            if (anyRemoved)
                            {
                                _library?.CleanupEmptyStorageDirectories();
                                TxtEmptyHint.Visibility = (Items.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
                                FolderContentsChanged?.Invoke(CurrentFolderId);
                            }
                        }
                    }
                }
            }
        }

        private void Item_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isDragging && sender is FrameworkElement element && element.DataContext is FolderItemViewModel item)
            {
                bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
                bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;

                if (!ctrl && !shift)
                {
                    if (_openItemOnSingleClick)
                    {
                        if (e.ClickCount > 1) return;

                        int selectedCount = Items.Count(i => i.IsSelected);
                        if (selectedCount > 1)
                        {
                            foreach (var it in Items) it.IsSelected = (it == item);
                            _lastAnchorItem = item;
                        }
                        else
                        {
                            OpenItem(item);
                        }
                    }
                    else
                    {
                        foreach (var it in Items)
                        {
                            it.IsSelected = (it == item);
                        }
                        _lastAnchorItem = item;
                    }
                }
            }
        }

        private void ItemContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            BeginInteraction();
            if (sender is ContextMenu menu && menu.PlacementTarget is FrameworkElement el && el.DataContext is FolderItemViewModel item)
            {
                if (!item.IsSelected)
                {
                    foreach (var it in Items) it.IsSelected = false;
                    item.IsSelected = true;
                    _lastAnchorItem = item;
                }
            }
        }

        private void ItemContextMenu_Closed(object sender, RoutedEventArgs e)
        {
            EndInteraction();
        }

        private void MenuItemOpen_Click(object sender, RoutedEventArgs e)
        {
            var selected = Items.Where(i => i.IsSelected).ToList();
            if (selected.Count == 0 && sender is FrameworkElement fe && fe.DataContext is FolderItemViewModel single)
            {
                selected.Add(single);
            }
            foreach (var it in selected) OpenItem(it);
        }

        private void MenuItemShowInStorage_Click(object sender, RoutedEventArgs e)
        {
            var selected = Items.Where(i => i.IsSelected).ToList();
            if (selected.Count == 0 && sender is FrameworkElement fe && fe.DataContext is FolderItemViewModel single)
            {
                selected.Add(single);
            }
            foreach (var it in selected) ShowInStorage(it);
        }

        private void MenuItemDelete_Click(object sender, RoutedEventArgs e)
        {
            var selected = Items.Where(i => i.IsSelected).ToList();
            if (selected.Count == 0 && sender is FrameworkElement fe && fe.DataContext is FolderItemViewModel single)
            {
                selected.Add(single);
            }
            if (selected.Count > 0)
            {
                DeleteItemsWithConfirmation(selected);
            }
        }

        private void ShowInStorage(FolderItemViewModel item)
        {
            try
            {
                if (!string.IsNullOrEmpty(item.TargetPath) && (File.Exists(item.TargetPath) || Directory.Exists(item.TargetPath)))
                {
                    Process.Start("explorer.exe", $"/select,\"{item.TargetPath}\"");
                    _library?.Log($"[HoverPanel] Показ в Проводнике: '{item.TargetPath}'");
                }
            }
            catch (Exception ex)
            {
                _library?.Log($"[HoverPanel] Ошибка показа в хранилище '{item.TargetPath}': {ex.Message}");
            }
        }

        private void DeleteItemWithConfirmation(FolderItemViewModel item)
        {
            DeleteItemsWithConfirmation(new List<FolderItemViewModel> { item });
        }

        private void DeleteItemsWithConfirmation(List<FolderItemViewModel> items)
        {
            if (_library == null || items == null || items.Count == 0) return;

            BeginInteraction();
            try
            {
                string prompt = items.Count == 1
                    ? $"Вы уверены, что хотите удалить \"{items[0].DisplayName}\" из FastFolder?\n\nФайл будет перемещен в Корзину Windows."
                    : $"Вы уверены, что хотите удалить {items.Count} выбранных элементов из FastFolder?\n\nФайлы будут перемещены в Корзину Windows.";

                if (!UiDialogs.Confirm(this, prompt, "Подтверждение удаления")) return;

                bool anyRemoved = false;
                foreach (var item in items)
                {
                    var dbItem = _library.Database.GetItemById(item.Id);
                    if (dbItem == null)
                    {
                        dbItem = new FastFolders.Core.Models.ItemModel
                        {
                            Id = item.Id,
                            DisplayName = item.DisplayName,
                            Kind = item.Kind
                        };
                    }

                    bool success = _library.Storage.DeleteItemSafely(dbItem, out string? error);
                    if (success)
                    {
                        Items.Remove(item);
                        anyRemoved = true;
                    }
                    else
                    {
                        UiDialogs.ShowError(
                            this,
                            $"Не удалось переместить \"{item.DisplayName}\" в Корзину Windows:\n{error}",
                            "Ошибка удаления");
                    }
                }

                if (anyRemoved)
                {
                    TxtEmptyHint.Visibility = (Items.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
                    FolderContentsChanged?.Invoke(CurrentFolderId);
                }
            }
            finally
            {
                EndInteraction();
            }
        }

        private void OpenItem(FolderItemViewModel item)
        {
            try
            {
                if (string.IsNullOrEmpty(item.TargetPath)) return;

                if (File.Exists(item.TargetPath) || Directory.Exists(item.TargetPath))
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = item.TargetPath,
                        UseShellExecute = true
                    };

                    if (Directory.Exists(item.TargetPath))
                    {
                        psi.WorkingDirectory = item.TargetPath;
                    }
                    else
                    {
                        string? dir = Path.GetDirectoryName(item.TargetPath);
                        if (!string.IsNullOrEmpty(dir)) psi.WorkingDirectory = dir;
                    }

                    Process.Start(psi);
                    _library?.Log($"[HoverPanel] Запущен элемент '{item.DisplayName}' ({item.TargetPath})");
                }
                else
                {
                    BeginInteraction();
                    try
                    {
                        UiDialogs.ShowWarning(
                            this,
                            $"Файл или каталог не найден:\n{item.TargetPath}",
                            "Ошибка");
                    }
                    finally
                    {
                        EndInteraction();
                    }
                }
            }
            catch (Exception ex)
            {
                _library?.Log($"[HoverPanel] Ошибка запуска '{item.TargetPath}': {ex.Message}");
                BeginInteraction();
                try
                {
                    UiDialogs.ShowError(
                        this,
                        $"Не удалось открыть элемент:\n{ex.Message}",
                        "Ошибка");
                }
                finally
                {
                    EndInteraction();
                }
            }
        }
    }

    [ComImport]
    [Guid("4657278B-411B-11D2-839A-00C04FD918D0")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IDropTargetHelper
    {
        [PreserveSig]
        int DragEnter(
            IntPtr hwndTarget,
            [MarshalAs(UnmanagedType.Interface)] object pDataObject,
            ref POINT ppt,
            uint dwEffect);

        [PreserveSig]
        int DragOver(
            ref POINT ppt,
            uint dwEffect);

        [PreserveSig]
        int DragLeave();

        [PreserveSig]
        int Drop(
            [MarshalAs(UnmanagedType.Interface)] object pDataObject,
            ref POINT ppt,
            uint dwEffect);

        [PreserveSig]
        int Show([MarshalAs(UnmanagedType.Bool)] bool fShow);
    }

    [ComImport]
    [Guid("4657278A-411B-11D2-839A-00C04FD918D0")]
    public class DragDropHelper
    {
    }
}

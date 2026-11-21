using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FastFolders.Core.Desktop;
using FastFolders.Core.Models;
using WpfPoint = System.Windows.Point;
using WpfColor = System.Windows.Media.Color;

namespace FastFolders.App.Views
{
    public class FolderItemViewModel
    {
        public string Id { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public string TargetPath { get; set; } = "";
        public ItemKind Kind { get; set; } = ItemKind.StoredFile;
        public ImageSource? IconSource { get; set; }
    }

    public partial class HoverPanelWindow : Window
    {
        public ObservableCollection<FolderItemViewModel> Items { get; } = new();
        public DesktopItemInfo CurrentIconInfo { get; private set; }
        public string CurrentFolderId { get; private set; } = "";

        private WpfPoint _dragStartPoint;
        private bool _isDragging = false;

        [DllImport("user32.dll")]
        static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("user32.dll")]
        static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int x; public int y; }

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

        public HoverPanelWindow()
        {
            InitializeComponent();
            ItemsList.ItemsSource = Items;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            // Make window non-activating and a tool window so it doesn't steal focus from active applications
            var helper = new WindowInteropHelper(this);
            int exStyle = GetWindowLong(helper.Handle, GWL_EXSTYLE);
            SetWindowLong(helper.Handle, GWL_EXSTYLE, exStyle | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        }

        public void SetFolderData(string folderId, string folderName, FolderStyle style, IList<FolderItemViewModel> items)
        {
            CurrentFolderId = folderId;
            TxtTitle.Text = folderName;

            if (style == FolderStyle.Windows)
            {
                TxtStyleTag.Text = "Windows Style";
                TxtStyleTag.Foreground = new SolidColorBrush(WpfColor.FromRgb(255, 196, 37));
                PanelBorder.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(160, 255, 196, 37));
            }
            else
            {
                TxtStyleTag.Text = "Custom Style";
                TxtStyleTag.Foreground = new SolidColorBrush(WpfColor.FromRgb(0, 162, 255));
                PanelBorder.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(100, 0, 162, 255));
            }

            Items.Clear();
            foreach (var item in items)
            {
                Items.Add(item);
            }

            TxtEmptyHint.Visibility = (Items.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
        }

        public void PositionNear(DesktopItemInfo iconInfo)
        {
            CurrentIconInfo = iconInfo;

            // Ensure dimensions measured
            Measure(new System.Windows.Size(310, double.PositiveInfinity));
            double panelW = this.ActualWidth > 0 ? this.ActualWidth : (this.Width > 0 ? this.Width : 310);
            double panelH = this.ActualHeight > 0 ? this.ActualHeight : (DesiredSize.Height > 0 ? DesiredSize.Height : 240);

            // Get monitor info
            POINT iconCenter = new POINT
            {
                x = (iconInfo.ScreenLeft + iconInfo.ScreenRight) / 2,
                y = (iconInfo.ScreenTop + iconInfo.ScreenBottom) / 2
            };

            IntPtr hMonitor = MonitorFromPoint(iconCenter, 2 /* MONITOR_DEFAULTTONEAREST */);
            MONITORINFO mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            GetMonitorInfo(hMonitor, ref mi);

            RECT work = mi.rcWork;

            // Try positioning to the right of the icon
            double targetX = iconInfo.ScreenRight + 10;
            double targetY = iconInfo.ScreenTop;

            if (targetX + panelW > work.right)
            {
                // If doesn't fit on the right, place to the left
                targetX = iconInfo.ScreenLeft - panelW - 10;
            }

            if (targetX < work.left)
            {
                // Fallback: align within left boundary
                targetX = work.left + 10;
            }

            // Adjust vertical to keep within work area
            if (targetY + panelH > work.bottom)
            {
                targetY = work.bottom - panelH - 10;
            }
            if (targetY < work.top)
            {
                targetY = work.top + 10;
            }

            this.Left = targetX;
            this.Top = targetY;
        }

        public bool IsCursorInsideUnion(int screenX, int screenY)
        {
            // Bridge threshold between icon and panel (20px)
            const int bridge = 20;

            // 1. Icon rectangle with bridge
            if (screenX >= CurrentIconInfo.ScreenLeft - bridge && screenX <= CurrentIconInfo.ScreenRight + bridge &&
                screenY >= CurrentIconInfo.ScreenTop - bridge && screenY <= CurrentIconInfo.ScreenBottom + bridge)
            {
                return true;
            }

            // 2. Panel rectangle
            double pLeft = this.Left;
            double pTop = this.Top;
            double pW = this.ActualWidth > 0 ? this.ActualWidth : (this.Width > 0 ? this.Width : 310);
            double pH = this.ActualHeight > 0 ? this.ActualHeight : (this.DesiredSize.Height > 0 ? this.DesiredSize.Height : 240);
            double pRight = pLeft + pW;
            double pBottom = pTop + pH;

            if (screenX >= pLeft - bridge && screenX <= pRight + bridge &&
                screenY >= pTop - bridge && screenY <= pBottom + bridge)
            {
                return true;
            }

            // 3. Convex bridge bounding box between icon and panel
            double minX = Math.Min(CurrentIconInfo.ScreenLeft, pLeft) - bridge;
            double maxX = Math.Max(CurrentIconInfo.ScreenRight, pRight) + bridge;
            double minY = Math.Min(CurrentIconInfo.ScreenTop, pTop) - bridge;
            double maxY = Math.Max(CurrentIconInfo.ScreenBottom, pBottom) + bridge;

            if (screenX >= minX && screenX <= maxX && screenY >= minY && screenY <= maxY)
            {
                return true;
            }

            return false;
        }

        private void Item_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _dragStartPoint = e.GetPosition(null);
            _isDragging = false;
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
                    if (sender is FrameworkElement element && element.DataContext is FolderItemViewModel item)
                    {
                        if (File.Exists(item.TargetPath) || Directory.Exists(item.TargetPath))
                        {
                            _isDragging = true;
                            var data = new System.Windows.DataObject(System.Windows.DataFormats.FileDrop, new string[] { item.TargetPath });
                            System.Windows.DragDrop.DoDragDrop(element, data, System.Windows.DragDropEffects.Copy);
                            _isDragging = false;
                        }
                    }
                }
            }
        }

        private void Item_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isDragging && sender is FrameworkElement element && element.DataContext is FolderItemViewModel item)
            {
                OpenItem(item);
            }
        }

        private void OpenItem(FolderItemViewModel item)
        {
            try
            {
                if (!string.IsNullOrEmpty(item.TargetPath) && (File.Exists(item.TargetPath) || Directory.Exists(item.TargetPath)))
                {
                    Process.Start(new ProcessStartInfo(item.TargetPath) { UseShellExecute = true });
                }
            }
            catch { }
        }
    }
}

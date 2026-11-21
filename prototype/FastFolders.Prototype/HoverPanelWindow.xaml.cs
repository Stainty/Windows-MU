using System;
using System.Collections.ObjectModel;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FastFolders.Prototype
{
    public class FolderItemModel
    {
        public string DisplayName { get; set; } = "";
        public string FilePath { get; set; } = "";
        public ImageSource? IconSource { get; set; }
    }

    public partial class HoverPanelWindow : Window
    {
        public ObservableCollection<FolderItemModel> Items { get; } = new ObservableCollection<FolderItemModel>();
        public DesktopItemInfo CurrentIconInfo { get; set; }

        private System.Windows.Point _dragStartPoint;
        private bool _isDragging = false;

        [DllImport("user32.dll")]
        static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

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

            // Load some initial demo items if empty
            AddSampleItem("Блокнот", Path.Combine(Environment.SystemDirectory, "notepad.exe"));
            AddSampleItem("Калькулятор", Path.Combine(Environment.SystemDirectory, "calc.exe"));
            AddSampleItem("Paint", Path.Combine(Environment.SystemDirectory, "mspaint.exe"));
            AddSampleItem("Командная строка", Path.Combine(Environment.SystemDirectory, "cmd.exe"));

            this.Drop += HoverPanelWindow_Drop;
            this.DragOver += HoverPanelWindow_DragOver;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var helper = new WindowInteropHelper(this);
            int exStyle = GetWindowLong(helper.Handle, GWL_EXSTYLE);
            SetWindowLong(helper.Handle, GWL_EXSTYLE, exStyle | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool DestroyIcon(IntPtr hIcon);

        public void PositionNear(DesktopItemInfo iconInfo)
        {
            CurrentIconInfo = iconInfo;
            TxtTitle.Text = iconInfo.Name;

            this.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            double panelWidth = this.DesiredSize.Width > 0 ? this.DesiredSize.Width : 300;
            double panelHeight = this.DesiredSize.Height > 0 ? this.DesiredSize.Height : 250;

            // Screen working area via Win32 MonitorFromPoint
            RECT workArea = new RECT { left = 0, top = 0, right = 1920, bottom = 1080 };
            IntPtr hMon = MonitorFromPoint(new POINT { x = iconInfo.ScreenLeft, y = iconInfo.ScreenTop }, 1 /* MONITOR_DEFAULTTOPRIMARY */);
            if (hMon != IntPtr.Zero)
            {
                MONITORINFO mi = new MONITORINFO();
                mi.cbSize = Marshal.SizeOf<MONITORINFO>();
                if (GetMonitorInfo(hMon, ref mi))
                {
                    workArea = mi.rcWork;
                }
            }

            // Try positioning to the right of the icon
            double left = iconInfo.ScreenRight + 12;
            double top = iconInfo.ScreenTop;

            if (left + panelWidth > workArea.right)
            {
                // Position to the left
                left = iconInfo.ScreenLeft - panelWidth - 12;
            }

            if (top + panelHeight > workArea.bottom)
            {
                top = workArea.bottom - panelHeight - 10;
            }
            if (top < workArea.top)
            {
                top = workArea.top + 10;
            }

            this.Left = left;
            this.Top = top;
        }

        public bool IsCursorInsideUnion(int screenX, int screenY)
        {
            // Icon rect check
            if (CurrentIconInfo.Contains(screenX, screenY)) return true;

            // Window rect check
            if (screenX >= this.Left && screenX <= (this.Left + this.ActualWidth) &&
                screenY >= this.Top && screenY <= (this.Top + this.ActualHeight))
            {
                return true;
            }

            // Small bridge margin between icon and panel so the mouse can travel across
            double minX = Math.Min(CurrentIconInfo.ScreenLeft, this.Left);
            double maxX = Math.Max(CurrentIconInfo.ScreenRight, this.Left + this.ActualWidth);
            double minY = Math.Min(CurrentIconInfo.ScreenTop, this.Top);
            double maxY = Math.Max(CurrentIconInfo.ScreenBottom, this.Top + this.ActualHeight);

            if (screenX >= minX && screenX <= maxX && screenY >= minY && screenY <= maxY)
            {
                // In bounding box of both
                return true;
            }

            return false;
        }

        public void AddSampleItem(string name, string path)
        {
            ImageSource? iconSrc = GetSystemIcon(path);
            Items.Add(new FolderItemModel
            {
                DisplayName = name,
                FilePath = path,
                IconSource = iconSrc
            });
        }

        private static ImageSource? GetSystemIcon(string path)
        {
            try
            {
                SHFILEINFO shfi = new SHFILEINFO();
                IntPtr hIcon = SHGetFileInfo(path, 0, ref shfi, (uint)Marshal.SizeOf(shfi), 0x000000100 /* SHGFI_ICON */ | 0x000000000 /* SHGFI_LARGEICON */);
                if (shfi.hIcon != IntPtr.Zero)
                {
                    var img = Imaging.CreateBitmapSourceFromHIcon(shfi.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    DestroyIcon(shfi.hIcon);
                    img.Freeze();
                    return img;
                }
            }
            catch { }
            return null;
        }

        private void HoverPanelWindow_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void HoverPanelWindow_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null)
                {
                    foreach (var f in files)
                    {
                        string name = Path.GetFileName(f);
                        AddSampleItem(string.IsNullOrEmpty(name) ? f : name, f);
                    }
                }
            }
        }

        private void Item_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _dragStartPoint = e.GetPosition(this);
            _isDragging = false;
        }

        private void Item_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed && !_isDragging)
            {
                System.Windows.Point currentPos = e.GetPosition(this);
                if (Math.Abs(currentPos.X - _dragStartPoint.X) > 5 || Math.Abs(currentPos.Y - _dragStartPoint.Y) > 5)
                {
                    _isDragging = true;
                    if (sender is FrameworkElement elem && elem.DataContext is FolderItemModel item)
                    {
                        // OLE Drag & Drop: CF_HDROP format
                        DataObject data = new DataObject(DataFormats.FileDrop, new string[] { item.FilePath });
                        
                        // Begin OLE DoDragDrop
                        // NOTE: Window might hide, but DoDragDrop blocks until drop/cancel!
                        DragDrop.DoDragDrop(elem, data, DragDropEffects.Copy);
                        _isDragging = false;
                    }
                }
            }
        }
    }
}

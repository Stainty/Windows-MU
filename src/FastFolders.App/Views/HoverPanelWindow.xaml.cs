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
using FastFolders.Core.Storage;
using WpfPoint = System.Windows.Point;
using WpfColor = System.Windows.Media.Color;
using WpfDragEventArgs = System.Windows.DragEventArgs;
using WpfDataFormats = System.Windows.DataFormats;
using WpfDragDropEffects = System.Windows.DragDropEffects;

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
        public bool IsInteracting { get; set; } = false;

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

        private LibraryManager? _library;
        public event Action<string>? FolderContentsChanged;

        public HoverPanelWindow(LibraryManager? library = null)
        {
            _library = library;
            InitializeComponent();
            ItemsList.ItemsSource = Items;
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
            // If dragging an item out, let the panel close immediately when cursor leaves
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

        private void Panel_DragOver(object sender, WpfDragEventArgs e)
        {
            if (e.Data.GetDataPresent(WpfDataFormats.FileDrop))
            {
                e.Effects = WpfDragDropEffects.Copy;
                e.Handled = true;
            }
            else
            {
                e.Effects = WpfDragDropEffects.None;
            }
        }

        private void Panel_Drop(object sender, WpfDragEventArgs e)
        {
            if (_library == null || string.IsNullOrEmpty(CurrentFolderId)) return;

            if (e.Data.GetDataPresent(WpfDataFormats.FileDrop))
            {
                var files = e.Data.GetData(WpfDataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0)
                {
                    _library.Storage.ImportPaths(CurrentFolderId, files, PromptExecutableAction);
                    ReloadFolderItems();
                    FolderContentsChanged?.Invoke(CurrentFolderId);
                    e.Handled = true;
                }
            }
        }

        private void Item_DragOver(object sender, WpfDragEventArgs e)
        {
            if (e.Data.GetDataPresent("FastFolders.Item"))
            {
                e.Effects = WpfDragDropEffects.Move;
                e.Handled = true;
            }
            else if (e.Data.GetDataPresent(WpfDataFormats.FileDrop))
            {
                e.Effects = WpfDragDropEffects.Copy;
                e.Handled = true;
            }
        }

        private void Item_Drop(object sender, WpfDragEventArgs e)
        {
            if (_library == null || string.IsNullOrEmpty(CurrentFolderId)) return;

            if (e.Data.GetDataPresent("FastFolders.Item") &&
                sender is FrameworkElement targetEl &&
                targetEl.DataContext is FolderItemViewModel targetItem)
            {
                string sourceId = (string)e.Data.GetData("FastFolders.Item");
                if (sourceId != targetItem.Id)
                {
                    var sourceItem = Items.FirstOrDefault(i => i.Id == sourceId);
                    if (sourceItem != null)
                    {
                        int oldIndex = Items.IndexOf(sourceItem);
                        int newIndex = Items.IndexOf(targetItem);
                        if (oldIndex >= 0 && newIndex >= 0)
                        {
                            Items.Move(oldIndex, newIndex);
                            for (int i = 0; i < Items.Count; i++)
                            {
                                _library.Database.UpdateItemOrder(Items[i].Id, i);
                            }
                            FolderContentsChanged?.Invoke(CurrentFolderId);
                            e.Handled = true;
                            return;
                        }
                    }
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

            bool prunedAny = false;
            foreach (var item in dbItems)
            {
                string targetPath = _library.GetItemFullPath(item);
                if (!File.Exists(targetPath) && !Directory.Exists(targetPath))
                {
                    // Clean up orphaned DB entry so dead ghost icons never appear
                    _library.Database.DeleteItem(item.Id);
                    prunedAny = true;
                    continue;
                }

                Items.Add(new FolderItemViewModel
                {
                    Id = item.Id,
                    DisplayName = item.DisplayName,
                    TargetPath = targetPath,
                    Kind = item.Kind,
                    IconSource = ExtractSystemIcon(targetPath)
                });
            }

            TxtEmptyHint.Visibility = (Items.Count == 0) ? Visibility.Visible : Visibility.Collapsed;

            if (prunedAny)
            {
                FolderContentsChanged?.Invoke(CurrentFolderId);
            }
        }

        private bool PromptExecutableAction(string exePath)
        {
            string fileName = Path.GetFileName(exePath);
            var result = System.Windows.MessageBox.Show(
                $"Вы переносите исполняемый файл \"{fileName}\".\n\n" +
                "Рекомендуется создать ярлык на программу, чтобы сохранить доступ к её файлам и зависимостям.\n\n" +
                "Создать ярлык в FastFolder (Да) или переместить файл целиком (Нет)?",
                "Импорт программы",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            return result == MessageBoxResult.Yes;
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
                            data.SetData("FastFolders.Item", item.Id);
                            var effect = System.Windows.DragDrop.DoDragDrop(element, data, System.Windows.DragDropEffects.Copy | System.Windows.DragDropEffects.Move);
                            _isDragging = false;

                            // If moved out or the physical file no longer exists at target path, remove from DB and panel
                            if (effect == System.Windows.DragDropEffects.Move || (!File.Exists(item.TargetPath) && !Directory.Exists(item.TargetPath)))
                            {
                                _library?.Database.DeleteItem(item.Id);
                                Items.Remove(item);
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
                OpenItem(item);
            }
        }

        private void ItemContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            IsInteracting = true;
        }

        private void ItemContextMenu_Closed(object sender, RoutedEventArgs e)
        {
            IsInteracting = false;
        }

        private void MenuItemOpen_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is FolderItemViewModel item)
            {
                OpenItem(item);
            }
        }

        private void MenuItemShowInStorage_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is FolderItemViewModel item)
            {
                ShowInStorage(item);
            }
        }

        private void MenuItemDelete_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is FolderItemViewModel item)
            {
                DeleteItemWithConfirmation(item);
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
            if (_library == null || item == null) return;

            IsInteracting = true;
            try
            {
                var res = System.Windows.MessageBox.Show(
                    this,
                    $"Вы уверены, что хотите удалить \"{item.DisplayName}\" из FastFolder?\n\n" +
                    "Файл будет перемещен в Корзину Windows.",
                    "Подтверждение удаления",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (res != MessageBoxResult.Yes) return;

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
                if (!success)
                {
                    System.Windows.MessageBox.Show(
                        this,
                        $"Не удалось переместить файл в Корзину Windows:\n{error}",
                        "Ошибка удаления",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    return;
                }

                Items.Remove(item);
                TxtEmptyHint.Visibility = (Items.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
                FolderContentsChanged?.Invoke(CurrentFolderId);
            }
            finally
            {
                IsInteracting = false;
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
                    IsInteracting = true;
                    try
                    {
                        System.Windows.MessageBox.Show(
                            this,
                            $"Файл или каталог не найден:\n{item.TargetPath}",
                            "Ошибка",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                    }
                    finally
                    {
                        IsInteracting = false;
                    }
                }
            }
            catch (Exception ex)
            {
                _library?.Log($"[HoverPanel] Ошибка запуска '{item.TargetPath}': {ex.Message}");
                IsInteracting = true;
                try
                {
                    System.Windows.MessageBox.Show(
                        this,
                        $"Не удалось открыть элемент:\n{ex.Message}",
                        "Ошибка",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
                finally
                {
                    IsInteracting = false;
                }
            }
        }
    }
}

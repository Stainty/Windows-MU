using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FastFolders.App.Views;
using FastFolders.Core.Desktop;
using FastFolders.Core.Lifecycle;
using FastFolders.Core.Models;
using FastFolders.Core.Storage;

namespace FastFolders.App.Hover
{
    public class HoverManager : IDisposable
    {
        private readonly LibraryManager _library;
        private readonly DesktopWatcher _desktopWatcher;
        private readonly HoverPanelWindow _panel;
        private readonly IntPtr _panelHwnd;
        private readonly DispatcherTimer _timer;

        private volatile List<DesktopItemInfo> _desktopFastFolders = new();
        private DesktopItemInfo? _hoveredItem;
        private DateTime _hoverStartTime = DateTime.MinValue;
        private bool _isPanelShown = false;
        private int _hoverFadeDurationMs = 0;
        private int _ticksSinceRefresh = 0;
        private int _isRefreshingDesktop = 0;
        private int _pendingRefresh = 0;
        private string? _suppressedFolderPath;
        private readonly Action<AppConfig> _configSavedHandler;
        private static readonly Dictionary<string, (long Ticks, BitmapSource? Icon)> _iconCache = new(StringComparer.OrdinalIgnoreCase);

        [DllImport("user32.dll")]
        static extern short GetAsyncKeyState(int vKey);

        const int VK_LBUTTON = 0x01;
        const int VK_RBUTTON = 0x02;
        const int VK_ESCAPE = 0x1B;

        [DllImport("user32.dll")]
        static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        static extern IntPtr WindowFromPoint(POINT Point);

        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("user32.dll")]
        static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll")]
        static extern bool IsChild(IntPtr hWndParent, IntPtr hWnd);

        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool DestroyIcon(IntPtr hIcon);

        [StructLayout(LayoutKind.Sequential)]
        struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct RECT
        {
            public int left;
            public int top;
            public int right;
            public int bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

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

        public HoverManager(LibraryManager library, DesktopWatcher desktopWatcher)
        {
            _library = library;
            _desktopWatcher = desktopWatcher;
            _panel = new HoverPanelWindow(_library);
            _panelHwnd = new WindowInteropHelper(_panel).EnsureHandle();
            _panel.FolderContentsChanged += OnPanelFolderContentsChanged;
            _panel.PanelCloseRequested += ClosePanelByUser;

            _timer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(40)
            };
            _timer.Tick += OnTimerTick;

            _hoverFadeDurationMs = ConfigManager.LoadConfig().HoverFadeDurationMs;
            _configSavedHandler = cfg => _hoverFadeDurationMs = cfg.HoverFadeDurationMs;
            ConfigManager.ConfigSaved += _configSavedHandler;
        }

        private void OnPanelFolderContentsChanged(string folderId)
        {
            try
            {
                var folder = _library.Database.GetFolderById(folderId);
                if (folder != null)
                {
                    var dbItems = _library.Database.GetItemsByFolderId(folderId);
                    var itemPaths = dbItems?.Select(i => _library.GetItemFullPath(i))
                        .Where(p => !string.IsNullOrEmpty(p) && (File.Exists(p) || Directory.Exists(p)))
                        .Take(4)
                        .ToList();

                    string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                    string ffolderPath = Path.Combine(desktopDir, $"{folder.DisplayName}.ffolder");

                    string cacheDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "FastFolders", "Cache", "Icons");
                    Directory.CreateDirectory(cacheDir);
                    string icoPath = Path.Combine(cacheDir, $"{folderId}.ico");

                    FastFolders.App.Icons.IconComposer.UpdateContainerIcon(folder.Style, icoPath, itemPaths, ffolderPath);
                    _library.Log($"[HoverManager] Обновлен динамический значок для '{folder.DisplayName}' ({itemPaths?.Count ?? 0} миниатюр)");
                }
            }
            catch (Exception ex)
            {
                _library.Log($"[HoverManager] Ошибка обновления значка при изменении содержимого: {ex.Message}");
            }
        }

        public void Start()
        {
            RefreshDesktopFolders();
            _timer.Start();
        }

        public void RefreshDesktopFolders()
        {
            if (Interlocked.CompareExchange(ref _isRefreshingDesktop, 1, 0) != 0)
            {
                Interlocked.Exchange(ref _pendingRefresh, 1);
                return;
            }

            Task.Run(() =>
            {
                try
                {
                    var list = DesktopHelper.GetFastFoldersOnDesktop();
                    _desktopFastFolders = list;
                    if (list.Count > 0)
                    {
                        _library.Log($"[HoverManager] FastFolders на рабочем столе: {list.Count} (первый: '{list[0].Name}')");
                    }
                }
                catch (Exception ex)
                {
                    _library.Log($"[HoverManager] Ошибка сканирования рабочего стола: {ex.Message}");
                }
                finally
                {
                    Interlocked.Exchange(ref _isRefreshingDesktop, 0);
                    if (Interlocked.Exchange(ref _pendingRefresh, 0) == 1)
                    {
                        RefreshDesktopFolders();
                    }
                }
            });
        }

        private bool IsForegroundFullscreenOnCursorMonitor(POINT pt)
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;

            // If the foreground window is the desktop or our own panel, it's not a covering fullscreen app
            if (DesktopHelper.IsDesktopWindow(fg)) return false;
            if (_panelHwnd != IntPtr.Zero && (fg == _panelHwnd || IsChild(_panelHwnd, fg))) return false;

            IntPtr hMonitor = MonitorFromPoint(pt, 2 /* MONITOR_DEFAULTTONEAREST */);
            if (hMonitor == IntPtr.Zero) return false;

            MONITORINFO mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (!GetMonitorInfo(hMonitor, ref mi)) return false;

            if (GetWindowRect(fg, out RECT fgRect))
            {
                if (fgRect.left <= mi.rcMonitor.left &&
                    fgRect.top <= mi.rcMonitor.top &&
                    fgRect.right >= mi.rcMonitor.right &&
                    fgRect.bottom >= mi.rcMonitor.bottom)
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsCursorDirectlyOverDesktop(POINT pt)
        {
            if (IsForegroundFullscreenOnCursorMonitor(pt))
            {
                return false;
            }

            IntPtr hwndUnderCursor = WindowFromPoint(pt);
            if (hwndUnderCursor == IntPtr.Zero) return false;

            return DesktopHelper.IsDesktopWindow(hwndUnderCursor);
        }

        private bool IsCursorOverPanelOrDesktop(POINT pt)
        {
            IntPtr hwndUnderCursor = WindowFromPoint(pt);
            if (hwndUnderCursor == IntPtr.Zero) return false;

            if (_panelHwnd != IntPtr.Zero && (hwndUnderCursor == _panelHwnd || IsChild(_panelHwnd, hwndUnderCursor)))
            {
                return true;
            }

            return DesktopHelper.IsDesktopWindow(hwndUnderCursor);
        }

        private void OnTimerTick(object? sender, EventArgs e)
        {
            if (!GetCursorPos(out POINT pt)) return;

            // Auto-refresh coordinates every 2.5 seconds (60 ticks * 40ms) when panel is not open
            _ticksSinceRefresh++;
            if (_ticksSinceRefresh >= 60 && !_isPanelShown)
            {
                _ticksSinceRefresh = 0;
                RefreshDesktopFolders();
            }

            if (_isPanelShown)
            {
                // Do not close panel while user interacts with context menu or modal dialog
                if (_panel.IsInteracting) return;

                if ((GetAsyncKeyState(VK_ESCAPE) & 0x8000) != 0)
                {
                    IntPtr fg = GetForegroundWindow();
                    if (fg == _panelHwnd || DesktopHelper.IsDesktopWindow(fg))
                    {
                        ClosePanelByUser();
                        return;
                    }
                }

                // Keep priority on the currently open panel when cursor is inside the panel window or the bridge to it,
                // even if another FastFolder icon on the desktop sits underneath.
                IntPtr hwndUnder = WindowFromPoint(pt);
                bool cursorOnOpenPanel = (_panelHwnd != IntPtr.Zero && (hwndUnder == _panelHwnd || IsChild(_panelHwnd, hwndUnder)))
                    || _panel.IsCursorOverPanelOrBridge(pt.x, pt.y);

                if (!cursorOnOpenPanel)
                {
                    var folders = _desktopFastFolders;

                    // Check if cursor is directly over another FastFolder icon on the desktop
                    DesktopItemInfo? otherFolder = null;
                    for (int i = 0; i < folders.Count; i++)
                    {
                        var f = folders[i];
                        if (f.Contains(pt.x, pt.y) && !string.Equals(f.FullPath, _panel.CurrentIconInfo.FullPath, StringComparison.OrdinalIgnoreCase))
                        {
                            otherFolder = f;
                            break;
                        }
                    }

                    if (otherFolder.HasValue)
                    {
                        _panel.HidePanel();
                        _isPanelShown = false;
                        _hoveredItem = otherFolder.Value;
                        _hoverStartTime = DateTime.UtcNow;
                        _library.Log($"[HoverManager] Немедленное переключение панели на '{otherFolder.Value.Name}'");
                        return;
                    }
                }

                // Check if cursor has left the union area of the icon and the panel,
                // OR if another window is covering the cursor (e.g. user Alt-Tabbed or moved to another app)
                if (!_panel.IsCursorInsideUnion(pt.x, pt.y) || !IsCursorOverPanelOrDesktop(pt))
                {
                    _panel.HidePanel();
                    _isPanelShown = false;
                    _hoveredItem = null;
                    _hoverStartTime = DateTime.MinValue;
                    _library.Log("[HoverManager] Закрытие hover-панели (курсор покинул область или перекрыт)");
                }
                return;
            }

            // Do not open hover panel while user is dragging or drawing a selection box on the desktop
            if ((GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0 || (GetAsyncKeyState(VK_RBUTTON) & 0x8000) != 0)
            {
                _hoveredItem = null;
                _hoverStartTime = DateTime.MinValue;
                return;
            }

            // If another window (Explorer, Game, Browser, etc.) is covering the desktop at this point,
            // or if a fullscreen app is active on this monitor, do not trigger hover!
            if (!IsCursorDirectlyOverDesktop(pt))
            {
                _hoveredItem = null;
                _hoverStartTime = DateTime.MinValue;
                return;
            }

            // Check if cursor is over any FastFolder
            var currentFolders = _desktopFastFolders;
            DesktopItemInfo? matched = null;
            for (int i = 0; i < currentFolders.Count; i++)
            {
                var folder = currentFolders[i];
                if (folder.Contains(pt.x, pt.y))
                {
                    matched = folder;
                    break;
                }
            }

            if (matched.HasValue)
            {
                if (!string.IsNullOrEmpty(_suppressedFolderPath) &&
                    string.Equals(matched.Value.FullPath, _suppressedFolderPath, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                _suppressedFolderPath = null;

                if (_hoveredItem?.FullPath != matched.Value.FullPath)
                {
                    _hoveredItem = matched.Value;
                    _hoverStartTime = DateTime.UtcNow;
                }
                else
                {
                    // Check if hovered for >= 300 ms
                    if ((DateTime.UtcNow - _hoverStartTime).TotalMilliseconds >= 300)
                    {
                        ShowPanelForFolder(matched.Value);
                    }
                }
            }
            else
            {
                _suppressedFolderPath = null;
                _hoveredItem = null;
                _hoverStartTime = DateTime.MinValue;
            }
        }

        private void ClosePanelByUser()
        {
            _suppressedFolderPath = _panel.CurrentIconInfo.FullPath;
            _panel.HidePanel();
            _isPanelShown = false;
            _hoveredItem = null;
            _hoverStartTime = DateTime.MinValue;
            _library.Log("[HoverManager] Закрытие hover-панели по клавише Esc");
        }

        private void ShowPanelForFolder(DesktopItemInfo iconInfo)
        {
            try
            {
                if (!File.Exists(iconInfo.FullPath)) return;

                var desc = FolderDescriptor.EnsureInitialized(iconInfo.FullPath);
                var folder = _library.Database.GetFolderById(desc.FolderId);
                var style = folder?.Style ?? FolderStyle.Custom;
                string folderName = folder?.DisplayName ?? Path.GetFileNameWithoutExtension(iconInfo.FullPath);

                var dbItems = _library.Database.GetItemsByFolderId(desc.FolderId);
                var viewModels = new List<FolderItemViewModel>();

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

                    viewModels.Add(new FolderItemViewModel
                    {
                        Id = item.Id,
                        DisplayName = item.DisplayName,
                        TargetPath = targetPath,
                        Kind = item.Kind,
                        IsMissing = !exists,
                        IconSource = exists ? ExtractSystemIcon(targetPath) : null
                    });
                }

                _library.Log($"[HoverManager] Открытие hover-панели для '{folderName}' ({iconInfo.FullPath}), элементов: {viewModels.Count}");
                _panel.SetFolderData(desc.FolderId, folderName, style, viewModels);
                _panel.PositionNear(iconInfo);
                _panel.ShowWithAnimation(_hoverFadeDurationMs);

                _isPanelShown = true;
            }
            catch (Exception ex)
            {
                _library.Log($"[HoverManager] Ошибка показа панели для '{iconInfo.FullPath}': {ex.Message}");
            }
        }

        private static BitmapSource? ExtractSystemIcon(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return null;

                long ticks = File.Exists(path)
                    ? File.GetLastWriteTimeUtc(path).Ticks
                    : (Directory.Exists(path) ? Directory.GetLastWriteTimeUtc(path).Ticks : 0);

                if (_iconCache.TryGetValue(path, out var cached) && cached.Ticks == ticks)
                {
                    return cached.Icon;
                }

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

                    if (_iconCache.Count > 500)
                    {
                        _iconCache.Clear();
                    }
                    _iconCache[path] = (ticks, img);
                    return img;
                }
            }
            catch { }
            return null;
        }

        public void RefreshOpenPanel(string folderId)
        {
            if (_isPanelShown && _panel.CurrentFolderId == folderId)
            {
                _panel.ReloadFolderItems();
            }
        }

        public void Dispose()
        {
            ConfigManager.ConfigSaved -= _configSavedHandler;
            _timer.Stop();
            _panel.Close();
        }
    }
}

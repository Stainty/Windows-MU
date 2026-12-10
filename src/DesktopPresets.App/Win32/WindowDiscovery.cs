using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DesktopPresets.App.Models;
using DesktopPresets.App.Services;

namespace DesktopPresets.App.Win32;

/// <summary>
/// Перечисление и фильтрация видимых пользовательских окон рабочего стола.
/// </summary>
public sealed class WindowDiscovery
{
    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Progman",
        "WorkerW",
        "Windows.UI.Core.CoreWindow",
        "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland"
    };

    private readonly MonitorService _monitorService = new();

    public IReadOnlyList<DiscoveredWindow> DiscoverUserWindows(bool resolveLaunchers = true)
    {
        var monitors = _monitorService.GetMonitors();
        var currentPid = (uint)Environment.ProcessId;
        var iconCache = new Dictionary<string, ImageSource?>(StringComparer.OrdinalIgnoreCase);
        var shortcuts = resolveLaunchers
            ? ShortcutResolver.GetStartMenuAndDesktopShortcuts()
            : [];
        var result = new List<DiscoveredWindow>();

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (TryCaptureWindow(hwnd, currentPid, monitors, iconCache, shortcuts, resolveLaunchers, out var window))
            {
                result.Add(window);
            }
            return true;
        }, IntPtr.Zero);

        return result;
    }

    private bool TryCaptureWindow(
        IntPtr hwnd,
        uint currentPid,
        IReadOnlyList<MonitorInfoItem> monitors,
        Dictionary<string, ImageSource?> iconCache,
        IReadOnlyList<ResolvedShortcut> shortcuts,
        bool resolveLaunchers,
        out DiscoveredWindow window)
    {
        window = null!;

        if (!NativeMethods.IsWindowVisible(hwnd))
        {
            return false;
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || pid == currentPid)
        {
            return false;
        }

        // Отсекаем скрытые окна UWP и окна других виртуальных рабочих столов.
        if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
        {
            return false;
        }

        // Отсекаем вспомогательные окна и всплывающие диалоги (но оставляем окна с WS_EX_APPWINDOW).
        var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0 || (exStyle & NativeMethods.WS_EX_NOACTIVATE) != 0)
        {
            return false;
        }

        if ((exStyle & NativeMethods.WS_EX_APPWINDOW) == 0 && NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER) != IntPtr.Zero)
        {
            return false;
        }

        var title = GetWindowTitle(hwnd);
        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        var className = GetWindowClassName(hwnd);
        if (IgnoredClasses.Contains(className))
        {
            return false;
        }

        var placement = new NativeMethods.WINDOWPLACEMENT
        {
            length = Marshal.SizeOf<NativeMethods.WINDOWPLACEMENT>()
        };
        if (!NativeMethods.GetWindowPlacement(hwnd, ref placement))
        {
            return false;
        }

        if (!NativeMethods.GetWindowRect(hwnd, out var rect))
        {
            return false;
        }

        // Свёрнутые окна имеют фиктивные координаты; для них берём rcNormalPosition или пропускаем нулевые.
        var isMinimized = placement.showCmd == NativeMethods.SW_SHOWMINIMIZED;
        if (!isMinimized && (rect.Width <= 0 || rect.Height <= 0))
        {
            return false;
        }

        var showState = placement.showCmd switch
        {
            NativeMethods.SW_SHOWMAXIMIZED => WindowShowState.Maximized,
            NativeMethods.SW_SHOWMINIMIZED => WindowShowState.Minimized,
            _ => WindowShowState.Normal
        };

        var monitor = isMinimized
            ? _monitorService.GetMonitorForRect(placement.rcNormalPosition, monitors)
            : _monitorService.GetMonitorForWindow(hwnd, monitors);
        var work = monitor?.WorkArea ?? new MonitorBounds(0, 0, 1920, 1080);
        var monArea = monitor?.MonitorArea ?? work;

        NativeMethods.RECT sourceRect;
        if (showState == WindowShowState.Normal && !isMinimized)
        {
            sourceRect = NativeMethods.DwmGetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS,
                out NativeMethods.RECT dwmRect,
                Marshal.SizeOf<NativeMethods.RECT>()) == 0 && dwmRect.Width > 0 && dwmRect.Height > 0
                ? dwmRect
                : rect;
        }
        else
        {
            // rcNormalPosition в WINDOWPLACEMENT задан в координатах виртуального экрана
            // со смещением только на панель задач целевого монитора.
            var offsetX = work.Left - monArea.Left;
            var offsetY = work.Top - monArea.Top;
            var normal = placement.rcNormalPosition;
            sourceRect = new NativeMethods.RECT
            {
                Left = normal.Left + offsetX,
                Top = normal.Top + offsetY,
                Right = normal.Right + offsetX,
                Bottom = normal.Bottom + offsetY
            };
        }

        var relBounds = ComputeRelativeBounds(sourceRect, work);

        var (exePath, processName, accessDenied) = GetProcessIdentity(pid);
        var icon = GetIconCached(exePath, iconCache);
        var launchInfo = !resolveLaunchers
            ? new ResolvedLaunchInfo(exePath, false, string.Empty)
            : accessDenied
                ? new ResolvedLaunchInfo(exePath, false, "Требуются права администратора")
                : LauncherResolver.Resolve(exePath, processName, shortcuts);

        window = new DiscoveredWindow
        {
            Hwnd = hwnd,
            ProcessId = pid,
            Title = title,
            DisplayName = title,
            ProcessName = processName,
            ExecutablePath = exePath,
            ClassName = className,
            MonitorDeviceName = monitor?.DeviceName ?? string.Empty,
            MonitorLabel = monitor?.FriendlyLabel ?? "Неизвестный монитор",
            WorkAreaRelativeBounds = relBounds,
            ShowState = showState,
            Icon = icon,
            IsAccessDenied = accessDenied,
            IsSelected = !accessDenied,
            AutoLaunchIfMissing = !accessDenied && launchInfo.AutoLaunchByDefault,
            LaunchPath = launchInfo.LaunchPath,
            LaunchArguments = launchInfo.Arguments,
            LaunchWorkingDirectory = launchInfo.WorkingDirectory,
            LaunchDisplayName = launchInfo.DisplayName,
            LaunchNote = launchInfo.Note
        };

        return true;
    }

    private static RelativeBounds ComputeRelativeBounds(NativeMethods.RECT rect, MonitorBounds work)
    {
        var x = Math.Clamp((double)(rect.Left - work.Left) / work.Width, 0.0, 0.95);
        var y = Math.Clamp((double)(rect.Top - work.Top) / work.Height, 0.0, 0.95);
        var w = Math.Clamp((double)rect.Width / work.Width, 0.05, 1.0);
        var h = Math.Clamp((double)rect.Height / work.Height, 0.05, 1.0);

        return new RelativeBounds { X = x, Y = y, Width = w, Height = h };
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        var length = NativeMethods.GetWindowTextLengthW(hwnd);
        if (length <= 0)
        {
            return string.Empty;
        }

        var buffer = new char[length + 1];
        var read = NativeMethods.GetWindowTextW(hwnd, buffer, buffer.Length);
        return read > 0 ? new string(buffer, 0, read) : string.Empty;
    }

    private static string GetWindowClassName(IntPtr hwnd)
    {
        var buffer = new char[256];
        var read = NativeMethods.GetClassNameW(hwnd, buffer, buffer.Length);
        return read > 0 ? new string(buffer, 0, read) : string.Empty;
    }

    private static (string ExePath, string ProcessName, bool AccessDenied) GetProcessIdentity(uint pid)
    {
        var exePath = string.Empty;
        var processName = string.Empty;
        var accessDenied = false;

        var hProcess = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProcess != IntPtr.Zero)
        {
            try
            {
                var buffer = new char[1024];
                var size = (uint)buffer.Length;
                if (NativeMethods.QueryFullProcessImageNameW(hProcess, 0, buffer, ref size))
                {
                    exePath = new string(buffer, 0, (int)size);
                    processName = Path.GetFileNameWithoutExtension(exePath);
                }
            }
            finally
            {
                NativeMethods.CloseHandle(hProcess);
            }
        }
        else
        {
            accessDenied = Marshal.GetLastWin32Error() == 5; // ERROR_ACCESS_DENIED
        }

        if (string.IsNullOrWhiteSpace(processName))
        {
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                processName = proc.ProcessName;
            }
            catch
            {
                processName = $"PID {pid}";
            }
        }

        return (exePath, processName, accessDenied);
    }

    private static ImageSource? GetIconCached(string exePath, Dictionary<string, ImageSource?> cache)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return null;
        }

        if (cache.TryGetValue(exePath, out var cached))
        {
            return cached;
        }

        ImageSource? result = null;
        try
        {
            using var icon = Icon.ExtractAssociatedIcon(exePath);
            if (icon is not null)
            {
                var bmp = Imaging.CreateBitmapSourceFromHIcon(
                    icon.Handle,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromWidthAndHeight(20, 20));
                bmp.Freeze();
                result = bmp;
            }
        }
        catch
        {
            result = null;
        }

        cache[exePath] = result;
        return result;
    }
}

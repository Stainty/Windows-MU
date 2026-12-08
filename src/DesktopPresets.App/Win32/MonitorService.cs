using System.Runtime.InteropServices;

namespace DesktopPresets.App.Win32;

public sealed record MonitorBounds(int Left, int Top, int Right, int Bottom)
{
    public int Width => Math.Max(1, Right - Left);
    public int Height => Math.Max(1, Bottom - Top);
}

public sealed record MonitorInfoItem(
    string DeviceName,
    MonitorBounds MonitorArea,
    MonitorBounds WorkArea,
    bool IsPrimary,
    int Index)
{
    public string FriendlyLabel => IsPrimary
        ? $"Монитор {Index} (Основной, {WorkArea.Width}x{WorkArea.Height})"
        : $"Монитор {Index} ({WorkArea.Width}x{WorkArea.Height})";
}

/// <summary>
/// Получение списка активных мониторов и их рабочих областей через Win32 API.
/// </summary>
public sealed class MonitorService
{
    public IReadOnlyList<MonitorInfoItem> GetMonitors()
    {
        var list = new List<MonitorInfoItem>();
        var index = 1;

        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr _, ref NativeMethods.RECT _, IntPtr _) =>
        {
            if (TryGetMonitorInfo(hMonitor, index, out var item))
            {
                list.Add(item);
                index++;
            }
            return true;
        }, IntPtr.Zero);

        return list;
    }

    public MonitorInfoItem? GetMonitorForWindow(IntPtr hwnd, IReadOnlyList<MonitorInfoItem> monitors)
    {
        var hMonitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        return ResolveMonitorFromHandle(hMonitor, monitors);
    }

    internal MonitorInfoItem? GetMonitorForRect(NativeMethods.RECT rect, IReadOnlyList<MonitorInfoItem> monitors)
    {
        var hMonitor = NativeMethods.MonitorFromRect(ref rect, NativeMethods.MONITOR_DEFAULTTONEAREST);
        return ResolveMonitorFromHandle(hMonitor, monitors);
    }

    public string GetFriendlyMonitorName(string? deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            return "Основной монитор";
        }

        var monitors = GetMonitors();
        var match = monitors.FirstOrDefault(m =>
            string.Equals(m.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
        return match?.FriendlyLabel ?? deviceName;
    }

    private static MonitorInfoItem? ResolveMonitorFromHandle(IntPtr hMonitor, IReadOnlyList<MonitorInfoItem> monitors)
    {
        if (hMonitor != IntPtr.Zero && TryGetMonitorInfo(hMonitor, 0, out var info))
        {
            var match = monitors.FirstOrDefault(m =>
                string.Equals(m.DeviceName, info.DeviceName, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors.FirstOrDefault();
    }

    private static bool TryGetMonitorInfo(IntPtr hMonitor, int index, out MonitorInfoItem item)
    {
        var mi = new NativeMethods.MONITORINFOEXW
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.MONITORINFOEXW>()
        };

        if (!NativeMethods.GetMonitorInfoW(hMonitor, ref mi))
        {
            item = null!;
            return false;
        }

        item = new MonitorInfoItem(
            DeviceName: mi.szDevice,
            MonitorArea: new MonitorBounds(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom),
            WorkArea: new MonitorBounds(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Right, mi.rcWork.Bottom),
            IsPrimary: (mi.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0,
            Index: index);
        return true;
    }
}

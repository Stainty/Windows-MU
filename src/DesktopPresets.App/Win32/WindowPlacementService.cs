using System.Runtime.InteropServices;
using DesktopPresets.App.Models;

namespace DesktopPresets.App.Win32;

public enum WindowRestoreStatus
{
    Restored,
    NotFound,
    Ambiguous,
    AccessDenied,
    Failed
}

public sealed record WindowRestoreItemResult(
    WindowSpec Spec,
    WindowRestoreStatus Status,
    string Message,
    bool MovedFromMissingMonitor = false);

/// <summary>
/// Восстановление положения, размеров и состояния окон на доступных мониторах.
/// </summary>
public sealed class WindowPlacementService
{
    private readonly MonitorService _monitorService = new();
    private readonly WindowDiscovery _windowDiscovery = new();
    private readonly WindowIdentityMatcher _matcher = new();

    public IReadOnlyList<WindowRestoreItemResult> RestoreExistingWindows(IReadOnlyList<WindowSpec> specs)
    {
        var monitors = _monitorService.GetMonitors();
        if (monitors.Count == 0)
        {
            return specs.Select(s => new WindowRestoreItemResult(
                s,
                WindowRestoreStatus.Failed,
                "Не удалось получить список мониторов.")).ToList();
        }

        var liveWindows = _windowDiscovery.DiscoverUserWindows();
        var matches = _matcher.Match(specs, liveWindows);

        return ApplyMatches(matches, monitors);
    }

    public IReadOnlyList<WindowRestoreItemResult> ApplyMatches(
        IReadOnlyList<WindowMatchResult> matches,
        IReadOnlyList<MonitorInfoItem> monitors)
    {
        var results = new List<WindowRestoreItemResult>();

        foreach (var match in matches)
        {
            switch (match.Status)
            {
                case WindowMatchStatus.NotFound:
                    results.Add(new WindowRestoreItemResult(match.Spec, WindowRestoreStatus.NotFound, match.Note));
                    break;
                case WindowMatchStatus.Ambiguous:
                    results.Add(new WindowRestoreItemResult(match.Spec, WindowRestoreStatus.Ambiguous, match.Note));
                    break;
                case WindowMatchStatus.AccessDenied:
                    results.Add(new WindowRestoreItemResult(match.Spec, WindowRestoreStatus.AccessDenied, match.Note));
                    break;
                case WindowMatchStatus.Matched when match.MatchedWindow is not null:
                    results.Add(ApplyPlacement(match.Spec, match.MatchedWindow.Hwnd, monitors));
                    break;
            }
        }

        return results;
    }

    public WindowRestoreItemResult ApplyPlacement(
        WindowSpec spec,
        IntPtr hwnd,
        IReadOnlyList<MonitorInfoItem> monitors)
    {
        var (targetMonitor, movedFromMissing) = ResolveMonitor(spec.MonitorDeviceName, monitors);
        var work = targetMonitor.WorkArea;

        var rel = spec.WorkAreaRelativeBounds;
        var rawWidth = (int)Math.Round(Math.Clamp(rel.Width, 0.05, 1.0) * work.Width);
        var rawHeight = (int)Math.Round(Math.Clamp(rel.Height, 0.05, 1.0) * work.Height);

        var width = Math.Clamp(rawWidth, Math.Min(200, work.Width), work.Width);
        var height = Math.Clamp(rawHeight, Math.Min(150, work.Height), work.Height);

        var rawX = work.Left + (int)Math.Round(Math.Clamp(rel.X, 0.0, 0.95) * work.Width);
        var rawY = work.Top + (int)Math.Round(Math.Clamp(rel.Y, 0.0, 0.95) * work.Height);

        var x = Math.Clamp(rawX, work.Left, Math.Max(work.Left, work.Right - width));
        var y = Math.Clamp(rawY, work.Top, Math.Max(work.Top, work.Bottom - height));

        if (spec.ShowState == WindowShowState.Minimized)
        {
            var offsetX = work.Left - targetMonitor.MonitorArea.Left;
            var offsetY = work.Top - targetMonitor.MonitorArea.Top;
            var placement = new NativeMethods.WINDOWPLACEMENT
            {
                length = Marshal.SizeOf<NativeMethods.WINDOWPLACEMENT>()
            };
            NativeMethods.GetWindowPlacement(hwnd, ref placement);
            placement.showCmd = NativeMethods.SW_SHOWMINNOACTIVE;
            placement.rcNormalPosition = new NativeMethods.RECT
            {
                Left = x - offsetX,
                Top = y - offsetY,
                Right = x - offsetX + width,
                Bottom = y - offsetY + height
            };
            NativeMethods.SetWindowPlacement(hwnd, ref placement);
            if (!NativeMethods.IsIconic(hwnd))
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWMINNOACTIVE);
            }

            return new WindowRestoreItemResult(
                spec,
                WindowRestoreStatus.Restored,
                "Восстановлено в свёрнутом виде.",
                movedFromMissing);
        }

        if (NativeMethods.IsIconic(hwnd))
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
        }

        // Сначала переводим в обычное состояние и задаём нормальные координаты на целевом мониторе.
        NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNORMAL);

        // Компенсируем невидимую тень рамки DWM, чтобы видимые границы совпали с DWMWA_EXTENDED_FRAME_BOUNDS.
        var (adjX, adjY, adjW, adjH) = AdjustForDwmFrame(hwnd, x, y, width, height);

        var posOk = NativeMethods.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            adjX,
            adjY,
            adjW,
            adjH,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);

        if (posOk)
        {
            // Повторный вызов компенсирует изменение размера после WM_DPICHANGED при переносе на монитор с другим DPI.
            (adjX, adjY, adjW, adjH) = AdjustForDwmFrame(hwnd, x, y, width, height);
            NativeMethods.SetWindowPos(
                hwnd,
                IntPtr.Zero,
                adjX,
                adjY,
                adjW,
                adjH,
                NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }

        if (!posOk)
        {
            var err = Marshal.GetLastWin32Error();
            return new WindowRestoreItemResult(
                spec,
                WindowRestoreStatus.Failed,
                $"Не удалось переместить окно (Win32 error {err}).",
                movedFromMissing);
        }

        if (spec.ShowState == WindowShowState.Maximized)
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWMAXIMIZED);
        }

        var note = movedFromMissing
            ? $"Восстановлено на основном мониторе (сохранённый монитор отключён)."
            : "Восстановлено.";

        return new WindowRestoreItemResult(spec, WindowRestoreStatus.Restored, note, movedFromMissing);
    }

    private static (int X, int Y, int Width, int Height) AdjustForDwmFrame(IntPtr hwnd, int x, int y, int width, int height)
    {
        if (NativeMethods.GetWindowRect(hwnd, out var winRect) &&
            NativeMethods.DwmGetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS,
                out NativeMethods.RECT dwmRect,
                Marshal.SizeOf<NativeMethods.RECT>()) == 0)
        {
            var leftInset = dwmRect.Left - winRect.Left;
            var topInset = dwmRect.Top - winRect.Top;
            var rightInset = winRect.Right - dwmRect.Right;
            var bottomInset = winRect.Bottom - dwmRect.Bottom;

            if (leftInset >= 0 && topInset >= 0 && rightInset >= 0 && bottomInset >= 0 &&
                leftInset <= 20 && topInset <= 20 && rightInset <= 20 && bottomInset <= 20)
            {
                return (x - leftInset, y - topInset, width + leftInset + rightInset, height + topInset + bottomInset);
            }
        }

        return (x, y, width, height);
    }

    private static (MonitorInfoItem Monitor, bool MovedFromMissing) ResolveMonitor(
        string savedDeviceName,
        IReadOnlyList<MonitorInfoItem> monitors)
    {
        if (!string.IsNullOrWhiteSpace(savedDeviceName))
        {
            var exact = monitors.FirstOrDefault(m =>
                string.Equals(m.DeviceName, savedDeviceName, StringComparison.OrdinalIgnoreCase));
            if (exact is not null)
            {
                return (exact, false);
            }

            var primary = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
            return (primary, true);
        }

        var defaultMonitor = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
        return (defaultMonitor, false);
    }
}

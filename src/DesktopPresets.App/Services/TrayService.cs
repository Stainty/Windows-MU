using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DesktopPresets.App.Services;

/// <summary>
/// Значок и контекстное меню системного трея.
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _trayIcon;
    private IntPtr _iconHandle;

    public TrayService(
        Action onOpenQuickSelector,
        Action onOpenMainWindow,
        Action onCreateSnapshot,
        Action onOpenSettings,
        Action onExit)
    {
        _trayIcon = CreateTrayIcon(out _iconHandle);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Открыть быстрый селектор", null, (_, _) => onOpenQuickSelector());
        menu.Items.Add("Показать все пресеты", null, (_, _) => onOpenMainWindow());
        menu.Items.Add("Создать пресет", null, (_, _) => onCreateSnapshot());
        menu.Items.Add("Настройки", null, (_, _) => onOpenSettings());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => onExit());

        _notifyIcon = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = "Desktop Presets",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => onOpenQuickSelector();
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _trayIcon.Dispose();

        if (_iconHandle != IntPtr.Zero)
        {
            DestroyIcon(_iconHandle);
            _iconHandle = IntPtr.Zero;
        }
    }

    private static Icon CreateTrayIcon(out IntPtr hIcon)
    {
        using var bitmap = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using var bgBrush = new SolidBrush(Color.FromArgb(255, 37, 99, 235));
        using var tileBrush = new SolidBrush(Color.White);

        g.FillRoundedRectangle(bgBrush, 1, 1, 30, 30, 6);
        g.FillRoundedRectangle(tileBrush, 6, 6, 9, 9, 2);
        g.FillRoundedRectangle(tileBrush, 17, 6, 9, 9, 2);
        g.FillRoundedRectangle(tileBrush, 6, 17, 9, 9, 2);
        g.FillRoundedRectangle(tileBrush, 17, 17, 9, 9, 2);

        hIcon = bitmap.GetHicon();
        return Icon.FromHandle(hIcon);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}

internal static class GraphicsExtensions
{
    public static void FillRoundedRectangle(this Graphics g, Brush brush, float x, float y, float width, float height, float radius)
    {
        using var path = new GraphicsPath();
        var diameter = radius * 2;
        path.AddArc(x, y, diameter, diameter, 180, 90);
        path.AddArc(x + width - diameter, y, diameter, diameter, 270, 90);
        path.AddArc(x + width - diameter, y + height - diameter, diameter, diameter, 0, 90);
        path.AddArc(x, y + height - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        g.FillPath(brush, path);
    }
}

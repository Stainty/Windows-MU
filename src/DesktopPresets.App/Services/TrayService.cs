using System.Drawing;
using System.Windows;
using System.Windows.Forms;
using Application = System.Windows.Application;

namespace DesktopPresets.App.Services;

/// <summary>
/// Значок и контекстное меню системного трея.
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _trayIcon;

    public TrayService(
        Action onOpenQuickSelector,
        Action onOpenMainWindow,
        Action onCreateSnapshot,
        Action onOpenSettings,
        Action onExit)
    {
        _trayIcon = LoadAppIcon();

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
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            var streamInfo = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (streamInfo is not null)
            {
                using var stream = streamInfo.Stream;
                return new Icon(stream);
            }
        }
        catch
        {
            // Fallback на системную иконку при ошибке загрузки ресурса.
        }

        return (Icon)SystemIcons.Application.Clone();
    }
}

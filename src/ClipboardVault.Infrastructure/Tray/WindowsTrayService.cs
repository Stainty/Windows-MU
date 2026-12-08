using System.Drawing;
using System.Windows.Forms;
using ClipboardVault.Core.Services;

namespace ClipboardVault.Infrastructure.Tray;

/// <summary>
/// Значок и контекстное меню приложения в системном трее Windows.
/// </summary>
public sealed class WindowsTrayService : ITrayService
{
    private readonly Func<Icon?> _iconFactory;
    private NotifyIcon? _notifyIcon;
    private ContextMenuStrip? _contextMenu;
    private ToolStripMenuItem? _lockOrUnlockItem;
    private Font? _openItemFont;
    private Icon? _ownedIcon;
    private bool _disposed;

    public event EventHandler? OpenRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? LockOrUnlockRequested;
    public event EventHandler? ExitRequested;

    public WindowsTrayService(Func<Icon?> iconFactory)
    {
        _iconFactory = iconFactory;
    }

    public void Initialize(string tooltipText)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _ownedIcon = _iconFactory();
        _contextMenu = BuildContextMenu();

        _notifyIcon = new NotifyIcon
        {
            Icon = _ownedIcon ?? SystemIcons.Application,
            Text = tooltipText,
            ContextMenuStrip = _contextMenu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);
    }

    public void ShowNotification(string title, string message, bool isError = false)
    {
        if (_disposed || _notifyIcon is null)
        {
            return;
        }

        ToolTipIcon icon = isError ? ToolTipIcon.Warning : ToolTipIcon.Info;
        _notifyIcon.ShowBalloonTip(3000, title, message, icon);
    }

    private ContextMenuStrip BuildContextMenu()
    {
        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            Renderer = new DarkMenuRenderer(),
            ForeColor = Color.FromArgb(248, 250, 252),
            BackColor = Color.FromArgb(21, 30, 46)
        };

        _openItemFont = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        var openItem = new ToolStripMenuItem("Открыть")
        {
            Font = _openItemFont
        };
        openItem.Click += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);

        var settingsItem = new ToolStripMenuItem("Настройки");
        settingsItem.Click += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);

        _lockOrUnlockItem = new ToolStripMenuItem("Заблокировать хранилище")
        {
            Visible = false
        };
        _lockOrUnlockItem.Click += (_, _) => LockOrUnlockRequested?.Invoke(this, EventArgs.Empty);

        var exitItem = new ToolStripMenuItem("Выход");
        exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        menu.Items.Add(openItem);
        menu.Items.Add(settingsItem);
        menu.Items.Add(_lockOrUnlockItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        return menu;
    }

    public void SetVaultState(bool isPasswordMode, bool isUnlocked)
    {
        if (_disposed || _lockOrUnlockItem is null)
        {
            return;
        }

        _lockOrUnlockItem.Visible = isPasswordMode;
        _lockOrUnlockItem.Text = isUnlocked ? "Заблокировать хранилище" : "Разблокировать хранилище";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_notifyIcon is not null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }

        _contextMenu?.Dispose();
        _contextMenu = null;

        _openItemFont?.Dispose();
        _openItemFont = null;

        _ownedIcon?.Dispose();
        _ownedIcon = null;
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkMenuColorTable())
        {
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = Color.FromArgb(248, 250, 252);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using var pen = new Pen(Color.FromArgb(38, 53, 74));
            e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
        }
    }

    private sealed class DarkMenuColorTable : ProfessionalColorTable
    {
        private static readonly Color Bg = Color.FromArgb(21, 30, 46);
        private static readonly Color Border = Color.FromArgb(38, 53, 74);
        private static readonly Color Hover = Color.FromArgb(38, 53, 74);

        public override Color MenuStripGradientBegin => Bg;
        public override Color MenuStripGradientEnd => Bg;
        public override Color ToolStripDropDownBackground => Bg;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color ImageMarginGradientBegin => Bg;
        public override Color ImageMarginGradientMiddle => Bg;
        public override Color ImageMarginGradientEnd => Bg;
    }
}

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using HideTray.Native;

namespace HideTray.Services
{
    public class AppTrayIcon : IDisposable
    {
        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _contextMenu;
        private readonly ToolStripMenuItem _toggleMenuItem;
        private readonly ToolStripMenuItem _openMenuItem;
        private readonly ToolStripMenuItem _settingsMenuItem;
        private readonly ToolStripMenuItem _restoreAllMenuItem;
        private readonly ToolStripMenuItem _exitMenuItem;
        private readonly Font _boldFont;
        private readonly System.Windows.Forms.Timer _clickTimer;

        public event Action? ToggleRequested;
        public event Action? ShowMainRequested;
        public event Action? ShowSettingsRequested;
        public event Action? RestoreAllRequested;
        public event Action? ExitRequested;

        private readonly Icon _iconVisible;
        private readonly Icon _iconHidden;

        public AppTrayIcon()
        {
            _iconVisible = LoadBaseIcon();
            _iconHidden = CreateBadgedIcon(_iconVisible);

            _contextMenu = new ContextMenuStrip
            {
                Renderer = new DarkMenuRenderer(),
                ShowImageMargin = false
            };

            _toggleMenuItem = new ToolStripMenuItem("Скрыть выбранные значки", null, (s, e) => ToggleRequested?.Invoke());
            _boldFont = new Font(_toggleMenuItem.Font, FontStyle.Bold);
            _toggleMenuItem.Font = _boldFont;

            _openMenuItem = new ToolStripMenuItem("Открыть HideTray", null, (s, e) => ShowMainRequested?.Invoke());
            _settingsMenuItem = new ToolStripMenuItem("Настройки...", null, (s, e) => ShowSettingsRequested?.Invoke());
            _restoreAllMenuItem = new ToolStripMenuItem("Восстановить все значки трея", null, (s, e) => RestoreAllRequested?.Invoke());
            _exitMenuItem = new ToolStripMenuItem("Выход", null, (s, e) => ExitRequested?.Invoke());

            _contextMenu.Items.Add(_toggleMenuItem);
            _contextMenu.Items.Add(_openMenuItem);
            _contextMenu.Items.Add(_settingsMenuItem);
            _contextMenu.Items.Add(new ToolStripSeparator());
            _contextMenu.Items.Add(_restoreAllMenuItem);
            _contextMenu.Items.Add(new ToolStripSeparator());
            _contextMenu.Items.Add(_exitMenuItem);

            _clickTimer = new System.Windows.Forms.Timer
            {
                Interval = Math.Max(150, SystemInformation.DoubleClickTime)
            };
            _clickTimer.Tick += (s, e) =>
            {
                _clickTimer.Stop();
                ToggleRequested?.Invoke();
            };

            _notifyIcon = new NotifyIcon
            {
                Icon = _iconVisible,
                Text = "HideTray: значки показаны (клик для скрытия)",
                Visible = true,
                ContextMenuStrip = _contextMenu
            };

            _notifyIcon.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    _clickTimer.Stop();
                    _clickTimer.Start();
                }
                else if (e.Button == MouseButtons.Middle)
                {
                    ShowMainRequested?.Invoke();
                }
            };

            _notifyIcon.MouseDoubleClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    _clickTimer.Stop();
                    ShowMainRequested?.Invoke();
                }
            };
        }

        public void UpdateState(bool isHidden)
        {
            if (isHidden)
            {
                _notifyIcon.Icon = _iconHidden;
                _notifyIcon.Text = "HideTray: значки скрыты (клик для показа)";
                _toggleMenuItem.Text = "Показать скрытые значки";
            }
            else
            {
                _notifyIcon.Icon = _iconVisible;
                _notifyIcon.Text = "HideTray: значки показаны (клик для скрытия)";
                _toggleMenuItem.Text = "Скрыть выбранные значки";
            }
        }

        public void ShowNotification(string title, string message, ToolTipIcon icon = ToolTipIcon.Info)
        {
            _notifyIcon.ShowBalloonTip(2000, title, message, icon);
        }

        private static Icon LoadBaseIcon()
        {
            try
            {
                var uri = new Uri("pack://application:,,,/Assets/app.ico");
                var resourceInfo = System.Windows.Application.GetResourceStream(uri);
                if (resourceInfo != null)
                {
                    using var stream = resourceInfo.Stream;
                    return new Icon(stream, 32, 32);
                }
            }
            catch
            {
            }

            return (Icon)SystemIcons.Application.Clone();
        }

        private static Icon CreateBadgedIcon(Icon baseIcon)
        {
            try
            {
                using var bmp = new Bitmap(32, 32);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.DrawIcon(baseIcon, new Rectangle(0, 0, 32, 32));

                    using var borderBrush = new SolidBrush(Color.FromArgb(255, 11, 15, 25));
                    g.FillEllipse(borderBrush, 18, 18, 13, 13);

                    using var redBrush = new SolidBrush(Color.FromArgb(255, 239, 68, 68));
                    g.FillEllipse(redBrush, 20, 20, 9, 9);
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using var tempIcon = Icon.FromHandle(hIcon);
                    return (Icon)tempIcon.Clone();
                }
                finally
                {
                    Win32.DestroyIcon(hIcon);
                }
            }
            catch
            {
                return (Icon)baseIcon.Clone();
            }
        }

        public void Dispose()
        {
            _clickTimer.Stop();
            _clickTimer.Dispose();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _contextMenu.Dispose();
            _boldFont.Dispose();
            _iconVisible.Dispose();
            _iconHidden.Dispose();
        }

        private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
        {
            public DarkMenuRenderer() : base(new DarkColorTable())
            {
                RoundedEdges = false;
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = Color.FromArgb(0xF8, 0xFA, 0xFC);
                base.OnRenderItemText(e);
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                int y = e.Item.Height / 2;
                using var pen = new Pen(Color.FromArgb(0x26, 0x35, 0x4A));
                e.Graphics.DrawLine(pen, 6, y, e.Item.Width - 6, y);
            }
        }

        private sealed class DarkColorTable : ProfessionalColorTable
        {
            private static readonly Color Bg = Color.FromArgb(0x0B, 0x11, 0x20);
            private static readonly Color Hover = Color.FromArgb(0x1E, 0x29, 0x3B);
            private static readonly Color Border = Color.FromArgb(0x26, 0x35, 0x4A);

            public override Color ToolStripDropDownBackground => Bg;
            public override Color MenuBorder => Border;
            public override Color MenuItemBorder => Border;
            public override Color MenuItemSelected => Hover;
            public override Color MenuItemSelectedGradientBegin => Hover;
            public override Color MenuItemSelectedGradientEnd => Hover;
            public override Color ImageMarginGradientBegin => Bg;
            public override Color ImageMarginGradientMiddle => Bg;
            public override Color ImageMarginGradientEnd => Bg;
        }
    }
}

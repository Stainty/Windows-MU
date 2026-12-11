using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using HideTray.Native;

namespace HideTray.Views
{
    public enum AppMessageType
    {
        Info,
        Success,
        Warning,
        Error,
        Question
    }

    public partial class AppMessageBox : Window
    {
        public bool Result { get; private set; }

        private AppMessageBox(
            string message,
            string title,
            AppMessageType type,
            string primaryText,
            string? secondaryText)
        {
            InitializeComponent();

            Title = title;
            TitleText.Text = title;
            MessageText.Text = message;
            BtnPrimary.Content = primaryText;

            if (!string.IsNullOrEmpty(secondaryText))
            {
                BtnSecondary.Content = secondaryText;
                BtnSecondary.Visibility = Visibility.Visible;
            }

            ConfigureBadge(type);
        }

        private void ConfigureBadge(AppMessageType type)
        {
            switch (type)
            {
                case AppMessageType.Success:
                    BadgeBorder.Background = (System.Windows.Media.Brush)FindResource("ThemeStatusGreenBrush");
                    BadgeGlyph.Text = "✓";
                    break;
                case AppMessageType.Warning:
                    BadgeBorder.Background = (System.Windows.Media.Brush)FindResource("ThemeStatusAmberBrush");
                    BadgeGlyph.Text = "!";
                    break;
                case AppMessageType.Error:
                    BadgeBorder.Background = (System.Windows.Media.Brush)FindResource("ThemeStatusRedBrush");
                    BadgeGlyph.Text = "✕";
                    break;
                case AppMessageType.Question:
                    BadgeBorder.Background = (System.Windows.Media.Brush)FindResource("ThemePrimaryBrush");
                    BadgeGlyph.Text = "?";
                    break;
                default:
                    BadgeBorder.Background = (System.Windows.Media.Brush)FindResource("ThemePrimaryBrush");
                    BadgeGlyph.Text = "i";
                    break;
            }
        }

        public static void ShowInfo(string message, string title = "HideTray", Window? owner = null)
        {
            ShowDialogInternal(message, title, AppMessageType.Info, "ОК", null, owner);
        }

        public static void ShowWarning(string message, string title = "HideTray", Window? owner = null)
        {
            ShowDialogInternal(message, title, AppMessageType.Warning, "ОК", null, owner);
        }

        public static void ShowError(string message, string title = "HideTray", Window? owner = null)
        {
            ShowDialogInternal(message, title, AppMessageType.Error, "ОК", null, owner);
        }

        public static bool ShowQuestion(
            string message,
            string title = "HideTray",
            string yesText = "Да",
            string noText = "Нет",
            Window? owner = null)
        {
            return ShowDialogInternal(message, title, AppMessageType.Question, yesText, noText, owner);
        }

        private static bool ShowDialogInternal(
            string message,
            string title,
            AppMessageType type,
            string primaryText,
            string? secondaryText,
            Window? owner)
        {
            var dlg = new AppMessageBox(message, title, type, primaryText, secondaryText);
            if (owner != null && owner.IsVisible)
            {
                dlg.Owner = owner;
                dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                dlg.WindowStartupLocation = WindowStartupLocation.Manual;
                dlg.Topmost = true;
                dlg.Loaded += (_, _) => PositionOnCursorMonitor(dlg);
            }

            dlg.ShowDialog();
            return dlg.Result;
        }

        private static void PositionOnCursorMonitor(Window dlg)
        {
            try
            {
                if (!Win32.GetCursorPos(out Win32.POINT pt)) return;
                IntPtr hMon = Win32.MonitorFromPoint(pt, Win32.MONITOR_DEFAULTTONEAREST);
                if (hMon == IntPtr.Zero) return;

                var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
                if (!Win32.GetMonitorInfo(hMon, ref mi)) return;

                IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(dlg).Handle;
                if (hwnd == IntPtr.Zero) return;

                // First move window to the target monitor so PerMonitorV2 DPI scaling settles, then center in physical pixels
                Win32.SetWindowPos(hwnd, IntPtr.Zero, mi.rcWork.Left, mi.rcWork.Top, 0, 0,
                    0x0001 /* SWP_NOSIZE */ | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);

                if (Win32.GetWindowRect(hwnd, out Win32.RECT wndRect))
                {
                    int x = mi.rcWork.Left + Math.Max(0, (mi.rcWork.Width - wndRect.Width) / 2);
                    int y = mi.rcWork.Top + Math.Max(0, (mi.rcWork.Height - wndRect.Height) / 2);
                    Win32.SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0,
                        0x0001 /* SWP_NOSIZE */ | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE);
                }
            }
            catch { }
        }

        private void BtnPrimary_Click(object sender, RoutedEventArgs e)
        {
            Result = true;
            Close();
        }

        private void BtnSecondary_Click(object sender, RoutedEventArgs e)
        {
            Result = false;
            Close();
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Result = false;
            Close();
        }
    }
}

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using HideTray.Models;
using HideTray.Native;
using HideTray.Services;
using HideTray.ViewModels;
using HideTray.Views;

namespace HideTray
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _viewModel;
        private readonly AppTrayIcon _trayIcon;
        private readonly Action _openSettingsAction;

        private bool _isExplicitExit = false;
        private bool _isCapturingHotkey = false;
        private bool _hasShownMinimizeNotice = false;

        public MainWindow(MainViewModel viewModel, AppTrayIcon trayIcon, Action openSettingsAction)
        {
            InitializeComponent();
            DataContext = viewModel;
            _viewModel = viewModel;
            _trayIcon = trayIcon;
            _openSettingsAction = openSettingsAction;

            SourceInitialized += MainWindow_SourceInitialized;
            Loaded += MainWindow_Loaded;
        }

        private void MainWindow_SourceInitialized(object? sender, EventArgs e)
        {
            var handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(WindowProc);
        }

        private static IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Win32.WM_GETMINMAXINFO)
            {
                WmGetMinMaxInfo(hwnd, lParam);
                handled = true;
            }
            return IntPtr.Zero;
        }

        private static void WmGetMinMaxInfo(IntPtr hwnd, IntPtr lParam)
        {
            var mmi = Marshal.PtrToStructure<Win32.MINMAXINFO>(lParam);

            IntPtr monitor = Win32.MonitorFromWindow(hwnd, Win32.MONITOR_DEFAULTTONEAREST);
            if (monitor != IntPtr.Zero)
            {
                var monitorInfo = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
                if (Win32.GetMonitorInfo(monitor, ref monitorInfo))
                {
                    var rcWorkArea = monitorInfo.rcWork;
                    var rcMonitorArea = monitorInfo.rcMonitor;
                    mmi.ptMaxPosition.X = Math.Abs(rcWorkArea.Left - rcMonitorArea.Left);
                    mmi.ptMaxPosition.Y = Math.Abs(rcWorkArea.Top - rcMonitorArea.Top);
                    mmi.ptMaxSize.X = Math.Abs(rcWorkArea.Right - rcWorkArea.Left);
                    mmi.ptMaxSize.Y = Math.Abs(rcWorkArea.Bottom - rcWorkArea.Top);
                }
            }

            Marshal.StructureToPtr(mmi, lParam, true);
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            await _viewModel.RefreshTrayItemsAsync();
        }

        public void AllowExit()
        {
            _isExplicitExit = true;
        }

        private void Window_StateChanged(object sender, EventArgs e)
        {
            if (WindowState == WindowState.Maximized)
            {
                MaximizeGlyph.Data = Geometry.Parse("M 0,2 L 7,2 L 7,9 L 0,9 Z M 2,2 L 2,0 L 9,0 L 9,7 L 7,7");
                BtnMaximize.ToolTip = "Восстановить";
            }
            else
            {
                MaximizeGlyph.Data = Geometry.Parse("M 0,0 L 9,0 L 9,9 L 0,9 Z");
                BtnMaximize.ToolTip = "Развернуть";
            }
        }

        private void Window_Deactivated(object sender, EventArgs e)
        {
            if (_isCapturingHotkey)
            {
                StopHotkeyCapture();
            }
        }

        private void BtnMinimize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void BtnMaximize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void BtnCloseWindow_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void BtnToggle_Click(object sender, RoutedEventArgs e)
        {
            _viewModel.ToggleHideMode();
        }

        private async void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            await _viewModel.RefreshTrayItemsAsync();
        }

        private void BtnClearSearch_Click(object sender, RoutedEventArgs e)
        {
            _viewModel.SearchText = string.Empty;
            SearchBox.Focus();
        }

        private void BtnSelectAll_Click(object sender, RoutedEventArgs e)
        {
            if (_viewModel.ShowSystemIcons)
            {
                bool confirm = AppMessageBox.ShowQuestion(
                    "Включено отображение системных значков (часы, громкость, сеть). Вы действительно хотите отметить все значки, включая системные?",
                    "Предупреждение",
                    "Выбрать все",
                    "Отмена",
                    this
                );
                if (!confirm) return;
            }

            _viewModel.SelectAll(true);
        }

        private void BtnDeselectAll_Click(object sender, RoutedEventArgs e)
        {
            _viewModel.SelectAll(false);
        }

        private void BtnOpenSettings_Click(object sender, RoutedEventArgs e)
        {
            _openSettingsAction();
        }

        private void TrayListBoxItem_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            // Ignore clicks that originated inside the CheckBox itself (so we don't double-toggle)
            if (e.OriginalSource is DependencyObject source && FindVisualParent<System.Windows.Controls.CheckBox>(source) != null)
            {
                return;
            }

            if (sender is ListBoxItem lbi && lbi.DataContext is TrayAppItem item)
            {
                item.IsMarkedForHiding = !item.IsMarkedForHiding;
            }
        }

        private void TrayListBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (_isCapturingHotkey) return;

            if (e.Key == Key.Space && TrayListBox.SelectedItem is TrayAppItem item)
            {
                item.IsMarkedForHiding = !item.IsMarkedForHiding;
                e.Handled = true;
            }
        }

        private static T? FindVisualParent<T>(DependencyObject? current) where T : DependencyObject
        {
            while (current != null)
            {
                if (current is T found) return found;

                if (current is System.Windows.Media.Visual || current is System.Windows.Media.Media3D.Visual3D)
                {
                    current = VisualTreeHelper.GetParent(current);
                }
                else
                {
                    current = LogicalTreeHelper.GetParent(current);
                }
            }
            return null;
        }

        private void BtnChangeHotkey_Click(object sender, RoutedEventArgs e)
        {
            if (_isCapturingHotkey)
            {
                StopHotkeyCapture();
                return;
            }

            _isCapturingHotkey = true;
            _viewModel.SuspendHotkey();
            btnChangeHotkey.Content = "Нажмите клавиши... (Esc — отмена)";
            btnChangeHotkey.Background = (System.Windows.Media.Brush)FindResource("ThemeStatusRedBgBrush");
            btnChangeHotkey.BorderBrush = (System.Windows.Media.Brush)FindResource("ThemeStatusRedBrush");
            PreviewKeyDown += MainWindow_PreviewKeyDown;
        }

        private void MainWindow_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (!_isCapturingHotkey) return;

            e.Handled = true;

            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.ImeProcessed) key = e.ImeProcessedKey;
            else if (key == Key.DeadCharProcessed) key = e.DeadCharProcessedKey;

            if (key == Key.Escape)
            {
                StopHotkeyCapture();
                return;
            }

            if (key == Key.LeftCtrl || key == Key.RightCtrl ||
                key == Key.LeftAlt || key == Key.RightAlt ||
                key == Key.LeftShift || key == Key.RightShift ||
                key == Key.LWin || key == Key.RWin)
            {
                return;
            }

            uint mods = 0;
            var parts = new List<string>();

            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                mods |= (uint)HotkeyModifiers.Control;
                parts.Add("Ctrl");
            }
            if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0)
            {
                mods |= (uint)HotkeyModifiers.Alt;
                parts.Add("Alt");
            }
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
            {
                mods |= (uint)HotkeyModifiers.Shift;
                parts.Add("Shift");
            }
            if ((Keyboard.Modifiers & ModifierKeys.Windows) != 0)
            {
                mods |= (uint)HotkeyModifiers.Win;
                parts.Add("Win");
            }

            bool isFunctionKey = key >= Key.F1 && key <= Key.F24;
            if (mods == 0 && !isFunctionKey)
            {
                StopHotkeyCapture();
                AppMessageBox.ShowWarning(
                    "Используйте хотя бы один модификатор (Ctrl, Alt, Shift или Win) или функциональную клавишу (F1–F24).",
                    "Некорректный хоткей",
                    this
                );
                return;
            }

            int vk = KeyInterop.VirtualKeyFromKey(key);
            parts.Add(FormatKeyName(key));

            string displayText = string.Join(" + ", parts);

            bool updated = _viewModel.UpdateHotkey(mods, vk, displayText);
            StopHotkeyCapture();

            if (!updated)
            {
                AppMessageBox.ShowWarning(
                    $"Не удалось назначить комбинацию «{displayText}» — возможно, она уже занята системой или другой программой.\n\nПрежний хоткей сохранён.",
                    "Конфликт хоткея",
                    this
                );
            }
        }

        private static string FormatKeyName(Key key)
        {
            if (key >= Key.D0 && key <= Key.D9)
                return ((int)(key - Key.D0)).ToString();
            if (key >= Key.NumPad0 && key <= Key.NumPad9)
                return $"Num{(int)(key - Key.NumPad0)}";

            return key switch
            {
                Key.OemPlus => "+",
                Key.OemMinus => "-",
                Key.OemComma => ",",
                Key.OemPeriod => ".",
                Key.OemQuestion => "/",
                Key.OemSemicolon => ";",
                Key.OemQuotes => "'",
                Key.OemOpenBrackets => "[",
                Key.OemCloseBrackets => "]",
                Key.OemPipe => "\\",
                Key.OemTilde => "`",
                Key.Next => "PageDown",
                Key.Prior => "PageUp",
                Key.Capital => "CapsLock",
                _ => key.ToString()
            };
        }

        private void StopHotkeyCapture()
        {
            _isCapturingHotkey = false;
            PreviewKeyDown -= MainWindow_PreviewKeyDown;
            btnChangeHotkey.Content = "Назначить хоткей";
            btnChangeHotkey.ClearValue(BackgroundProperty);
            btnChangeHotkey.ClearValue(BorderBrushProperty);
            _viewModel.ResumeHotkey();
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (!_isExplicitExit)
            {
                e.Cancel = true;
                Hide();

                if (!_hasShownMinimizeNotice)
                {
                    _hasShownMinimizeNotice = true;
                    _trayIcon.ShowNotification(
                        "HideTray свёрнут в трей",
                        "Приложение продолжает работать. Кликните по иконке в трее или нажмите хоткей для скрытия/показа значков."
                    );
                }
            }
        }
    }
}

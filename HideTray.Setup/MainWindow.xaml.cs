using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using HideTray.Services;
using Microsoft.Win32;

namespace HideTray.Setup
{
    public partial class MainWindow : Window
    {
        private const string AppName = "HideTray";
        private const string UninstallRegPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\HideTray";
        private const string ShutdownEventName = @"Local\HideTray_ShutdownEvent";

        private readonly bool _isUninstallMode;
        private bool _isCompleted = false;
        private bool _isBusy = false;
        private string? _pendingCleanupInstallDir;

        public MainWindow()
        {
            InitializeComponent();

            var args = Environment.GetCommandLineArgs();
            _isUninstallMode = args.Any(a => string.Equals(a, "--uninstall", StringComparison.OrdinalIgnoreCase));

            if (_isUninstallMode)
            {
                ConfigureUninstallUi();
            }
            else
            {
                TxtInstallPath.Text = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Programs",
                    AppName
                );
            }
        }

        private void ConfigureUninstallUi()
        {
            Title = "Удаление HideTray";
            TitleBarText.Text = "Удаление HideTray";
            HeaderTitle.Text = "Удаление HideTray";
            HeaderSubtitle.Text = "Удаление программы, ярлыков и задач автозапуска";

            PathCard.Visibility = Visibility.Collapsed;
            AutostartCard.Visibility = Visibility.Collapsed;
            OptionsCard.Visibility = Visibility.Collapsed;

            BtnInstall.Content = "Удалить";
            ShowStatus("Все скрытые значки трея будут предварительно восстановлены. Настройки в %LocalAppData%\\HideTray сохранятся.", isError: false);
        }

        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            using var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description = "Выберите папку для установки HideTray",
                SelectedPath = TxtInstallPath.Text
            };

            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
            {
                TxtInstallPath.Text = dialog.SelectedPath;
            }
        }

        private async void BtnInstall_Click(object sender, RoutedEventArgs e)
        {
            if (_isCompleted)
            {
                Close();
                return;
            }

            if (_isUninstallMode)
            {
                await RunUninstallAsync();
                return;
            }

            string targetDir = TxtInstallPath.Text.Trim();
            if (string.IsNullOrWhiteSpace(targetDir))
            {
                ShowStatus("Укажите корректный путь установки.", isError: true);
                return;
            }

            SetBusyState(true);
            ShowStatus("Подготовка к установке...", isError: false);

            var autostartMode = RbTaskScheduler.IsChecked == true
                ? AutostartMode.TaskScheduler
                : RbRegistry.IsChecked == true
                    ? AutostartMode.Registry
                    : AutostartMode.None;

            bool createDesktopShortcut = ChkDesktopShortcut.IsChecked == true;
            bool launchAfter = ChkLaunchAfter.IsChecked == true;

            try
            {
                bool autostartOk = await Task.Run(() =>
                    PerformInstall(targetDir, autostartMode, createDesktopShortcut));

                string exePath = Path.Combine(targetDir, "HideTray.exe");
                if (launchAfter && File.Exists(exePath))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = exePath,
                        WorkingDirectory = targetDir,
                        UseShellExecute = true
                    });
                }

                _isCompleted = true;
                BtnInstall.Content = "Готово";
                BtnCancel.Visibility = Visibility.Collapsed;

                if (autostartOk)
                {
                    ShowStatus($"HideTray успешно установлен в:\n{targetDir}", isError: false, isSuccess: true);
                }
                else
                {
                    ShowStatus(
                        $"HideTray установлен в:\n{targetDir}\n\nВнимание: не удалось настроить выбранный способ автозапуска (возможно, отменён запрос UAC). Вы можете включить его в настройках программы.",
                        isError: true
                    );
                }
            }
            catch (Exception ex)
            {
                ShowStatus($"Ошибка установки: {ex.Message}", isError: true);
            }
            finally
            {
                SetBusyState(false);
            }
        }

        private async Task RunUninstallAsync()
        {
            SetBusyState(true);
            ShowStatus("Удаление HideTray...", isError: false);

            try
            {
                string? installDir = await Task.Run(PerformUninstall);

                _isCompleted = true;
                BtnInstall.Content = "Готово";
                BtnCancel.Visibility = Visibility.Collapsed;
                ShowStatus("HideTray успешно удалён с компьютера.", isError: false, isSuccess: true);

                if (!string.IsNullOrEmpty(installDir) && Directory.Exists(installDir))
                {
                    _pendingCleanupInstallDir = installDir;
                }
            }
            catch (Exception ex)
            {
                ShowStatus($"Ошибка удаления: {ex.Message}", isError: true);
            }
            finally
            {
                SetBusyState(false);
            }
        }

        private void SetBusyState(bool busy)
        {
            _isBusy = busy;
            BtnInstall.IsEnabled = !busy;
            BtnCancel.IsEnabled = !busy;
            BtnCloseTitle.IsEnabled = !busy;
        }

        private static bool PerformInstall(string targetDir, AutostartMode autostartMode, bool createDesktopShortcut)
        {
            StopRunningHideTrayGracefully();

            string fullTargetDir = Path.GetFullPath(targetDir)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;

            Directory.CreateDirectory(fullTargetDir);

            // Extract embedded payload.zip with normalized Zip Slip protection
            var assembly = Assembly.GetExecutingAssembly();
            string? resourceName = assembly.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("payload.zip", StringComparison.OrdinalIgnoreCase));

            if (string.IsNullOrEmpty(resourceName))
            {
                throw new InvalidOperationException("В установщике отсутствует встроенный архив payload.zip.");
            }

            using (var stream = assembly.GetManifestResourceStream(resourceName)!)
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;

                    string destPath = Path.GetFullPath(Path.Combine(fullTargetDir, entry.FullName));
                    if (!destPath.StartsWith(fullTargetDir, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException($"Небезопасный путь в архиве: {entry.FullName}");
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                    entry.ExtractToFile(destPath, overwrite: true);
                }
            }

            string exePath = Path.Combine(fullTargetDir, "HideTray.exe");

            // Copy setup executable as Uninstall.exe (if running as Setup.exe)
            string uninstallExePath = Path.Combine(fullTargetDir, "Uninstall.exe");
            string? currentSetupExe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(currentSetupExe) && File.Exists(currentSetupExe) &&
                !string.Equals(Path.GetFullPath(currentSetupExe), uninstallExePath, StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(currentSetupExe, uninstallExePath, overwrite: true);
            }

            // Configure autostart via shared AutostartService
            var autostartService = new AutostartService();
            bool autostartOk = autostartService.SetAutostartMode(autostartMode, exePath);

            // Create Start Menu shortcuts via COM IShellLinkW
            string startMenuDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                AppName
            );
            Directory.CreateDirectory(startMenuDir);
            CreateShortcut(Path.Combine(startMenuDir, "HideTray.lnk"), exePath, fullTargetDir, "", "HideTray — Менеджер значков трея");

            if (File.Exists(uninstallExePath))
            {
                CreateShortcut(Path.Combine(startMenuDir, "Удалить HideTray.lnk"), uninstallExePath, fullTargetDir, "--uninstall", "Удалить HideTray");
            }

            if (createDesktopShortcut)
            {
                string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                CreateShortcut(Path.Combine(desktopDir, "HideTray.lnk"), exePath, fullTargetDir, "", "HideTray — Менеджер значков трея");
            }

            // Register in Windows Apps & Features (HKCU Uninstall)
            RegisterUninstallEntry(fullTargetDir, exePath, uninstallExePath);

            return autostartOk;
        }

        private static string? PerformUninstall()
        {
            StopRunningHideTrayGracefully();

            var autostartService = new AutostartService();
            autostartService.SetAutostartMode(AutostartMode.None);

            // Remove shortcuts
            string startMenuDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                AppName
            );
            try
            {
                if (Directory.Exists(startMenuDir))
                {
                    Directory.Delete(startMenuDir, recursive: true);
                }
            }
            catch { }

            string desktopShortcut = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                "HideTray.lnk"
            );
            try
            {
                if (File.Exists(desktopShortcut)) File.Delete(desktopShortcut);
            }
            catch { }

            // Read InstallLocation before deleting registry key
            string? installLocation = null;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(UninstallRegPath, false);
                installLocation = key?.GetValue("InstallLocation") as string;
            }
            catch { }

            if (string.IsNullOrWhiteSpace(installLocation))
            {
                installLocation = AppContext.BaseDirectory;
            }

            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(UninstallRegPath, throwOnMissingSubKey: false);
            }
            catch { }

            if (!string.IsNullOrWhiteSpace(installLocation) && Directory.Exists(installLocation))
            {
                string fullInstallDir = Path.GetFullPath(installLocation)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;

                var assembly = Assembly.GetExecutingAssembly();
                string? resourceName = assembly.GetManifestResourceNames()
                    .FirstOrDefault(n => n.EndsWith("payload.zip", StringComparison.OrdinalIgnoreCase));

                if (!string.IsNullOrEmpty(resourceName))
                {
                    using var stream = assembly.GetManifestResourceStream(resourceName)!;
                    using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
                    foreach (var entry in archive.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name)) continue;
                        string destPath = Path.GetFullPath(Path.Combine(fullInstallDir, entry.FullName));
                        if (!destPath.StartsWith(fullInstallDir, StringComparison.OrdinalIgnoreCase)) continue;
                        try
                        {
                            if (File.Exists(destPath)) File.Delete(destPath);
                        }
                        catch { }
                    }
                }
            }

            return installLocation;
        }

        private static bool HasRunningHideTray()
        {
            var procs = Process.GetProcessesByName("HideTray");
            bool any = procs.Length > 0;
            foreach (var p in procs)
            {
                p.Dispose();
            }
            return any;
        }

        private static void StopRunningHideTrayGracefully()
        {
            if (!HasRunningHideTray()) return;

            try
            {
                using var shutdownEvent = EventWaitHandle.OpenExisting(ShutdownEventName);
                shutdownEvent.Set();
            }
            catch { }

            // Wait up to 3 seconds for graceful exit (which restores tray icons)
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 3000)
            {
                if (!HasRunningHideTray())
                    return;
                Thread.Sleep(150);
            }

            // Fallback: force kill any remaining instance
            foreach (var proc in Process.GetProcessesByName("HideTray"))
            {
                try
                {
                    proc.Kill();
                    proc.WaitForExit(2000);
                }
                catch { }
                finally
                {
                    proc.Dispose();
                }
            }
            Thread.Sleep(200);
        }

        private static void RegisterUninstallEntry(string installDir, string exePath, string uninstallExePath)
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(UninstallRegPath, true);
                if (key == null) return;

                string uninstallCmd = File.Exists(uninstallExePath)
                    ? $"\"{uninstallExePath}\" --uninstall"
                    : $"\"{exePath}\"";

                key.SetValue("DisplayName", "HideTray");
                key.SetValue("DisplayVersion", "1.1.0");
                key.SetValue("Publisher", "HideTray");
                key.SetValue("InstallLocation", installDir.TrimEnd(Path.DirectorySeparatorChar));
                key.SetValue("DisplayIcon", exePath);
                key.SetValue("UninstallString", uninstallCmd);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
            catch { }
        }

        private static void ScheduleSelfDirectoryCleanup(string installDir)
        {
            try
            {
                string fullDir = Path.GetFullPath(installDir);
                string? root = Path.GetPathRoot(fullDir);
                string trimmed = fullDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.IsNullOrWhiteSpace(trimmed) ||
                    string.Equals(fullDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        root?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                string uninstallExe = Path.Combine(trimmed, "Uninstall.exe");
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c ping 127.0.0.1 -n 3 >nul & del /f /q \"{uninstallExe}\" & rmdir \"{trimmed}\" 2>nul",
                    WorkingDirectory = Path.GetTempPath(),
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using var proc = Process.Start(psi);
            }
            catch { }
        }

        #region COM Shortcut Creation (IShellLinkW)

        [ComImport]
        [Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLink { }

        [ComImport]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        [Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, int fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
            void Resolve(IntPtr hwnd, int fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        private static void CreateShortcut(string shortcutPath, string targetPath, string workingDir, string arguments, string description)
        {
            var link = (IShellLinkW)new ShellLink();
            link.SetPath(targetPath);
            link.SetWorkingDirectory(workingDir);
            if (!string.IsNullOrEmpty(arguments))
            {
                link.SetArguments(arguments);
            }
            link.SetDescription(description);
            link.SetIconLocation(targetPath, 0);

            var file = (IPersistFile)link;
            file.Save(shortcutPath, false);
        }

        #endregion

        private void ShowStatus(string message, bool isError, bool isSuccess = false)
        {
            StatusBanner.Visibility = Visibility.Visible;
            TxtStatus.Text = message;

            if (isError)
            {
                StatusBanner.Background = (System.Windows.Media.Brush)FindResource("ThemeStatusRedBgBrush");
                StatusBanner.BorderBrush = (System.Windows.Media.Brush)FindResource("ThemeStatusRedBrush");
            }
            else if (isSuccess)
            {
                StatusBanner.Background = (System.Windows.Media.Brush)FindResource("ThemeStatusGreenBgBrush");
                StatusBanner.BorderBrush = (System.Windows.Media.Brush)FindResource("ThemeStatusGreenBrush");
            }
            else
            {
                StatusBanner.Background = (System.Windows.Media.Brush)FindResource("ThemeInnerPanelBackgroundBrush");
                StatusBanner.BorderBrush = (System.Windows.Media.Brush)FindResource("ThemeInnerPanelBorderBrush");
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            if (_isBusy) return;
            Close();
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (_isBusy)
            {
                e.Cancel = true;
                return;
            }

            if (_isUninstallMode && _isCompleted && !string.IsNullOrEmpty(_pendingCleanupInstallDir))
            {
                string dir = _pendingCleanupInstallDir;
                _pendingCleanupInstallDir = null;
                ScheduleSelfDirectoryCleanup(dir);
            }
        }
    }
}

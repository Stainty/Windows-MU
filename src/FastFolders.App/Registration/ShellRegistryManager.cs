using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FastFolders.App.Registration
{
    public static class ShellRegistryManager
    {
        [DllImport("shell32.dll")]
        static extern void SHChangeNotify(int wEventId, int uFlags, IntPtr dwItem1, IntPtr dwItem2);

        public static void RegisterShellIntegration()
        {
            try
            {
                string exePath = Environment.ProcessPath ?? "";
                if (string.IsNullOrEmpty(exePath)) return;

                using var classesKey = Registry.CurrentUser.OpenSubKey(@"Software\Classes", true);
                if (classesKey == null) return;

                // 1. .ffolder extension
                using (var extKey = classesKey.CreateSubKey(".ffolder"))
                {
                    extKey.SetValue("", "FastFolders.Container");
                    using var shellNewKey = extKey.CreateSubKey("ShellNew");
                    shellNewKey.SetValue("NullFile", "");
                    shellNewKey.SetValue("ItemName", "FastFolder");
                }

                // 2. FastFolders.Container ProgID
                using (var progIdKey = classesKey.CreateSubKey("FastFolders.Container"))
                {
                    progIdKey.SetValue("", "FastFolder");
                    progIdKey.SetValue("FriendlyTypeName", "FastFolder");
                    progIdKey.SetValue("NeverShowExt", "");

                    // DefaultIcon
                    string icoPath = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "FastFolders", "Cache", "Icons", "test_preview.ico");

                    using (var iconKey = progIdKey.CreateSubKey("DefaultIcon"))
                    {
                        if (File.Exists(icoPath))
                        {
                            iconKey.SetValue("", $"{icoPath},0");
                        }
                        else
                        {
                            iconKey.SetValue("", "shell32.dll,3");
                        }
                    }

                    // Shell commands
                    using var shellKey = progIdKey.CreateSubKey("shell");

                    // No-op open verb
                    using (var openCmd = shellKey.CreateSubKey(@"open\command"))
                    {
                        openCmd.SetValue("", $"\"{exePath}\" --noop \"%1\"");
                    }

                    // Manage verb (Управление содержимым)
                    using (var manageKey = shellKey.CreateSubKey("manage"))
                    {
                        manageKey.SetValue("", "Управление содержимым");
                        using var manageCmd = manageKey.CreateSubKey("command");
                        manageCmd.SetValue("", $"\"{exePath}\" --manage \"%1\"");
                    }

                    // Toggle style verb (Оформление)
                    using (var styleKey = shellKey.CreateSubKey("toggle_style"))
                    {
                        styleKey.SetValue("", "Оформление (переключить стиль)");
                        using var styleCmd = styleKey.CreateSubKey("command");
                        styleCmd.SetValue("", $"\"{exePath}\" --toggle-style \"%1\"");
                    }
                }

                // Reset Explorer ShellNew cache
                try
                {
                    using var explorerCache = Registry.CurrentUser.OpenSubKey(
                        @"Software\Microsoft\Windows\CurrentVersion\Explorer\Discardable\PostSetup\ShellNew", true);
                    explorerCache?.DeleteValue("Classes", false);
                }
                catch { }

                // Notify Explorer of association change
                SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero);
            }
            catch { }
        }
    }
}

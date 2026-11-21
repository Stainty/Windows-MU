using System;
using System.IO;
using System.Runtime.InteropServices;
using FastFolders.App.Icons;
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

                // 0. Ensure multi-resolution default icons exist
                string cacheDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "FastFolders", "Cache", "Icons");
                Directory.CreateDirectory(cacheDir);

                string customIcoPath = Path.Combine(cacheDir, "container_custom.ico");
                string windowsIcoPath = Path.Combine(cacheDir, "container_windows.ico");

                if (!File.Exists(customIcoPath))
                {
                    try
                    {
                        var bmp = IconComposer.CreateFourThumbnailsIcon(FastFolders.Core.Models.FolderStyle.Custom, null, 256);
                        IconComposer.SaveMultiResolutionIco(bmp, customIcoPath);
                    }
                    catch { }
                }

                if (!File.Exists(windowsIcoPath))
                {
                    try
                    {
                        var bmp = IconComposer.CreateFourThumbnailsIcon(FastFolders.Core.Models.FolderStyle.Windows, null, 256);
                        IconComposer.SaveMultiResolutionIco(bmp, windowsIcoPath);
                    }
                    catch { }
                }

                string icoPath = File.Exists(customIcoPath) ? customIcoPath : (File.Exists(windowsIcoPath) ? windowsIcoPath : Path.Combine(cacheDir, "test_preview.ico"));

                using var classesKey = Registry.CurrentUser.OpenSubKey(@"Software\Classes", true);
                if (classesKey == null) return;

                // 1. .ffolder extension
                using (var extKey = classesKey.CreateSubKey(".ffolder"))
                {
                    extKey.SetValue("", "FastFolders.Container");
                    using var shellNewKey = extKey.CreateSubKey("ShellNew");
                    shellNewKey.SetValue("NullFile", "");
                    shellNewKey.SetValue("ItemName", "FastFolder");

                    // Set DefaultIcon directly under .ffolder as well
                    if (File.Exists(icoPath))
                    {
                        using var extIconKey = extKey.CreateSubKey("DefaultIcon");
                        extIconKey.SetValue("", $"\"{icoPath}\"");
                    }
                }

                // 2. FastFolders.Container ProgID
                using (var progIdKey = classesKey.CreateSubKey("FastFolders.Container"))
                {
                    progIdKey.SetValue("", "FastFolder");
                    progIdKey.SetValue("FriendlyTypeName", "FastFolder");
                    progIdKey.SetValue("NeverShowExt", "");

                    // DefaultIcon (quoted .ico path without trailing ,0)
                    using (var iconKey = progIdKey.CreateSubKey("DefaultIcon"))
                    {
                        if (File.Exists(icoPath))
                        {
                            iconKey.SetValue("", $"\"{icoPath}\"");
                        }
                        else
                        {
                            iconKey.SetValue("", "shell32.dll,3");
                        }
                    }

                    // Ensure legacy Shellex\IconHandler is removed so it never blocks DefaultIcon
                    try
                    {
                        using var shellexKey = progIdKey.OpenSubKey("Shellex", true);
                        shellexKey?.DeleteSubKey("IconHandler", false);
                    }
                    catch { }

                    // Register DropHandler for drag-and-drop directly onto .ffolder icon
                    using (var dropKey = progIdKey.CreateSubKey(@"Shellex\DropHandler"))
                    {
                        dropKey.SetValue("", "{4F52B20A-685A-4FE4-BA05-4B4DB001FF01}");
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

                // 3. Clean up FileExts\.ffolder so WordPad or other legacy OpenWith associations don't override the icon
                try
                {
                    using var fileExtsKey = Registry.CurrentUser.OpenSubKey(
                        @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.ffolder", true);
                    if (fileExtsKey != null)
                    {
                        try { fileExtsKey.DeleteSubKeyTree("OpenWithList", false); } catch { }
                        try { fileExtsKey.DeleteSubKeyTree("UserChoice", false); } catch { }

                        using var progidsKey = fileExtsKey.CreateSubKey("OpenWithProgids");
                        progidsKey.SetValue("FastFolders.Container", new byte[0], RegistryValueKind.None);
                    }
                }
                catch { }

                // 4. Reset Explorer ShellNew cache
                try
                {
                    using var explorerCache = Registry.CurrentUser.OpenSubKey(
                        @"Software\Microsoft\Windows\CurrentVersion\Explorer\Discardable\PostSetup\ShellNew", true);
                    explorerCache?.DeleteValue("Classes", false);
                }
                catch { }

                // 5. Notify Explorer of association and icon changes
                SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0x0000 /* SHCNF_IDLIST */, IntPtr.Zero, IntPtr.Zero);
            }
            catch { }
        }
    }
}

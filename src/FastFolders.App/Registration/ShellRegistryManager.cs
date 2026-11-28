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

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr BeginUpdateResourceW(string pFileName, bool bDeleteExistingResources);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool UpdateResourceW(IntPtr hUpdate, IntPtr lpType, string lpName, ushort wLanguage, byte[] lpData, uint cbData);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool EndUpdateResourceW(IntPtr hUpdate, bool fDiscard);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr LoadLibraryExW(string lpLibFileName, IntPtr hFile, uint dwFlags);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr FindResourceW(IntPtr hModule, string lpName, IntPtr lpType);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool FreeLibrary(IntPtr hLibModule);

        public static void EnsureComHostClsidMapEmbedded(string dllPath)
        {
            try
            {
                if (!File.Exists(dllPath)) return;

                const uint LOAD_LIBRARY_AS_DATAFILE = 0x00000002;
                IntPtr hMod = LoadLibraryExW(dllPath, IntPtr.Zero, LOAD_LIBRARY_AS_DATAFILE);
                if (hMod != IntPtr.Zero)
                {
                    IntPtr hRes = FindResourceW(hMod, "CLSIDMAP", new IntPtr(10));
                    FreeLibrary(hMod);
                    if (hRes != IntPtr.Zero)
                    {
                        return;
                    }
                }

                string clsidJson = "{\"{4f52b20a-685a-4fe4-ba05-4b4db001ff01}\":{\"type\":\"FastFolders.ShellExt.FastFolderShellExt\",\"assembly\":\"FastFolders.ShellExt, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null\",\"progid\":\"FastFolders.ShellExt.FastFolderShellExt\"}}";
                byte[] bytes = System.Text.Encoding.UTF8.GetBytes(clsidJson);

                IntPtr hUpdate = BeginUpdateResourceW(dllPath, false);
                if (hUpdate != IntPtr.Zero)
                {
                    UpdateResourceW(hUpdate, new IntPtr(10), "CLSIDMAP", 1033, bytes, (uint)bytes.Length);
                    EndUpdateResourceW(hUpdate, false);
                }
            }
            catch { }
        }

        public static void RegisterShellIntegration()
        {
            try
            {
                string exePath = Environment.ProcessPath ?? "";
                if (string.IsNullOrEmpty(exePath)) return;

                // 0. Ensure multi-resolution default icons exist (clean and empty)
                string cacheDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "FastFolders", "Cache", "Icons");
                Directory.CreateDirectory(cacheDir);

                string customEmptyIcoPath = Path.Combine(cacheDir, "container_custom_empty.ico");
                string windowsEmptyIcoPath = Path.Combine(cacheDir, "container_windows_empty.ico");
                string customIcoPath = Path.Combine(cacheDir, "container_custom.ico");
                string windowsIcoPath = Path.Combine(cacheDir, "container_windows.ico");

                try
                {
                    var bmpCustom = IconComposer.CreateFourThumbnailsIcon(FastFolders.Core.Models.FolderStyle.Custom, null, 256);
                    IconComposer.SaveMultiResolutionIco(bmpCustom, customEmptyIcoPath);
                    IconComposer.SaveMultiResolutionIco(bmpCustom, customIcoPath);

                    var bmpWin = IconComposer.CreateFourThumbnailsIcon(FastFolders.Core.Models.FolderStyle.Windows, null, 256);
                    IconComposer.SaveMultiResolutionIco(bmpWin, windowsEmptyIcoPath);
                    IconComposer.SaveMultiResolutionIco(bmpWin, windowsIcoPath);
                }
                catch { }

                string icoPath = customEmptyIcoPath;

                // Locate and deploy COM DropHandler DLL
                string appDir = Path.GetDirectoryName(exePath) ?? "";
                string comHostPath = Path.Combine(appDir, "FastFolders.ShellExt.comhost.dll");
                string releaseDir = Path.GetFullPath(Path.Combine(appDir, @"..\..\..\..\prototype\FastFolders.ShellExt\bin\Release\net8.0-windows"));
                string debugDir = Path.GetFullPath(Path.Combine(appDir, @"..\..\..\..\prototype\FastFolders.ShellExt\bin\Debug\net8.0-windows"));
                string sourceDir = Directory.Exists(releaseDir) && File.Exists(Path.Combine(releaseDir, "FastFolders.ShellExt.dll")) ? releaseDir : debugDir;

                if (Directory.Exists(sourceDir) && File.Exists(Path.Combine(sourceDir, "FastFolders.ShellExt.dll")))
                {
                    try
                    {
                        File.Copy(Path.Combine(sourceDir, "FastFolders.ShellExt.comhost.dll"), Path.Combine(appDir, "FastFolders.ShellExt.comhost.dll"), true);
                        File.Copy(Path.Combine(sourceDir, "FastFolders.ShellExt.dll"), Path.Combine(appDir, "FastFolders.ShellExt.dll"), true);
                        File.Copy(Path.Combine(sourceDir, "FastFolders.ShellExt.runtimeconfig.json"), Path.Combine(appDir, "FastFolders.ShellExt.runtimeconfig.json"), true);
                    }
                    catch { }
                }

                if (!File.Exists(comHostPath))
                {
                    // If still not in appDir, point to build output
                    string releasePath = Path.GetFullPath(Path.Combine(appDir, @"..\..\..\..\prototype\FastFolders.ShellExt\bin\Release\net8.0-windows\FastFolders.ShellExt.comhost.dll"));
                    if (File.Exists(releasePath)) comHostPath = releasePath;
                }

                if (File.Exists(comHostPath))
                {
                    EnsureComHostClsidMapEmbedded(comHostPath);
                }

                using var classesKey = Registry.CurrentUser.OpenSubKey(@"Software\Classes", true);
                if (classesKey == null) return;

                const string dropHandlerClsid = "{4F52B20A-685A-4FE4-BA05-4B4DB001FF01}";
                const string dropHandlerInterfaceGuid = "{000214EE-0000-0000-C000-000000000046}";
                const string iconHandlerInterfaceGuid = "{000214FA-0000-0000-C000-000000000046}";
                const string thumbnailProviderGuid = "{E357FCCD-A995-4576-B01F-234630154E96}";

                // 1. Register COM CLSID & InprocServer32
                if (File.Exists(comHostPath))
                {
                    using var clsidKey = classesKey.CreateSubKey($@"CLSID\{dropHandlerClsid}");
                    clsidKey.SetValue("", "FastFolders Shell Extension");
                    clsidKey.SetValue("DisableProcessIsolation", 1, RegistryValueKind.DWord);
                    using var inprocKey = clsidKey.CreateSubKey("InprocServer32");
                    inprocKey.SetValue("", comHostPath);
                    inprocKey.SetValue("ThreadingModel", "Apartment");

                    try
                    {
                        using var approvedKey = Registry.CurrentUser.CreateSubKey(
                            @"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved");
                        approvedKey?.SetValue(dropHandlerClsid, "FastFolders Shell Extension");
                    }
                    catch { }

                    // Also register CLSID & Approved in HKLM when permissions allow,
                    // because Windows SHCoCreateInstance requires HKLM for IconHandler in some contexts
                    try
                    {
                        using var lmClassesKey = Registry.LocalMachine.OpenSubKey(@"Software\Classes", true);
                        if (lmClassesKey != null)
                        {
                            using var lmClsidKey = lmClassesKey.CreateSubKey($@"CLSID\{dropHandlerClsid}");
                            lmClsidKey.SetValue("", "FastFolders Shell Extension");
                            lmClsidKey.SetValue("DisableProcessIsolation", 1, RegistryValueKind.DWord);
                            using var lmInprocKey = lmClsidKey.CreateSubKey("InprocServer32");
                            lmInprocKey.SetValue("", comHostPath);
                            lmInprocKey.SetValue("ThreadingModel", "Apartment");
                        }

                        using var lmApprovedKey = Registry.LocalMachine.CreateSubKey(
                            @"Software\Microsoft\Windows\CurrentVersion\Shell Extensions\Approved");
                        lmApprovedKey?.SetValue(dropHandlerClsid, "FastFolders Shell Extension");
                    }
                    catch { }
                }

                // 2. .ffolder extension
                using (var extKey = classesKey.CreateSubKey(".ffolder"))
                {
                    extKey.SetValue("", "FastFolders.Container");
                    extKey.SetValue("Treatment", 0, RegistryValueKind.DWord);
                    extKey.SetValue("TypeOverlay", "");
                    using var shellNewKey = extKey.CreateSubKey("ShellNew");
                    shellNewKey.SetValue("NullFile", "");
                    shellNewKey.SetValue("ItemName", "FastFolder");

                    // Set DefaultIcon directly under .ffolder as well
                    if (File.Exists(icoPath))
                    {
                        using var extIconKey = extKey.CreateSubKey("DefaultIcon");
                        extIconKey.SetValue("", $"\"{icoPath}\"");
                    }

                    // Register DropHandler directly under .ffolder
                    using (var extDropKey = extKey.CreateSubKey(@"Shellex\DropHandler"))
                    {
                        extDropKey.SetValue("", dropHandlerClsid);
                    }
                    using (var extDropGuidKey = extKey.CreateSubKey($@"Shellex\{dropHandlerInterfaceGuid}"))
                    {
                        extDropGuidKey.SetValue("", dropHandlerClsid);
                    }

                    // Register IconHandler under .ffolder
                    using (var extIconHandlerKey = extKey.CreateSubKey(@"Shellex\IconHandler"))
                    {
                        extIconHandlerKey.SetValue("", dropHandlerClsid);
                    }
                    using (var extIconHandlerGuidKey = extKey.CreateSubKey($@"Shellex\{iconHandlerInterfaceGuid}"))
                    {
                        extIconHandlerGuidKey.SetValue("", dropHandlerClsid);
                    }
                    using (var extThumbKey = extKey.CreateSubKey($@"Shellex\{thumbnailProviderGuid}"))
                    {
                        extThumbKey.SetValue("", dropHandlerClsid);
                    }
                }

                // 3. FastFolders.Container ProgID
                using (var progIdKey = classesKey.CreateSubKey("FastFolders.Container"))
                {
                    progIdKey.SetValue("", "FastFolder");
                    progIdKey.SetValue("FriendlyTypeName", "FastFolder");
                    progIdKey.SetValue("NeverShowExt", "");
                    progIdKey.SetValue("Treatment", 0, RegistryValueKind.DWord);
                    progIdKey.SetValue("TypeOverlay", "");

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

                    // Register IconHandler for dynamic 4-thumbnails per folder
                    using (var iconHandlerKey = progIdKey.CreateSubKey(@"Shellex\IconHandler"))
                    {
                        iconHandlerKey.SetValue("", dropHandlerClsid);
                    }
                    using (var iconHandlerGuidKey = progIdKey.CreateSubKey($@"Shellex\{iconHandlerInterfaceGuid}"))
                    {
                        iconHandlerGuidKey.SetValue("", dropHandlerClsid);
                    }
                    using (var thumbKey = progIdKey.CreateSubKey($@"Shellex\{thumbnailProviderGuid}"))
                    {
                        thumbKey.SetValue("", dropHandlerClsid);
                    }

                    // Register DropHandler for drag-and-drop directly onto .ffolder icon
                    using (var dropKey = progIdKey.CreateSubKey(@"Shellex\DropHandler"))
                    {
                        dropKey.SetValue("", dropHandlerClsid);
                    }
                    using (var dropGuidKey = progIdKey.CreateSubKey($@"Shellex\{dropHandlerInterfaceGuid}"))
                    {
                        dropGuidKey.SetValue("", dropHandlerClsid);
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

                    // Settings verb (Настройки FastFolders)
                    using (var settingsKey = shellKey.CreateSubKey("settings"))
                    {
                        settingsKey.SetValue("", "Настройки FastFolders");
                        using var settingsCmd = settingsKey.CreateSubKey("command");
                        settingsCmd.SetValue("", $"\"{exePath}\" --settings");
                    }
                }

                // 4. SystemFileAssociations\.ffolder
                try
                {
                    using (var sfaRoot = classesKey.CreateSubKey(@"SystemFileAssociations\.ffolder"))
                    {
                        sfaRoot.SetValue("Treatment", 0, RegistryValueKind.DWord);
                        sfaRoot.SetValue("TypeOverlay", "");
                    }
                    using (var sfaKey = classesKey.CreateSubKey(@"SystemFileAssociations\.ffolder\shellex\DropHandler"))
                    {
                        sfaKey.SetValue("", dropHandlerClsid);
                    }
                    using (var sfaGuidKey = classesKey.CreateSubKey($@"SystemFileAssociations\.ffolder\shellex\{dropHandlerInterfaceGuid}"))
                    {
                        sfaGuidKey.SetValue("", dropHandlerClsid);
                    }
                }
                catch { }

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

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

[assembly: ComVisible(true)]

namespace FastFolders.ShellExt
{
    [ComVisible(true)]
    [Guid("4F52B20A-685A-4FE4-BA05-4B4DB001FF01")]
    public class FastFolderShellExt : IPersistFile, IExtractIconW, IDropTarget
    {
        private string? _filePath;
        private static readonly string LogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FastFolders", "Logs", "shellext.log");

        private static void Log(string message)
        {
            try
            {
                string dir = Path.GetDirectoryName(LogPath)!;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [PID {Environment.ProcessId}] {message}\r\n");
            }
            catch { }
        }

        public FastFolderShellExt()
        {
            Log("Constructor called");
        }

        #region IPersistFile
        public void GetClassID(out Guid pClassID)
        {
            pClassID = typeof(FastFolderShellExt).GUID;
        }

        public int IsDirty() => 1; // S_FALSE

        public void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, int dwMode)
        {
            _filePath = pszFileName;
            Log($"IPersistFile.Load: '{pszFileName}', mode: 0x{dwMode:X}");
        }

        public void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember) { }
        public void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName) { }

        public void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName)
        {
            ppszFileName = _filePath ?? "";
        }
        #endregion

        #region IExtractIconW
        const uint GIL_DONTCACHE = 0x0010;
        const uint GIL_PERINSTANCE = 0x0001;

        public int GetIconLocation(
            uint uFlags,
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconFile,
            int cchMax,
            out int piIndex,
            out uint pwFlags)
        {
            Log($"IExtractIconW.GetIconLocation: flags=0x{uFlags:X}, file='{_filePath}'");

            // Check if there is a generated icon in cache for this container
            string cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FastFolders", "Cache", "Icons");

            string defaultIcon = Path.Combine(cacheDir, "test_preview.ico");
            if (File.Exists(defaultIcon))
            {
                pszIconFile.Clear();
                pszIconFile.Append(defaultIcon);
                piIndex = 0;
                pwFlags = GIL_PERINSTANCE | GIL_DONTCACHE;
                Log($"   Returning custom icon: {defaultIcon}");
                return 0; // S_OK
            }

            // Fallback: use shell32.dll, index 3 (folder)
            pszIconFile.Clear();
            pszIconFile.Append("shell32.dll");
            piIndex = 3;
            pwFlags = GIL_PERINSTANCE;
            return 0; // S_OK
        }

        public int Extract(
            [MarshalAs(UnmanagedType.LPWStr)] string pszFile,
            uint nIconIndex,
            out IntPtr phiconLarge,
            out IntPtr phiconSmall,
            uint nIconSize)
        {
            phiconLarge = IntPtr.Zero;
            phiconSmall = IntPtr.Zero;
            Log($"IExtractIconW.Extract: file='{pszFile}', index={nIconIndex} -> S_FALSE (let shell load)");
            return 1; // S_FALSE -> shell loads from pszIconFile & piIndex
        }
        #endregion

        #region IDropTarget
        public int DragEnter(IntPtr pDataObj, uint grfKeyState, POINTL pt, ref uint pdwEffect)
        {
            Log($"IDropTarget.DragEnter at ({pt.x}, {pt.y}), keys=0x{grfKeyState:X}, file='{_filePath}'");
            pdwEffect = 1; // DROPEFFECT_COPY
            return 0; // S_OK
        }

        public int DragOver(uint grfKeyState, POINTL pt, ref uint pdwEffect)
        {
            pdwEffect = 1; // DROPEFFECT_COPY
            return 0; // S_OK
        }

        public int DragLeave()
        {
            Log("IDropTarget.DragLeave");
            return 0; // S_OK
        }

        public int Drop(IntPtr pDataObj, uint grfKeyState, POINTL pt, ref uint pdwEffect)
        {
            Log($"IDropTarget.Drop at ({pt.x}, {pt.y}), keys=0x{grfKeyState:X}, file='{_filePath}'");
            pdwEffect = 1; // DROPEFFECT_COPY
            return 0; // S_OK
        }
        #endregion
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINTL
    {
        public int x;
        public int y;
    }

    [ComImport]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig]
        int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, int dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }

    [ComImport]
    [Guid("000214eb-0000-0000-c000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IExtractIconW
    {
        [PreserveSig]
        int GetIconLocation(
            uint uFlags,
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconFile,
            int cchMax,
            out int piIndex,
            out uint pwFlags);

        [PreserveSig]
        int Extract(
            [MarshalAs(UnmanagedType.LPWStr)] string pszFile,
            uint nIconIndex,
            out IntPtr phiconLarge,
            out IntPtr phiconSmall,
            uint nIconSize);
    }

    [ComImport]
    [Guid("00000122-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IDropTarget
    {
        [PreserveSig]
        int DragEnter(IntPtr pDataObj, uint grfKeyState, POINTL pt, ref uint pdwEffect);
        [PreserveSig]
        int DragOver(uint grfKeyState, POINTL pt, ref uint pdwEffect);
        [PreserveSig]
        int DragLeave();
        [PreserveSig]
        int Drop(IntPtr pDataObj, uint grfKeyState, POINTL pt, ref uint pdwEffect);
    }
}

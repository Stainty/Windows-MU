using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace FastFolders.ShellExt
{
    [ComVisible(true)]
    [Guid("4F52B20A-685A-4FE4-BA05-4B4DB001FF01")]
    public class FastFolderShellExt : IInitializeWithFile, IInitializeWithItem, IPersistFile, IExtractIconW, IDropTarget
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

        #region IInitializeWithFile
        public void Initialize([MarshalAs(UnmanagedType.LPWStr)] string pszFilePath, uint grfMode)
        {
            _filePath = pszFilePath;
            Log($"IInitializeWithFile.Initialize: '{pszFilePath}', mode: 0x{grfMode:X}");
        }
        #endregion

        #region IInitializeWithItem
        public void Initialize(IShellItem psi, uint grfMode)
        {
            try
            {
                if (psi != null)
                {
                    const uint SIGDN_FILESYSPATH = 0x80058000;
                    int hr = psi.GetDisplayName(SIGDN_FILESYSPATH, out string path);
                    if (hr == 0 && !string.IsNullOrEmpty(path))
                    {
                        _filePath = path;
                        Log($"IInitializeWithItem.Initialize: '{_filePath}', mode: 0x{grfMode:X}");
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"IInitializeWithItem.Initialize error: {ex.Message}");
            }
            Log($"IInitializeWithItem.Initialize completed (path not resolved), mode: 0x{grfMode:X}");
        }
        #endregion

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

            string cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FastFolders", "Cache", "Icons");

            string fallbackIcon = Path.Combine(cacheDir, "container_custom_empty.ico");
            if (!File.Exists(fallbackIcon))
            {
                fallbackIcon = Path.Combine(cacheDir, "container_custom.ico");
            }

            string? folderId = null;
            if (!string.IsNullOrEmpty(_filePath) && File.Exists(_filePath))
            {
                try
                {
                    string text = File.ReadAllText(_filePath);
                    int idx = text.IndexOf("\"folderId\"", StringComparison.OrdinalIgnoreCase);
                    if (idx >= 0)
                    {
                        int colon = text.IndexOf(':', idx);
                        if (colon >= 0)
                        {
                            int q1 = text.IndexOf('"', colon);
                            if (q1 >= 0)
                            {
                                int q2 = text.IndexOf('"', q1 + 1);
                                if (q2 > q1)
                                {
                                    folderId = text.Substring(q1 + 1, q2 - q1 - 1).Trim();
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log($"GetIconLocation read error for '{_filePath}': {ex.Message}");
                }
            }

            if (!string.IsNullOrEmpty(folderId))
            {
                string folderIcon = Path.Combine(cacheDir, $"{folderId}.ico");
                if (File.Exists(folderIcon))
                {
                    pszIconFile.Clear();
                    pszIconFile.Append(folderIcon);
                    piIndex = 0;
                    pwFlags = GIL_PERINSTANCE | GIL_DONTCACHE;
                    Log($"   Returning folder icon: '{folderIcon}'");
                    return 0; // S_OK
                }
            }

            if (File.Exists(fallbackIcon))
            {
                pszIconFile.Clear();
                pszIconFile.Append(fallbackIcon);
                piIndex = 0;
                pwFlags = GIL_PERINSTANCE | GIL_DONTCACHE;
                Log($"   Returning fallback empty icon: '{fallbackIcon}'");
                return 0; // S_OK
            }

            // Fallback: use shell32.dll, index 3 (folder)
            pszIconFile.Clear();
            pszIconFile.Append("shell32.dll");
            piIndex = 3;
            pwFlags = GIL_PERINSTANCE;
            Log($"   Returning shell32.dll fallback");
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
        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        static extern int DragQueryFile(IntPtr hDrop, int iFile, [Out, MarshalAs(UnmanagedType.LPTStr)] StringBuilder? lpszFile, int cch);

        [DllImport("ole32.dll")]
        static extern void ReleaseStgMedium(ref STGMEDIUM pmedium);

        private const uint MK_CONTROL = 0x0008;

        public int DragEnter(IntPtr pDataObj, uint grfKeyState, POINTL pt, ref uint pdwEffect)
        {
            Log($"IDropTarget.DragEnter at ({pt.x}, {pt.y}), keys=0x{grfKeyState:X}, file='{_filePath}'");
            bool isCopy = (grfKeyState & MK_CONTROL) != 0;
            pdwEffect = isCopy ? 1u /* DROPEFFECT_COPY */ : 2u /* DROPEFFECT_MOVE */;
            return 0; // S_OK
        }

        public int DragOver(uint grfKeyState, POINTL pt, ref uint pdwEffect)
        {
            bool isCopy = (grfKeyState & MK_CONTROL) != 0;
            pdwEffect = isCopy ? 1u /* DROPEFFECT_COPY */ : 2u /* DROPEFFECT_MOVE */;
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
            bool isCopy = (grfKeyState & MK_CONTROL) != 0;
            pdwEffect = isCopy ? 1u /* DROPEFFECT_COPY */ : 2u /* DROPEFFECT_MOVE */;

            if (pDataObj != IntPtr.Zero && !string.IsNullOrEmpty(_filePath))
            {
                try
                {
                    var dataObject = Marshal.GetObjectForIUnknown(pDataObj) as IDataObject;
                    if (dataObject != null)
                    {
                        var fetc = new FORMATETC
                        {
                            cfFormat = 15, // CF_HDROP
                            ptd = IntPtr.Zero,
                            dwAspect = 1, // DVASPECT_CONTENT
                            lindex = -1,
                            tymed = 1 // TYMED_HGLOBAL
                        };

                        int hr = dataObject.GetData(ref fetc, out var medium);
                        if (hr == 0 && medium.unionmember != IntPtr.Zero)
                        {
                            int count = DragQueryFile(medium.unionmember, -1, null, 0);
                            var droppedFiles = new System.Collections.Generic.List<string>();
                            var sb = new StringBuilder(260);

                            for (int i = 0; i < count; i++)
                            {
                                sb.Clear();
                                DragQueryFile(medium.unionmember, i, sb, sb.Capacity);
                                string f = sb.ToString();
                                if (!string.IsNullOrEmpty(f)) droppedFiles.Add(f);
                            }

                            ReleaseStgMedium(ref medium);

                            Log($"IDropTarget.Drop: extracted {droppedFiles.Count} files for container '{_filePath}'");

                            if (droppedFiles.Count > 0)
                            {
                                SendImportIpc(_filePath, droppedFiles);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log($"IDropTarget.Drop error: {ex.Message}");
                }
            }

            return 0; // S_OK
        }

        private static void SendImportIpc(string containerPath, System.Collections.Generic.List<string> files)
        {
            try
            {
                string pipeName = $"FastFolders_Pipe_{Environment.UserName}";
                using var client = new System.IO.Pipes.NamedPipeClientStream(".", pipeName, System.IO.Pipes.PipeDirection.Out);
                client.Connect(2000);

                using var writer = new StreamWriter(client) { AutoFlush = true };
                string payload = $"{containerPath}|{string.Join("|", files)}";
                string json = $"{{\"Command\":\"IMPORT\",\"Payload\":{System.Text.Json.JsonSerializer.Serialize(payload)}}}";
                writer.WriteLine(json);
                client.WaitForPipeDrain();
                Log($"[IPC] Sent IMPORT command successfully ({files.Count} files)");
            }
            catch (Exception ex)
            {
                Log($"[IPC] SendImportIpc error: {ex.Message}");
            }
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

    [ComImport]
    [Guid("b7a8b2dd-0405-11d0-9a40-00a0c90ab50f")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IInitializeWithFile
    {
        void Initialize([MarshalAs(UnmanagedType.LPWStr)] string pszFilePath, uint grfMode);
    }

    [ComImport]
    [Guid("7f738859-fc2d-487c-9a56-92e111eab143")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IInitializeWithItem
    {
        void Initialize(IShellItem psi, uint grfMode);
    }

    [ComImport]
    [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItem
    {
        [PreserveSig]
        int BindToHandler(IntPtr pbc, [In] ref Guid bhid, [In] ref Guid riid, out IntPtr ppv);
        [PreserveSig]
        int GetParent(out IShellItem ppsi);
        [PreserveSig]
        int GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
        [PreserveSig]
        int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        [PreserveSig]
        int Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FORMATETC
    {
        public short cfFormat;
        public IntPtr ptd;
        public int dwAspect;
        public int lindex;
        public int tymed;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct STGMEDIUM
    {
        public int tymed;
        public IntPtr unionmember;
        public IntPtr pUnkForRelease;
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("0000010e-0000-0000-C000-000000000046")]
    public interface IDataObject
    {
        [PreserveSig]
        int GetData(ref FORMATETC pformatetcIn, out STGMEDIUM pmedium);
        [PreserveSig]
        int GetDataHere(ref FORMATETC pformatetc, ref STGMEDIUM pmedium);
        [PreserveSig]
        int QueryGetData(ref FORMATETC pformatetc);
        [PreserveSig]
        int GetCanonicalFormatEtc(ref FORMATETC pformatectIn, out FORMATETC pformatetcOut);
        [PreserveSig]
        int SetData(ref FORMATETC pformatetc, ref STGMEDIUM pmedium, [MarshalAs(UnmanagedType.Bool)] bool fRelease);
        [PreserveSig]
        int EnumFormatEtc(int dwDirection, out IntPtr ppenumFormatEtc);
        [PreserveSig]
        int DAdvise(ref FORMATETC pformatetc, int advf, IntPtr pAdvSink, out int pdwConnection);
        [PreserveSig]
        int DUnadvise(int dwConnection);
        [PreserveSig]
        int EnumDAdvise(out IntPtr ppenumAdvise);
    }
}

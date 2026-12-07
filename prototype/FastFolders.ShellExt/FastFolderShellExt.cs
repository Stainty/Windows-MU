using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace FastFolders.ShellExt
{
    [ComVisible(true)]
    [Guid("4F52B20A-685A-4FE4-BA05-4B4DB001FF01")]
    public class FastFolderShellExt : IInitializeWithFile, IInitializeWithItem, IInitializeWithStream, IPersistFile, IExtractIconW, IThumbnailProvider, IDropTarget
    {
        private string? _filePath;
        private string? _folderId;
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

        #region IInitializeWithStream
        public void Initialize(System.Runtime.InteropServices.ComTypes.IStream pstream, uint grfMode)
        {
            try
            {
                if (pstream != null)
                {
                    byte[] buffer = new byte[4096];
                    IntPtr pcbRead = Marshal.AllocHGlobal(sizeof(int));
                    try
                    {
                        pstream.Read(buffer, buffer.Length, pcbRead);
                        int bytesRead = Marshal.ReadInt32(pcbRead);
                        if (bytesRead > 0)
                        {
                            string text = Encoding.UTF8.GetString(buffer, 0, bytesRead);
                            _folderId = ParseFolderId(text);
                            Log($"IInitializeWithStream.Initialize: read {bytesRead} bytes, folderId='{_folderId}'");
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(pcbRead);
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"IInitializeWithStream.Initialize error: {ex.Message}");
            }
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

        private static string? ParseFolderId(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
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
                            string candidate = text.Substring(q1 + 1, q2 - q1 - 1).Trim();
                            return Guid.TryParse(candidate, out _) ? candidate : null;
                        }
                    }
                }
            }
            return null;
        }

        private string ResolveIconPath()
        {
            string cacheDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FastFolders", "Cache", "Icons");

            string fallbackIcon = Path.Combine(cacheDir, "container_custom_empty.ico");
            if (!File.Exists(fallbackIcon))
            {
                fallbackIcon = Path.Combine(cacheDir, "container_custom.ico");
            }

            string? folderId = _folderId;
            if (string.IsNullOrEmpty(folderId) && !string.IsNullOrEmpty(_filePath) && File.Exists(_filePath))
            {
                try
                {
                    folderId = ParseFolderId(File.ReadAllText(_filePath));
                }
                catch (Exception ex)
                {
                    Log($"ResolveIconPath read error for '{_filePath}': {ex.Message}");
                }
            }

            if (!string.IsNullOrEmpty(folderId))
            {
                string folderIcon = Path.Combine(cacheDir, $"{folderId}.ico");
                if (File.Exists(folderIcon))
                {
                    return folderIcon;
                }
            }

            return fallbackIcon;
        }

        public int GetIconLocation(
            uint uFlags,
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconFile,
            int cchMax,
            out int piIndex,
            out uint pwFlags)
        {
            Log($"IExtractIconW.GetIconLocation: flags=0x{uFlags:X}, file='{_filePath}'");

            string iconPath = ResolveIconPath();
            if (File.Exists(iconPath) && iconPath.Length < cchMax)
            {
                pszIconFile.Clear();
                pszIconFile.Append(iconPath);
                piIndex = 0;
                pwFlags = GIL_PERINSTANCE;
                Log($"   Returning icon: '{iconPath}'");
                return 0; // S_OK
            }

            // Fallback: use shell32.dll, index 3 (folder)
            pszIconFile.Clear();
            if ("shell32.dll".Length < cchMax)
            {
                pszIconFile.Append("shell32.dll");
            }
            piIndex = 3;
            pwFlags = GIL_PERINSTANCE;
            Log($"   Returning shell32.dll fallback");
            return 0; // S_OK
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadImageW(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);

        public int Extract(
            [MarshalAs(UnmanagedType.LPWStr)] string pszFile,
            uint nIconIndex,
            out IntPtr phiconLarge,
            out IntPtr phiconSmall,
            uint nIconSize)
        {
            phiconLarge = IntPtr.Zero;
            phiconSmall = IntPtr.Zero;

            if (!string.IsNullOrEmpty(pszFile) && pszFile.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) && File.Exists(pszFile))
            {
                int largeSize = (int)(nIconSize & 0xFFFF);
                int smallSize = (int)((nIconSize >> 16) & 0xFFFF);
                if (largeSize <= 0) largeSize = 48;
                if (smallSize <= 0) smallSize = 16;

                const uint IMAGE_ICON = 1;
                const uint LR_LOADFROMFILE = 0x0010;

                phiconLarge = LoadImageW(IntPtr.Zero, pszFile, IMAGE_ICON, largeSize, largeSize, LR_LOADFROMFILE);
                phiconSmall = LoadImageW(IntPtr.Zero, pszFile, IMAGE_ICON, smallSize, smallSize, LR_LOADFROMFILE);

                if (phiconLarge != IntPtr.Zero || phiconSmall != IntPtr.Zero)
                {
                    Log($"IExtractIconW.Extract: loaded '{pszFile}' ({largeSize}px / {smallSize}px) -> S_OK");
                    return 0; // S_OK
                }
            }

            Log($"IExtractIconW.Extract: file='{pszFile}', index={nIconIndex} -> S_FALSE (let shell load)");
            return 1; // S_FALSE -> shell loads from pszIconFile & piIndex
        }
        #endregion

        #region IThumbnailProvider
        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyWidth, uint istepIfAniCur, IntPtr hbrFlickerFreeDraw, uint diFlags);

        [DllImport("user32.dll")]
        static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll")]
        static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        public int GetThumbnail(uint cx, out IntPtr phbmp, out uint pdwAlpha)
        {
            phbmp = IntPtr.Zero;
            pdwAlpha = 2; // WTSAT_ARGB

            try
            {
                string iconPath = ResolveIconPath();
                if (string.IsNullOrEmpty(iconPath) || !File.Exists(iconPath))
                {
                    return unchecked((int)0x80004005); // E_FAIL
                }

                int size = (int)cx;
                if (size <= 0) size = 48;

                const uint IMAGE_ICON = 1;
                const uint LR_LOADFROMFILE = 0x0010;
                IntPtr hIcon = LoadImageW(IntPtr.Zero, iconPath, IMAGE_ICON, size, size, LR_LOADFROMFILE);
                if (hIcon == IntPtr.Zero)
                {
                    return unchecked((int)0x80004005);
                }

                var bmi = new BITMAPINFO();
                bmi.bmiHeader.biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>();
                bmi.bmiHeader.biWidth = size;
                bmi.bmiHeader.biHeight = -size; // top-down DIB
                bmi.bmiHeader.biPlanes = 1;
                bmi.bmiHeader.biBitCount = 32;
                bmi.bmiHeader.biCompression = 0; // BI_RGB

                IntPtr hdcScreen = GetDC(IntPtr.Zero);
                IntPtr hBmp = CreateDIBSection(hdcScreen, ref bmi, 0, out _, IntPtr.Zero, 0);
                if (hBmp != IntPtr.Zero)
                {
                    IntPtr hdcMem = CreateCompatibleDC(hdcScreen);
                    IntPtr hOld = SelectObject(hdcMem, hBmp);
                    DrawIconEx(hdcMem, 0, 0, hIcon, size, size, 0, IntPtr.Zero, 0x0003 /* DI_NORMAL */);
                    SelectObject(hdcMem, hOld);
                    DeleteDC(hdcMem);
                    phbmp = hBmp;
                }

                ReleaseDC(IntPtr.Zero, hdcScreen);
                DestroyIcon(hIcon);

                if (phbmp != IntPtr.Zero)
                {
                    Log($"IThumbnailProvider.GetThumbnail({size}px): returned '{iconPath}' -> S_OK");
                    return 0; // S_OK
                }
            }
            catch (Exception ex)
            {
                Log($"IThumbnailProvider.GetThumbnail error: {ex.Message}");
            }

            return unchecked((int)0x80004005);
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

                            for (int i = 0; i < count; i++)
                            {
                                int len = DragQueryFile(medium.unionmember, i, null, 0);
                                if (len <= 0) continue;
                                var sb = new StringBuilder(len + 1);
                                DragQueryFile(medium.unionmember, i, sb, sb.Capacity);
                                string f = sb.ToString();
                                if (!string.IsNullOrEmpty(f)) droppedFiles.Add(f);
                            }

                            ReleaseStgMedium(ref medium);

                            Log($"IDropTarget.Drop: extracted {droppedFiles.Count} files for container '{_filePath}', isCopy={isCopy}");

                            if (droppedFiles.Count > 0)
                            {
                                SendImportIpc(_filePath, droppedFiles, isCopy);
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

        private static void SendImportIpc(string containerPath, System.Collections.Generic.List<string> files, bool copyOnly)
        {
            try
            {
                string pipeName = $"FastFolders_Pipe_{Environment.UserName}";
                using var client = new System.IO.Pipes.NamedPipeClientStream(".", pipeName, System.IO.Pipes.PipeDirection.Out);
                client.Connect(2000);

                using var writer = new StreamWriter(client) { AutoFlush = true };
                var payloadObj = new
                {
                    ContainerPath = containerPath,
                    Files = files,
                    CopyOnly = copyOnly
                };
                string payloadJson = System.Text.Json.JsonSerializer.Serialize(payloadObj);
                string json = System.Text.Json.JsonSerializer.Serialize(new
                {
                    Command = "IMPORT",
                    Payload = payloadJson
                });
                writer.WriteLine(json);
                client.WaitForPipeDrain();
                Log($"[IPC] Sent IMPORT command successfully ({files.Count} files, copyOnly={copyOnly})");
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
    [Guid("000214fa-0000-0000-c000-000000000046")]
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
    [Guid("b824b49d-22ac-4161-ac8a-9916e8fa3a4f")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IInitializeWithStream
    {
        void Initialize(System.Runtime.InteropServices.ComTypes.IStream pstream, uint grfMode);
    }

    [ComImport]
    [Guid("e357fccd-a995-4576-b01f-234630154e96")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IThumbnailProvider
    {
        [PreserveSig]
        int GetThumbnail(uint cx, out IntPtr phbmp, out uint pdwAlpha);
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
    [Guid("b7d14566-0509-4cce-a71f-0a554233bd9b")]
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

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace FastFolders.Core.Desktop
{
    public struct DesktopItemInfo
    {
        public string Name;
        public string FullPath;
        public int ScreenLeft;
        public int ScreenTop;
        public int ScreenRight;
        public int ScreenBottom;

        public int Width => ScreenRight - ScreenLeft;
        public int Height => ScreenBottom - ScreenTop;

        public bool Contains(int screenX, int screenY)
        {
            return screenX >= ScreenLeft && screenX <= ScreenRight &&
                   screenY >= ScreenTop && screenY <= ScreenBottom;
        }
    }

    public static class DesktopHelper
    {
        [DllImport("user32.dll", SetLastError = true)]
        static extern IntPtr OpenDesktop(string lpszDesktop, uint dwFlags, bool fInherit, uint dwDesiredAccess);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool SetThreadDesktop(IntPtr hDesktop);

        [DllImport("user32.dll")]
        static extern bool CloseDesktop(IntPtr hDesktop);

        [DllImport("user32.dll", SetLastError = true)]
        static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
        delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr VirtualAllocEx(IntPtr hProcess, IntPtr lpAddress, uint dwSize, uint flAllocationType, uint flProtect);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool VirtualFreeEx(IntPtr hProcess, IntPtr lpAddress, uint dwSize, uint dwFreeType);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool WriteProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, int nSize, out IntPtr lpNumberOfBytesWritten);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, [Out] byte[] lpBuffer, int dwSize, out IntPtr lpNumberOfBytesRead);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr hObject);

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll")]
        static extern bool ScreenToClient(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll")]
        static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        static extern IntPtr GetParent(IntPtr hWnd);

        [DllImport("user32.dll")]
        static extern bool IsChild(IntPtr hWndParent, IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, bool bErase);

        [DllImport("user32.dll")]
        static extern bool InvalidateRect(IntPtr hWnd, ref RECT lpRect, bool bErase);

        [DllImport("user32.dll")]
        public static extern bool UpdateWindow(IntPtr hWnd);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr CreateThread(IntPtr lpThreadAttributes, uint dwStackSize, ThreadStartProc lpStartAddress, IntPtr lpParameter, uint dwCreationFlags, out uint lpThreadId);
        delegate uint ThreadStartProc(IntPtr lpParameter);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        [StructLayout(LayoutKind.Sequential)]
        struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct RECT
        {
            public int left;
            public int top;
            public int right;
            public int bottom;
        }

        const uint DESKTOP_READOBJECTS = 0x0001;
        const uint DESKTOP_ENUMERATE = 0x0040;
        const uint DESKTOP_WRITEOBJECTS = 0x0080;

        const uint PROCESS_VM_OPERATION = 0x0008;
        const uint PROCESS_VM_READ = 0x0010;
        const uint PROCESS_VM_WRITE = 0x0020;
        const uint PROCESS_QUERY_INFORMATION = 0x0400;

        const uint MEM_COMMIT = 0x1000;
        const uint MEM_RELEASE = 0x8000;
        const uint PAGE_READWRITE = 0x04;

        const uint LVM_GETITEMCOUNT = 0x1000 + 4;
        const uint LVM_GETITEMTEXTW = 0x1000 + 115;
        const uint LVM_GETITEMRECT = 0x1000 + 14;

        const int LVIR_BOUNDS = 0;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct LVITEMW
        {
            public uint mask;
            public int iItem;
            public int iSubItem;
            public uint state;
            public uint stateMask;
            public IntPtr pszText;
            public int cchTextMax;
            public int iImage;
            public IntPtr lParam;
            public int iIndent;
            public int iGroupId;
            public uint cColumns;
            public IntPtr puColumns;
            public IntPtr piColFmt;
            public int iGroup;
        }

        const uint LVIF_TEXT = 0x0001;

        private static IntPtr _cachedDesktopHwnd = IntPtr.Zero;

        public static IntPtr FindDesktopListView()
        {
            if (_cachedDesktopHwnd != IntPtr.Zero && IsWindow(_cachedDesktopHwnd))
            {
                return _cachedDesktopHwnd;
            }

            IntPtr foundHwnd = IntPtr.Zero;

            // Run in a thread attached to the interactive "Default" desktop
            var t = new Thread(() =>
            {
                IntPtr hDesktop = IntPtr.Zero;
                try
                {
                    hDesktop = OpenDesktop("Default", 0, false, DESKTOP_READOBJECTS | DESKTOP_ENUMERATE);
                    if (hDesktop != IntPtr.Zero)
                    {
                        SetThreadDesktop(hDesktop);
                    }

                    // Find Progman or WorkerW containing SysListView32
                    EnumWindows((hWnd, lParam) =>
                    {
                        var sb = new StringBuilder(256);
                        GetClassName(hWnd, sb, sb.Capacity);
                        string cls = sb.ToString();

                        if (cls == "Progman" || cls == "WorkerW")
                        {
                            IntPtr hDefView = IntPtr.Zero;
                            EnumChildWindows(hWnd, (hChild, lP) =>
                            {
                                var cSb = new StringBuilder(256);
                                GetClassName(hChild, cSb, cSb.Capacity);
                                if (cSb.ToString() == "SHELLDLL_DefView")
                                {
                                    hDefView = hChild;
                                    return false;
                                }
                                return true;
                            }, IntPtr.Zero);

                            if (hDefView != IntPtr.Zero)
                            {
                                EnumChildWindows(hDefView, (hChild, lP) =>
                                {
                                    var cSb = new StringBuilder(256);
                                    GetClassName(hChild, cSb, cSb.Capacity);
                                    if (cSb.ToString() == "SysListView32")
                                    {
                                        foundHwnd = hChild;
                                        return false;
                                    }
                                    return true;
                                }, IntPtr.Zero);
                            }
                        }

                        return foundHwnd == IntPtr.Zero;
                    }, IntPtr.Zero);

                    if (hDesktop != IntPtr.Zero)
                    {
                        CloseDesktop(hDesktop);
                    }
                }
                catch { }
                finally
                {
                    if (hDesktop != IntPtr.Zero)
                    {
                        CloseDesktop(hDesktop);
                    }
                }
            });

            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join(2000);

            _cachedDesktopHwnd = foundHwnd;
            return foundHwnd;
        }

        public static bool IsDesktopWindow(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return false;

            IntPtr listview = FindDesktopListView();
            if (listview != IntPtr.Zero)
            {
                if (hWnd == listview || IsChild(listview, hWnd)) return true;

                IntPtr defView = GetParent(listview);
                if (defView != IntPtr.Zero && (hWnd == defView || IsChild(defView, hWnd))) return true;

                IntPtr top = defView != IntPtr.Zero ? GetParent(defView) : IntPtr.Zero;
                if (top != IntPtr.Zero && (hWnd == top || IsChild(top, hWnd))) return true;
            }

            return false;
        }

        public static List<DesktopItemInfo> GetFastFoldersOnDesktop()
        {
            var result = new List<DesktopItemInfo>();
            IntPtr hListView = FindDesktopListView();
            if (hListView == IntPtr.Zero) return result;

            uint threadId = GetWindowThreadProcessId(hListView, out uint procId);
            if (procId == 0) return result;

            IntPtr hProcess = OpenProcess(
                PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE | PROCESS_QUERY_INFORMATION,
                false, procId);
            if (hProcess == IntPtr.Zero) return result;

            string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);

            try
            {
                int count = (int)SendMessage(hListView, LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero);
                if (count <= 0) return result;

                // Allocate cross-process memory:
                // 1. LVITEMW struct
                // 2. Buffer for text (512 bytes)
                // 3. RECT struct (16 bytes)
                int lvItemSize = Marshal.SizeOf(typeof(LVITEMW));
                int textBufferSize = 512;
                int rectSize = Marshal.SizeOf(typeof(RECT));
                int totalSize = lvItemSize + textBufferSize + rectSize;

                IntPtr pMem = VirtualAllocEx(hProcess, IntPtr.Zero, (uint)totalSize, MEM_COMMIT, PAGE_READWRITE);
                if (pMem == IntPtr.Zero) return result;

                try
                {
                    IntPtr pTextBuf = IntPtr.Add(pMem, lvItemSize);
                    IntPtr pRectBuf = IntPtr.Add(pTextBuf, textBufferSize);

                    for (int i = 0; i < count; i++)
                    {
                        // 1. Get Text
                        var item = new LVITEMW
                        {
                            mask = LVIF_TEXT,
                            iItem = i,
                            iSubItem = 0,
                            pszText = pTextBuf,
                            cchTextMax = 250
                        };

                        byte[] itemBytes = StructureToBytes(item);
                        if (!WriteProcessMemory(hProcess, pMem, itemBytes, itemBytes.Length, out _)) continue;

                        SendMessage(hListView, LVM_GETITEMTEXTW, (IntPtr)i, pMem);

                        byte[] textBytes = new byte[textBufferSize];
                        if (!ReadProcessMemory(hProcess, pTextBuf, textBytes, textBufferSize, out _)) continue;
                        string rawText = Encoding.Unicode.GetString(textBytes);
                        int nullIdx = rawText.IndexOf('\0');
                        if (nullIdx >= 0) rawText = rawText.Substring(0, nullIdx);
                        string itemName = rawText.Replace("\r", " ").Replace("\n", " ").Trim();
                        while (itemName.Contains("  ")) itemName = itemName.Replace("  ", " ");

                        // 2. Filter only FastFolders: ends with .ffolder or matches desktop file name
                        string ffolderPath = Path.Combine(desktopDir, $"{itemName}.ffolder");
                        string ffolderDirectPath = Path.Combine(desktopDir, itemName);

                        bool isFastFolder = false;
                        string matchedPath = "";

                        if (File.Exists(ffolderPath))
                        {
                            isFastFolder = true;
                            matchedPath = ffolderPath;
                        }
                        else if (itemName.EndsWith(".ffolder", StringComparison.OrdinalIgnoreCase) && File.Exists(ffolderDirectPath))
                        {
                            isFastFolder = true;
                            matchedPath = ffolderDirectPath;
                        }
                        else
                        {
                            // Fallback: search desktop .ffolder files matching normalized basename
                            try
                            {
                                var files = Directory.GetFiles(desktopDir, "*.ffolder");
                                foreach (var file in files)
                                {
                                    string baseName = Path.GetFileNameWithoutExtension(file);
                                    if (string.Equals(baseName, itemName, StringComparison.OrdinalIgnoreCase))
                                    {
                                        isFastFolder = true;
                                        matchedPath = file;
                                        break;
                                    }
                                }
                            }
                            catch { }
                        }

                        if (!isFastFolder)
                        {
                            continue;
                        }

                        // 3. Get Bounds RECT
                        var rc = new RECT { left = LVIR_BOUNDS };
                        byte[] rcBytes = StructureToBytes(rc);
                        if (!WriteProcessMemory(hProcess, pRectBuf, rcBytes, rcBytes.Length, out _)) continue;

                        if (SendMessage(hListView, LVM_GETITEMRECT, (IntPtr)i, pRectBuf) == IntPtr.Zero) continue;

                        byte[] readRcBytes = new byte[rectSize];
                        if (!ReadProcessMemory(hProcess, pRectBuf, readRcBytes, rectSize, out _)) continue;
                        RECT bounds = BytesToStructure<RECT>(readRcBytes);

                        // Convert client to screen coordinates
                        POINT ptTopLeft = new POINT { x = bounds.left, y = bounds.top };
                        POINT ptBottomRight = new POINT { x = bounds.right, y = bounds.bottom };

                        ClientToScreen(hListView, ref ptTopLeft);
                        ClientToScreen(hListView, ref ptBottomRight);

                        result.Add(new DesktopItemInfo
                        {
                            Name = itemName,
                            FullPath = matchedPath,
                            ScreenLeft = ptTopLeft.x,
                            ScreenTop = ptTopLeft.y,
                            ScreenRight = ptBottomRight.x,
                            ScreenBottom = ptBottomRight.y
                        });
                    }
                }
                finally
                {
                    VirtualFreeEx(hProcess, pMem, 0, MEM_RELEASE);
                }
            }
            finally
            {
                CloseHandle(hProcess);
            }

            return result;
        }

        private static byte[] StructureToBytes<T>(T str) where T : struct
        {
            int size = Marshal.SizeOf(str);
            byte[] arr = new byte[size];
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(str, ptr, true);
                Marshal.Copy(ptr, arr, 0, size);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
            return arr;
        }

        private static T BytesToStructure<T>(byte[] bytes) where T : struct
        {
            int size = Marshal.SizeOf(typeof(T));
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.Copy(bytes, 0, ptr, Math.Min(size, bytes.Length));
                return Marshal.PtrToStructure<T>(ptr);
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
        }

        public static void RedrawDesktop()
        {
            try
            {
                IntPtr hDesktop = FindDesktopListView();
                if (hDesktop != IntPtr.Zero)
                {
                    InvalidateRect(hDesktop, IntPtr.Zero, false);
                    UpdateWindow(hDesktop);
                }
            }
            catch { }
        }

        public static void RedrawDesktopItem(string containerPath)
        {
            try
            {
                if (string.IsNullOrEmpty(containerPath)) return;

                IntPtr hDesktop = FindDesktopListView();
                if (hDesktop == IntPtr.Zero) return;

                var items = GetFastFoldersOnDesktop();
                foreach (var match in items)
                {
                    if (string.Equals(match.FullPath, containerPath, StringComparison.OrdinalIgnoreCase))
                    {
                        POINT pt = new POINT { x = match.ScreenLeft, y = match.ScreenTop };
                        ScreenToClient(hDesktop, ref pt);
                        RECT rc = new RECT
                        {
                            left = pt.x - 4,
                            top = pt.y - 4,
                            right = pt.x + match.Width + 8,
                            bottom = pt.y + match.Height + 8
                        };
                        InvalidateRect(hDesktop, ref rc, false);
                        UpdateWindow(hDesktop);
                        break;
                    }
                }
            }
            catch { }
        }
    }
}

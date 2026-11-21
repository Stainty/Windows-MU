using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace FastFolders.Prototype
{
    public struct DesktopItemInfo
    {
        public string Name;
        public int ScreenLeft;
        public int ScreenTop;
        public int ScreenRight;
        public int ScreenBottom;

        public int Width { get => ScreenRight - ScreenLeft; set { } }
        public int Height { get => ScreenBottom - ScreenTop; set { } }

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

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr CreateThread(IntPtr lpThreadAttributes, uint dwStackSize, ThreadStartProc lpStartAddress, IntPtr lpParameter, uint dwCreationFlags, out uint lpThreadId);
        delegate uint ThreadStartProc(IntPtr lpParameter);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        const uint LVM_FIRST = 0x1000;
        const uint LVM_GETITEMCOUNT = LVM_FIRST + 4;
        const uint LVM_GETITEMRECT = LVM_FIRST + 14;
        const uint LVM_GETITEMTEXTW = LVM_FIRST + 115;

        const uint PROCESS_VM_OPERATION = 0x0008;
        const uint PROCESS_VM_READ = 0x0010;
        const uint PROCESS_VM_WRITE = 0x0020;
        const uint MEM_COMMIT = 0x1000;
        const uint MEM_RELEASE = 0x8000;
        const uint PAGE_READWRITE = 0x04;

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int x; public int y; }

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int left; public int top; public int right; public int bottom; }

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

        public static List<DesktopItemInfo> GetFastFoldersOnDesktop()
        {
            var results = new List<DesktopItemInfo>();

            IntPtr hDesk = OpenDesktop("Default", 0, false, 0x01FF);
            if (hDesk == IntPtr.Zero) return results;

            ThreadStartProc proc = (param) =>
            {
                if (!SetThreadDesktop(hDesk)) return 0;

                IntPtr listView = IntPtr.Zero;
                uint explorerPid = 0;

                EnumWindows((top, l) =>
                {
                    StringBuilder sbClass = new StringBuilder(256);
                    GetClassName(top, sbClass, 256);
                    string cls = sbClass.ToString();
                    if (cls == "Progman" || cls == "WorkerW")
                    {
                        EnumChildWindows(top, (child, cl) =>
                        {
                            StringBuilder sbChildClass = new StringBuilder(256);
                            GetClassName(child, sbChildClass, 256);
                            if (sbChildClass.ToString() == "SHELLDLL_DefView")
                            {
                                EnumChildWindows(child, (sub, sl) =>
                                {
                                    StringBuilder sbSub = new StringBuilder(256);
                                    GetClassName(sub, sbSub, 256);
                                    if (sbSub.ToString() == "SysListView32")
                                    {
                                        listView = sub;
                                        GetWindowThreadProcessId(sub, out explorerPid);
                                        return false;
                                    }
                                    return true;
                                }, IntPtr.Zero);
                            }
                            return listView == IntPtr.Zero;
                        }, IntPtr.Zero);
                    }
                    return listView == IntPtr.Zero;
                }, IntPtr.Zero);

                if (listView == IntPtr.Zero || explorerPid == 0) return 0;

                IntPtr hProcess = OpenProcess(PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE, false, explorerPid);
                if (hProcess == IntPtr.Zero) return 0;

                try
                {
                    IntPtr pRemoteMem = VirtualAllocEx(hProcess, IntPtr.Zero, 2048, MEM_COMMIT, PAGE_READWRITE);
                    if (pRemoteMem == IntPtr.Zero) return 0;

                    try
                    {
                        int count = SendMessage(listView, LVM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32();
                        int lvItemSize = Marshal.SizeOf<LVITEMW>();
                        IntPtr pRemoteText = new IntPtr(pRemoteMem.ToInt64() + lvItemSize + 32);

                        byte[] textBuf = new byte[512];
                        byte[] rectBuf = new byte[16];

                        for (int i = 0; i < count; i++)
                        {
                            LVITEMW lvi = new LVITEMW
                            {
                                mask = 0x0001, // LVIF_TEXT
                                iItem = i,
                                iSubItem = 0,
                                pszText = pRemoteText,
                                cchTextMax = 250
                            };

                            byte[] lviBytes = new byte[lvItemSize];
                            IntPtr pLocalLvi = Marshal.AllocHGlobal(lvItemSize);
                            Marshal.StructureToPtr(lvi, pLocalLvi, false);
                            Marshal.Copy(pLocalLvi, lviBytes, 0, lvItemSize);
                            Marshal.FreeHGlobal(pLocalLvi);

                            WriteProcessMemory(hProcess, pRemoteMem, lviBytes, lvItemSize, out _);
                            SendMessage(listView, LVM_GETITEMTEXTW, (IntPtr)i, pRemoteMem);
                            ReadProcessMemory(hProcess, pRemoteText, textBuf, textBuf.Length, out _);

                            string itemName = Encoding.Unicode.GetString(textBuf);
                            int nullIdx = itemName.IndexOf('\0');
                            if (nullIdx >= 0) itemName = itemName.Substring(0, nullIdx);

                            // LVM_GETITEMRECT (LVIR_BOUNDS = 0)
                            rectBuf[0] = 0;
                            WriteProcessMemory(hProcess, pRemoteMem, rectBuf, 16, out _);
                            SendMessage(listView, LVM_GETITEMRECT, (IntPtr)i, pRemoteMem);
                            ReadProcessMemory(hProcess, pRemoteMem, rectBuf, 16, out _);

                            RECT rcBounds = new RECT
                            {
                                left = BitConverter.ToInt32(rectBuf, 0),
                                top = BitConverter.ToInt32(rectBuf, 4),
                                right = BitConverter.ToInt32(rectBuf, 8),
                                bottom = BitConverter.ToInt32(rectBuf, 12)
                            };

                            POINT ptTopLeft = new POINT { x = rcBounds.left, y = rcBounds.top };
                            POINT ptBottomRight = new POINT { x = rcBounds.right, y = rcBounds.bottom };
                            ClientToScreen(listView, ref ptTopLeft);
                            ClientToScreen(listView, ref ptBottomRight);

                            // Collect all items or only .ffolder
                            results.Add(new DesktopItemInfo
                            {
                                Name = itemName,
                                ScreenLeft = ptTopLeft.x,
                                ScreenTop = ptTopLeft.y,
                                ScreenRight = ptBottomRight.x,
                                ScreenBottom = ptBottomRight.y
                            });
                        }
                    }
                    finally
                    {
                        VirtualFreeEx(hProcess, pRemoteMem, 0, MEM_RELEASE);
                    }
                }
                finally
                {
                    CloseHandle(hProcess);
                }

                return 0;
            };

            uint tid;
            IntPtr hThread = CreateThread(IntPtr.Zero, 0, proc, IntPtr.Zero, 0, out tid);
            if (hThread != IntPtr.Zero)
            {
                WaitForSingleObject(hThread, 5000);
                CloseHandle(hThread);
            }
            CloseDesktop(hDesk);

            return results;
        }
    }
}

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using HideTray.Native;

namespace HideTray.Services
{
    public class OverflowGridService : IDisposable
    {
        private const uint EVENT_OBJECT_SHOW = 0x8002;
        private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
        private const uint WINEVENT_OUTOFCONTEXT = 0;
        private const uint WINEVENT_SKIPOWNPROCESS = 2;

        private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        private WinEventDelegate? _winEventDelegate;
        private IntPtr _hookShow = IntPtr.Zero;
        private IntPtr _hookLocation = IntPtr.Zero;
        private IntPtr _cachedOverflowHwnd = IntPtr.Zero;
        private readonly StringBuilder _classNameBuffer = new(64);
        private bool _enabled = true;
        private bool _isAdjusting = false;

        public bool Enabled
        {
            get => _enabled;
            set => _enabled = value;
        }

        public void Start()
        {
            if (_hookShow != IntPtr.Zero) return;

            uint explorerPid = 0;
            IntPtr overflowWnd = Win32.FindWindow("NotifyIconOverflowWindow", null);
            if (overflowWnd != IntPtr.Zero)
            {
                _cachedOverflowHwnd = overflowWnd;
                Win32.GetWindowThreadProcessId(overflowWnd, out explorerPid);
            }
            else
            {
                IntPtr trayWnd = Win32.FindWindow("Shell_TrayWnd", null);
                if (trayWnd != IntPtr.Zero)
                {
                    Win32.GetWindowThreadProcessId(trayWnd, out explorerPid);
                }
            }

            _winEventDelegate = OnWinEvent;
            _hookShow = SetWinEventHook(
                EVENT_OBJECT_SHOW,
                EVENT_OBJECT_SHOW,
                IntPtr.Zero,
                _winEventDelegate,
                explorerPid,
                0,
                WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS
            );

            _hookLocation = SetWinEventHook(
                EVENT_OBJECT_LOCATIONCHANGE,
                EVENT_OBJECT_LOCATIONCHANGE,
                IntPtr.Zero,
                _winEventDelegate,
                explorerPid,
                0,
                WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS
            );
        }

        private void OnWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            if (!_enabled || _isAdjusting || hwnd == IntPtr.Zero) return;

            // idObject == 0 means OBJID_WINDOW
            if (idObject != 0) return;

            if (eventType == EVENT_OBJECT_LOCATIONCHANGE && !Win32.IsWindowVisible(hwnd))
            {
                return;
            }

            try
            {
                if (_cachedOverflowHwnd != IntPtr.Zero && hwnd == _cachedOverflowHwnd)
                {
                    AdjustOverflowLayout(hwnd);
                    return;
                }

                // Only resolve class name if we don't know the cached HWND yet (or explorer restarted)
                _classNameBuffer.Clear();
                Win32.GetClassName(hwnd, _classNameBuffer, _classNameBuffer.Capacity);
                if (string.Equals(_classNameBuffer.ToString(), "NotifyIconOverflowWindow", StringComparison.OrdinalIgnoreCase))
                {
                    _cachedOverflowHwnd = hwnd;
                    AdjustOverflowLayout(hwnd);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error on overflow event: {ex.Message}");
            }
        }

        public void Repack()
        {
            try
            {
                IntPtr overflowWnd = Win32.FindWindow("NotifyIconOverflowWindow", null);
                if (overflowWnd != IntPtr.Zero)
                {
                    _cachedOverflowHwnd = overflowWnd;
                    AdjustOverflowLayout(overflowWnd);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error repacking overflow: {ex.Message}");
            }
        }

        public void AdjustOverflowLayout(IntPtr overflowWnd)
        {
            if (_isAdjusting || overflowWnd == IntPtr.Zero) return;

            IntPtr toolbar = Win32.FindWindowEx(overflowWnd, IntPtr.Zero, "ToolbarWindow32", null);
            if (toolbar == IntPtr.Zero) return;

            int visibleCount = CountVisibleButtons(toolbar);
            if (visibleCount <= 0)
            {
                visibleCount = 1;
            }

            int btnMetric = Win32.SendMessage(toolbar, Win32.TB_GETBUTTONSIZE, IntPtr.Zero, IntPtr.Zero).ToInt32();
            int btnW = btnMetric & 0xFFFF;
            int btnH = (btnMetric >> 16) & 0xFFFF;
            if (btnW <= 0) btnW = 40;
            if (btnH <= 0) btnH = 40;

            int targetCols;
            if (visibleCount <= 4)
            {
                targetCols = Math.Max(1, visibleCount);
            }
            else if (visibleCount <= 9)
            {
                targetCols = 3;
            }
            else if (visibleCount <= 16)
            {
                targetCols = 4;
            }
            else
            {
                targetCols = 5;
            }

            int targetRows = (int)Math.Ceiling((double)visibleCount / targetCols);

            Win32.GetWindowRect(overflowWnd, out Win32.RECT curRect);
            Win32.GetClientRect(overflowWnd, out Win32.RECT clientRect);
            if (curRect.Width <= 0 || curRect.Height <= 0) return;

            int padW = Math.Max(0, curRect.Width - clientRect.Width);
            int padH = Math.Max(0, curRect.Height - clientRect.Height);

            int clientW = targetCols * btnW;
            int clientH = targetRows * btnH;
            int newW = clientW + padW;
            int newH = clientH + padH;

            if (curRect.Width == newW && curRect.Height == newH)
            {
                return;
            }

            // Anchor relative to taskbar edge using monitor work area
            int newX = curRect.Right - newW;
            int newY = curRect.Bottom - newH;

            IntPtr hMon = Win32.MonitorFromWindow(overflowWnd, Win32.MONITOR_DEFAULTTONEAREST);
            if (hMon != IntPtr.Zero)
            {
                var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
                if (Win32.GetMonitorInfo(hMon, ref mi))
                {
                    bool taskbarLeft = mi.rcWork.Left > mi.rcMonitor.Left;
                    bool taskbarTop = mi.rcWork.Top > mi.rcMonitor.Top;
                    bool taskbarRight = mi.rcWork.Right < mi.rcMonitor.Right;
                    bool taskbarBottom = mi.rcWork.Bottom < mi.rcMonitor.Bottom;

                    // Fallback for auto-hide taskbar when rcWork == rcMonitor
                    if (!taskbarLeft && !taskbarRight && curRect.Left < mi.rcMonitor.Left + mi.rcMonitor.Width / 4)
                    {
                        taskbarLeft = true;
                    }
                    if (!taskbarTop && !taskbarBottom && curRect.Top < mi.rcMonitor.Top + mi.rcMonitor.Height / 4)
                    {
                        taskbarTop = true;
                    }

                    if (taskbarLeft)
                    {
                        newX = curRect.Left;
                    }
                    if (taskbarTop)
                    {
                        newY = curRect.Top;
                    }

                    // Keep within monitor bounds
                    if (newX < mi.rcMonitor.Left) newX = mi.rcMonitor.Left;
                    if (newY < mi.rcMonitor.Top) newY = mi.rcMonitor.Top;
                    if (newX + newW > mi.rcMonitor.Right) newX = mi.rcMonitor.Right - newW;
                    if (newY + newH > mi.rcMonitor.Bottom) newY = mi.rcMonitor.Bottom - newH;
                }
            }

            _isAdjusting = true;
            try
            {
                Win32.SetWindowPos(overflowWnd, IntPtr.Zero, newX, newY, newW, newH,
                    Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_FRAMECHANGED);
                Win32.SetWindowPos(toolbar, IntPtr.Zero, 0, 0, clientW, clientH,
                    Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_FRAMECHANGED);

                Win32.SendMessage(toolbar, Win32.TB_AUTOSIZE, IntPtr.Zero, IntPtr.Zero);
                Win32.SendMessage(toolbar, Win32.WM_SIZE, IntPtr.Zero, IntPtr.Zero);

                Win32.RedrawWindow(overflowWnd, IntPtr.Zero, IntPtr.Zero,
                    Win32.RDW_INVALIDATE | Win32.RDW_ERASE | Win32.RDW_UPDATENOW | Win32.RDW_ALLCHILDREN);
                Win32.RedrawWindow(toolbar, IntPtr.Zero, IntPtr.Zero,
                    Win32.RDW_INVALIDATE | Win32.RDW_ERASE | Win32.RDW_UPDATENOW | Win32.RDW_ALLCHILDREN);
            }
            finally
            {
                _isAdjusting = false;
            }
        }

        private static int CountVisibleButtons(IntPtr toolbar)
        {
            Win32.GetWindowThreadProcessId(toolbar, out uint explorerPid);
            if (explorerPid == 0) return 0;

            IntPtr hProcess = Win32.OpenProcess(
                Win32.PROCESS_VM_OPERATION | Win32.PROCESS_VM_READ,
                false,
                explorerPid
            );

            if (hProcess == IntPtr.Zero) return 0;

            int visibleCount = 0;
            IntPtr remoteBtn = IntPtr.Zero;

            try
            {
                int btnCount = Win32.SendMessage(toolbar, Win32.TB_BUTTONCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32();
                if (btnCount <= 0) return 0;

                int btnSize = Marshal.SizeOf<Win32.TBBUTTON64>();
                remoteBtn = Win32.VirtualAllocEx(hProcess, IntPtr.Zero, 4096, Win32.MEM_COMMIT | Win32.MEM_RESERVE, Win32.PAGE_READWRITE);
                if (remoteBtn == IntPtr.Zero) return 0;

                byte[] localBuffer = new byte[4096];

                for (int i = 0; i < btnCount; i++)
                {
                    Array.Clear(localBuffer, 0, localBuffer.Length);

                    if (Win32.SendMessage(toolbar, Win32.TB_GETBUTTON, (IntPtr)i, remoteBtn) == IntPtr.Zero)
                    {
                        continue;
                    }

                    if (!Win32.ReadProcessMemory(hProcess, remoteBtn, localBuffer, btnSize, out IntPtr bytesRead) ||
                        bytesRead.ToInt64() < btnSize)
                    {
                        continue;
                    }

                    GCHandle handle = GCHandle.Alloc(localBuffer, GCHandleType.Pinned);
                    Win32.TBBUTTON64 btn;
                    try
                    {
                        btn = Marshal.PtrToStructure<Win32.TBBUTTON64>(handle.AddrOfPinnedObject());
                    }
                    finally
                    {
                        handle.Free();
                    }

                    int isHidden = Win32.SendMessage(toolbar, Win32.TB_ISBUTTONHIDDEN, (IntPtr)btn.idCommand, IntPtr.Zero).ToInt32();
                    if (isHidden == 0)
                    {
                        visibleCount++;
                    }
                }
            }
            finally
            {
                if (remoteBtn != IntPtr.Zero)
                {
                    Win32.VirtualFreeEx(hProcess, remoteBtn, 0, Win32.MEM_RELEASE);
                }
                Win32.CloseHandle(hProcess);
            }

            return visibleCount;
        }

        public void Dispose()
        {
            if (_hookShow != IntPtr.Zero)
            {
                UnhookWinEvent(_hookShow);
                _hookShow = IntPtr.Zero;
            }

            if (_hookLocation != IntPtr.Zero)
            {
                UnhookWinEvent(_hookLocation);
                _hookLocation = IntPtr.Zero;
            }
        }
    }
}

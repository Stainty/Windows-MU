using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using HideTray.Models;
using HideTray.Native;

namespace HideTray.Services
{
    public class TrayManagerService
    {
        private readonly HashSet<string> _knownSystemProcesses = new(StringComparer.OrdinalIgnoreCase)
        {
            "explorer",
            "shellexperiencehost",
            "searchhost",
            "startmenuexperiencehost",
            "taskhostw"
        };

        private readonly HashSet<string> _hiddenKeysByUs = new(StringComparer.OrdinalIgnoreCase);
        private static readonly BitmapSource? FallbackIcon = CreateFallbackIcon();
        private static readonly string CurrentProcessName = GetCurrentProcessName();

        private static string GetCurrentProcessName()
        {
            using var proc = Process.GetCurrentProcess();
            return proc.ProcessName;
        }

        public bool IsHideModeActive { get; set; } = false;
        public bool IsClassicTrayAvailable { get; private set; } = true;
        public OverflowGridService? OverflowGridService { get; set; }

        public (IntPtr primary, IntPtr overflow) GetToolbarHandles()
        {
            IntPtr trayWnd = Win32.FindWindow("Shell_TrayWnd", null);
            IntPtr trayNotify = trayWnd != IntPtr.Zero
                ? Win32.FindWindowEx(trayWnd, IntPtr.Zero, "TrayNotifyWnd", null)
                : IntPtr.Zero;
            IntPtr sysPager = trayNotify != IntPtr.Zero
                ? Win32.FindWindowEx(trayNotify, IntPtr.Zero, "SysPager", null)
                : IntPtr.Zero;
            IntPtr primaryToolbar = sysPager != IntPtr.Zero
                ? Win32.FindWindowEx(sysPager, IntPtr.Zero, "ToolbarWindow32", null)
                : IntPtr.Zero;

            IntPtr overflowWnd = Win32.FindWindow("NotifyIconOverflowWindow", null);
            IntPtr overflowToolbar = overflowWnd != IntPtr.Zero
                ? Win32.FindWindowEx(overflowWnd, IntPtr.Zero, "ToolbarWindow32", null)
                : IntPtr.Zero;

            IsClassicTrayAvailable = primaryToolbar != IntPtr.Zero || overflowToolbar != IntPtr.Zero;
            return (primaryToolbar, overflowToolbar);
        }

        public List<TrayAppItem> ScanTrayIcons(HashSet<string> markedKeys)
        {
            var result = new Dictionary<string, TrayAppItem>(StringComparer.OrdinalIgnoreCase);
            var (primary, overflow) = GetToolbarHandles();

            ScanToolbar(primary, result, markedKeys);
            ScanToolbar(overflow, result, markedKeys);

            return new List<TrayAppItem>(result.Values);
        }

        private void ScanToolbar(IntPtr hToolbar, Dictionary<string, TrayAppItem> dict, HashSet<string> markedKeys)
        {
            if (hToolbar == IntPtr.Zero) return;

            Win32.GetWindowThreadProcessId(hToolbar, out uint explorerPid);
            if (explorerPid == 0) return;

            IntPtr hProcess = Win32.OpenProcess(
                Win32.PROCESS_VM_OPERATION | Win32.PROCESS_VM_READ | Win32.PROCESS_VM_WRITE,
                false,
                explorerPid
            );

            if (hProcess == IntPtr.Zero) return;

            const int defaultBufSize = 4096;
            IntPtr remoteBtn = IntPtr.Zero;

            try
            {
                int btnCount = Win32.SendMessage(hToolbar, Win32.TB_BUTTONCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32();
                if (btnCount <= 0) return;

                int btnSize = Marshal.SizeOf<Win32.TBBUTTON64>();
                remoteBtn = Win32.VirtualAllocEx(hProcess, IntPtr.Zero, defaultBufSize, Win32.MEM_COMMIT | Win32.MEM_RESERVE, Win32.PAGE_READWRITE);
                if (remoteBtn == IntPtr.Zero) return;

                byte[] localBuffer = new byte[defaultBufSize];
                byte[] dataBuf = new byte[16];

                for (int i = 0; i < btnCount; i++)
                {
                    Array.Clear(localBuffer, 0, localBuffer.Length);

                    if (Win32.SendMessage(hToolbar, Win32.TB_GETBUTTON, (IntPtr)i, remoteBtn) == IntPtr.Zero)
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

                    // Read button text / tooltip safely
                    string text = ReadButtonText(hToolbar, hProcess, remoteBtn, localBuffer, defaultBufSize, btn.idCommand);

                    // Read dwData to resolve target window, uID & process
                    IntPtr targetHwnd = IntPtr.Zero;
                    uint uId = 0;
                    uint targetPid = 0;
                    string procName = "";
                    string exePath = "";
                    string fileDescription = "";

                    if (btn.dwData != IntPtr.Zero)
                    {
                        Array.Clear(dataBuf, 0, dataBuf.Length);
                        if (Win32.ReadProcessMemory(hProcess, btn.dwData, dataBuf, 16, out IntPtr dataBytesRead) &&
                            dataBytesRead.ToInt64() >= IntPtr.Size)
                        {
                            targetHwnd = new IntPtr(BitConverter.ToInt64(dataBuf, 0));
                            if (dataBytesRead.ToInt64() >= 12)
                            {
                                uId = BitConverter.ToUInt32(dataBuf, 8);
                            }

                            if (targetHwnd != IntPtr.Zero)
                            {
                                Win32.GetWindowThreadProcessId(targetHwnd, out targetPid);
                                if (targetPid > 0)
                                {
                                    try
                                    {
                                        using var proc = Process.GetProcessById((int)targetPid);
                                        procName = proc.ProcessName;
                                        try
                                        {
                                            exePath = proc.MainModule?.FileName ?? "";
                                            if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                                            {
                                                var vi = FileVersionInfo.GetVersionInfo(exePath);
                                                fileDescription = vi.FileDescription ?? "";
                                            }
                                        }
                                        catch { }
                                    }
                                    catch { }
                                }
                            }
                        }
                    }

                    if (string.IsNullOrEmpty(procName)) continue;
                    if (string.Equals(procName, CurrentProcessName, StringComparison.OrdinalIgnoreCase)) continue;

                    bool isSystem = _knownSystemProcesses.Contains(procName);
                    bool isHidden = Win32.SendMessage(hToolbar, Win32.TB_ISBUTTONHIDDEN, (IntPtr)btn.idCommand, IntPtr.Zero).ToInt32() != 0;

                    string procLower = procName.ToLowerInvariant();
                    string iconKey = $"{procLower}#{uId}";

                    // If multiple distinct icons share both procName and uID (e.g. different HWNDs), disambiguate
                    if (dict.ContainsKey(iconKey))
                    {
                        iconKey = $"{procLower}#{uId}@{targetHwnd.ToInt64()}";
                    }

                    bool isMarked = markedKeys.Contains(iconKey) || markedKeys.Contains(procLower);
                    string displayName = !string.IsNullOrWhiteSpace(fileDescription) ? fileDescription : procName;

                    var item = new TrayAppItem
                    {
                        IconKey = iconKey,
                        ProcessName = procName,
                        DisplayName = displayName,
                        ExecutablePath = exePath,
                        ProcessId = targetPid,
                        TrayIconId = uId,
                        Tooltip = text,
                        IsSystem = isSystem,
                        IsCurrentlyHidden = isHidden,
                        IsMarkedForHiding = isMarked,
                        IconSource = LoadAppIcon(exePath) ?? FallbackIcon
                    };

                    dict[iconKey] = item;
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
        }

        private static string ReadButtonText(
            IntPtr hToolbar,
            IntPtr hProcess,
            IntPtr defaultRemoteBuf,
            byte[] defaultLocalBuf,
            int defaultBufSize,
            int idCommand)
        {
            int textLen = Win32.SendMessage(hToolbar, Win32.TB_GETBUTTONTEXTW, (IntPtr)idCommand, IntPtr.Zero).ToInt32();
            if (textLen <= 0 || textLen > 32768) return string.Empty;

            int reqBytes = (textLen + 1) * 2;
            IntPtr remoteBuf = defaultRemoteBuf;
            IntPtr extraRemoteBuf = IntPtr.Zero;
            byte[] localBuf = defaultLocalBuf;

            try
            {
                if (reqBytes > defaultBufSize)
                {
                    extraRemoteBuf = Win32.VirtualAllocEx(hProcess, IntPtr.Zero, (uint)reqBytes, Win32.MEM_COMMIT | Win32.MEM_RESERVE, Win32.PAGE_READWRITE);
                    if (extraRemoteBuf == IntPtr.Zero) return string.Empty;
                    remoteBuf = extraRemoteBuf;
                    localBuf = new byte[reqBytes];
                }

                Array.Clear(localBuf, 0, Math.Min(localBuf.Length, reqBytes));

                int copiedChars = Win32.SendMessage(hToolbar, Win32.TB_GETBUTTONTEXTW, (IntPtr)idCommand, remoteBuf).ToInt32();
                if (copiedChars <= 0) return string.Empty;

                int bytesToRead = Math.Min(localBuf.Length, copiedChars * 2);
                if (!Win32.ReadProcessMemory(hProcess, remoteBuf, localBuf, bytesToRead, out IntPtr bytesRead) ||
                    bytesRead.ToInt64() < bytesToRead)
                {
                    return string.Empty;
                }

                return Encoding.Unicode.GetString(localBuf, 0, bytesToRead).Trim('\0');
            }
            finally
            {
                if (extraRemoteBuf != IntPtr.Zero)
                {
                    Win32.VirtualFreeEx(hProcess, extraRemoteBuf, 0, Win32.MEM_RELEASE);
                }
            }
        }

        public bool ApplyHideState(HashSet<string> targetKeys, bool hide)
        {
            var (primary, overflow) = GetToolbarHandles();
            if (!IsClassicTrayAvailable)
            {
                IsHideModeActive = false;
                return false;
            }

            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool changed = false;
            changed |= ApplyToToolbar(primary, targetKeys, hide, forceRestoreAllNonSystem: false, seenKeys);
            changed |= ApplyToToolbar(overflow, targetKeys, hide, forceRestoreAllNonSystem: false, seenKeys);

            if (changed)
            {
                OverflowGridService?.Repack();
            }

            IsHideModeActive = hide;
            return true;
        }

        public void RestoreAllNonSystemIcons()
        {
            var (primary, overflow) = GetToolbarHandles();
            if (!IsClassicTrayAvailable) return;

            var empty = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool changed = false;
            changed |= ApplyToToolbar(primary, empty, hide: false, forceRestoreAllNonSystem: true, seenKeys);
            changed |= ApplyToToolbar(overflow, empty, hide: false, forceRestoreAllNonSystem: true, seenKeys);

            _hiddenKeysByUs.Clear();
            IsHideModeActive = false;

            if (changed)
            {
                OverflowGridService?.Repack();
            }
        }

        private bool ApplyToToolbar(IntPtr hToolbar, HashSet<string> targetKeys, bool hide, bool forceRestoreAllNonSystem, HashSet<string> seenKeys)
        {
            if (hToolbar == IntPtr.Zero) return false;

            Win32.GetWindowThreadProcessId(hToolbar, out uint explorerPid);
            if (explorerPid == 0) return false;

            IntPtr hProcess = Win32.OpenProcess(
                Win32.PROCESS_VM_OPERATION | Win32.PROCESS_VM_READ | Win32.PROCESS_VM_WRITE,
                false,
                explorerPid
            );

            if (hProcess == IntPtr.Zero) return false;

            bool anyChanged = false;
            const int defaultBufSize = 4096;
            IntPtr remoteBtn = IntPtr.Zero;

            try
            {
                int btnCount = Win32.SendMessage(hToolbar, Win32.TB_BUTTONCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32();
                if (btnCount <= 0) return false;

                int btnSize = Marshal.SizeOf<Win32.TBBUTTON64>();
                remoteBtn = Win32.VirtualAllocEx(hProcess, IntPtr.Zero, defaultBufSize, Win32.MEM_COMMIT | Win32.MEM_RESERVE, Win32.PAGE_READWRITE);
                if (remoteBtn == IntPtr.Zero) return false;

                byte[] localBuffer = new byte[defaultBufSize];
                byte[] dataBuf = new byte[16];

                for (int i = 0; i < btnCount; i++)
                {
                    Array.Clear(localBuffer, 0, localBuffer.Length);

                    if (Win32.SendMessage(hToolbar, Win32.TB_GETBUTTON, (IntPtr)i, remoteBtn) == IntPtr.Zero)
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

                    if (btn.dwData == IntPtr.Zero) continue;

                    Array.Clear(dataBuf, 0, dataBuf.Length);
                    if (!Win32.ReadProcessMemory(hProcess, btn.dwData, dataBuf, 16, out IntPtr dataBytesRead) ||
                        dataBytesRead.ToInt64() < IntPtr.Size)
                    {
                        continue;
                    }

                    IntPtr targetHwnd = new IntPtr(BitConverter.ToInt64(dataBuf, 0));
                    if (targetHwnd == IntPtr.Zero) continue;

                    uint uId = dataBytesRead.ToInt64() >= 12 ? BitConverter.ToUInt32(dataBuf, 8) : 0;

                    Win32.GetWindowThreadProcessId(targetHwnd, out uint targetPid);
                    if (targetPid == 0) continue;

                    string procName;
                    try
                    {
                        using var proc = Process.GetProcessById((int)targetPid);
                        procName = proc.ProcessName;
                    }
                    catch { continue; }

                    if (string.Equals(procName, CurrentProcessName, StringComparison.OrdinalIgnoreCase)) continue;

                    string procLower = procName.ToLowerInvariant();
                    string iconKey = $"{procLower}#{uId}";
                    if (!seenKeys.Add(iconKey))
                    {
                        iconKey = $"{procLower}#{uId}@{targetHwnd.ToInt64()}";
                        seenKeys.Add(iconKey);
                    }

                    bool isTarget = targetKeys.Contains(iconKey) || targetKeys.Contains(procLower);
                    bool isSystem = _knownSystemProcesses.Contains(procName);
                    bool currentlyHidden = Win32.SendMessage(hToolbar, Win32.TB_ISBUTTONHIDDEN, (IntPtr)btn.idCommand, IntPtr.Zero).ToInt32() != 0;

                    if (forceRestoreAllNonSystem && !isSystem)
                    {
                        if (currentlyHidden)
                        {
                            Win32.SendMessage(hToolbar, Win32.TB_HIDEBUTTON, (IntPtr)btn.idCommand, IntPtr.Zero);
                            anyChanged = true;
                        }
                        _hiddenKeysByUs.Remove(iconKey);
                        continue;
                    }

                    if (hide && isTarget)
                    {
                        if (!currentlyHidden)
                        {
                            Win32.SendMessage(hToolbar, Win32.TB_HIDEBUTTON, (IntPtr)btn.idCommand, (IntPtr)1);
                            anyChanged = true;
                        }
                        _hiddenKeysByUs.Add(iconKey);
                    }
                    else if (!hide && (isTarget || _hiddenKeysByUs.Contains(iconKey)))
                    {
                        if (currentlyHidden)
                        {
                            Win32.SendMessage(hToolbar, Win32.TB_HIDEBUTTON, (IntPtr)btn.idCommand, IntPtr.Zero);
                            anyChanged = true;
                        }
                        _hiddenKeysByUs.Remove(iconKey);
                    }
                    else if (hide && !isTarget && _hiddenKeysByUs.Contains(iconKey))
                    {
                        // User unchecked this item while HideMode is active -> restore it!
                        if (currentlyHidden)
                        {
                            Win32.SendMessage(hToolbar, Win32.TB_HIDEBUTTON, (IntPtr)btn.idCommand, IntPtr.Zero);
                            anyChanged = true;
                        }
                        _hiddenKeysByUs.Remove(iconKey);
                    }
                }

                if (anyChanged)
                {
                    Win32.SendMessage(hToolbar, Win32.TB_AUTOSIZE, IntPtr.Zero, IntPtr.Zero);
                    Win32.SendMessage(hToolbar, Win32.WM_SIZE, IntPtr.Zero, IntPtr.Zero);
                    Win32.RedrawWindow(hToolbar, IntPtr.Zero, IntPtr.Zero,
                        Win32.RDW_INVALIDATE | Win32.RDW_ERASE | Win32.RDW_UPDATENOW | Win32.RDW_ALLCHILDREN);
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

            return anyChanged;
        }

        private static BitmapSource? LoadAppIcon(string exePath)
        {
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
            {
                return null;
            }

            try
            {
                using var icon = Icon.ExtractAssociatedIcon(exePath);
                if (icon != null)
                {
                    var bmp = Imaging.CreateBitmapSourceFromHIcon(
                        icon.Handle,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions()
                    );
                    bmp.Freeze();
                    return bmp;
                }
            }
            catch
            {
            }

            return null;
        }

        private static BitmapSource? CreateFallbackIcon()
        {
            try
            {
                using var bmp = new Bitmap(24, 24);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);

                    using var bgBrush = new SolidBrush(Color.FromArgb(255, 30, 41, 59));
                    using var borderPen = new Pen(Color.FromArgb(255, 71, 85, 105), 1.5f);
                    g.FillEllipse(bgBrush, 2, 2, 20, 20);
                    g.DrawEllipse(borderPen, 2, 2, 20, 20);

                    using var dotBrush = new SolidBrush(Color.FromArgb(255, 148, 163, 184));
                    g.FillRectangle(dotBrush, 8, 8, 8, 8);
                }

                IntPtr hBitmap = bmp.GetHbitmap();
                try
                {
                    var src = Imaging.CreateBitmapSourceFromHBitmap(
                        hBitmap,
                        IntPtr.Zero,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions()
                    );
                    src.Freeze();
                    return src;
                }
                finally
                {
                    DeleteObject(hBitmap);
                }
            }
            catch
            {
                return null;
            }
        }

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);
    }
}

using System.Runtime.InteropServices;
using ClipboardVault.Core.Services;

namespace ClipboardVault.Infrastructure.Services;

/// <summary>
/// Возврат фокуса целевому окну и отправка сочетаний Ctrl+C / Ctrl+V через Win32 SendInput.
/// </summary>
public sealed class ForegroundWindowService : IForegroundWindowService
{
    private const int InputKeyboard = 1;
    private const uint KeyEventFKeyUp = 0x0002;
    private const ushort VkControl = 0x11;
    private const ushort VkLControl = 0xA2;
    private const ushort VkRControl = 0xA3;
    private const ushort VkMenu = 0x12;
    private const ushort VkLMenu = 0xA4;
    private const ushort VkRMenu = 0xA5;
    private const ushort VkShift = 0x10;
    private const ushort VkLShift = 0xA0;
    private const ushort VkRShift = 0xA1;
    private const ushort VkC = 0x43;
    private const ushort VkV = 0x56;
    private const ushort VkLWin = 0x5B;
    private const ushort VkRWin = 0x5C;

    public IntPtr GetCurrentForegroundWindow()
    {
        return NativeMethods.GetForegroundWindow();
    }

    public CopySelectionOutcome CopySelection()
    {
        WaitForModifiersRelease();

        uint seqBefore = NativeMethods.GetClipboardSequenceNumber();

        var inputs = new INPUT[]
        {
            CreateKeyInput(VkLControl, keyUp: false),
            CreateKeyInput(VkC, keyUp: false),
            CreateKeyInput(VkC, keyUp: true),
            CreateKeyInput(VkLControl, keyUp: true)
        };

        uint sent = NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        if (sent != inputs.Length)
        {
            return CopySelectionOutcome.Failed;
        }

        for (int i = 0; i < 20; i++)
        {
            Thread.Sleep(20);
            if (NativeMethods.GetClipboardSequenceNumber() != seqBefore)
            {
                return CopySelectionOutcome.CopiedNew;
            }
        }

        // Если выделения не было, но в буфере уже лежит содержимое, разрешаем fallback-чтение буфера.
        return CopySelectionOutcome.FallbackExistingClipboard;
    }

    public bool ActivateTargetWindow(IntPtr targetWindowHandle)
    {
        if (targetWindowHandle == IntPtr.Zero)
        {
            return false;
        }

        if (NativeMethods.GetForegroundWindow() == targetWindowHandle)
        {
            return true;
        }

        if (NativeMethods.SetForegroundWindow(targetWindowHandle))
        {
            return true;
        }

        // Fallback через AttachThreadInput к потоку текущего foreground-окна.
        IntPtr currentForeground = NativeMethods.GetForegroundWindow();
        uint currentThread = NativeMethods.GetCurrentThreadId();
        uint foregroundThread = currentForeground != IntPtr.Zero
            ? NativeMethods.GetWindowThreadProcessId(currentForeground, out _)
            : 0;
        uint targetThread = NativeMethods.GetWindowThreadProcessId(targetWindowHandle, out _);

        bool attachedForeground = false;
        bool attachedTarget = false;
        try
        {
            if (foregroundThread != 0 && foregroundThread != currentThread)
            {
                attachedForeground = NativeMethods.AttachThreadInput(currentThread, foregroundThread, true);
            }

            if (targetThread != 0 && targetThread != currentThread)
            {
                attachedTarget = NativeMethods.AttachThreadInput(currentThread, targetThread, true);
            }

            NativeMethods.BringWindowToTop(targetWindowHandle);
            return NativeMethods.SetForegroundWindow(targetWindowHandle);
        }
        finally
        {
            if (attachedTarget)
            {
                NativeMethods.AttachThreadInput(currentThread, targetThread, false);
            }

            if (attachedForeground)
            {
                NativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
            }
        }
    }

    public bool SendPasteShortcut()
    {
        WaitForModifiersRelease();
        Thread.Sleep(30);

        var inputs = new INPUT[]
        {
            CreateKeyInput(VkLControl, keyUp: false),
            CreateKeyInput(VkV, keyUp: false),
            CreateKeyInput(VkV, keyUp: true),
            CreateKeyInput(VkLControl, keyUp: true)
        };

        uint sent = NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        return sent == inputs.Length;
    }

    private static void WaitForModifiersRelease()
    {
        for (int i = 0; i < 20; i++)
        {
            if (!IsAnyBlockingModifierDown())
            {
                return;
            }

            Thread.Sleep(15);
        }

        // Чтобы синтетический KEYUP Alt не активировал системное меню Win32-окна,
        // сначала кратковременно нажимаем и отпускаем Ctrl только при наличии зажатых модификаторов.
        var releaseInputs = new List<INPUT>();
        bool hasHeldAlt = IsKeyDown(VkLMenu) || IsKeyDown(VkRMenu);
        if (hasHeldAlt)
        {
            releaseInputs.Add(CreateKeyInput(VkLControl, keyUp: false));
        }

        AddKeyUpIfDown(releaseInputs, VkLMenu);
        AddKeyUpIfDown(releaseInputs, VkRMenu);
        AddKeyUpIfDown(releaseInputs, VkLWin);
        AddKeyUpIfDown(releaseInputs, VkRWin);
        AddKeyUpIfDown(releaseInputs, VkLShift);
        AddKeyUpIfDown(releaseInputs, VkRShift);

        if (hasHeldAlt || IsKeyDown(VkLControl))
        {
            releaseInputs.Add(CreateKeyInput(VkLControl, keyUp: true));
        }

        AddKeyUpIfDown(releaseInputs, VkRControl);

        if (releaseInputs.Count > 0)
        {
            NativeMethods.SendInput((uint)releaseInputs.Count, releaseInputs.ToArray(), Marshal.SizeOf<INPUT>());
            Thread.Sleep(15);
        }
    }

    private static bool IsAnyBlockingModifierDown()
    {
        return IsKeyDown(VkMenu) ||
               IsKeyDown(VkLWin) ||
               IsKeyDown(VkRWin) ||
               IsKeyDown(VkShift) ||
               IsKeyDown(VkLControl) ||
               IsKeyDown(VkRControl);
    }

    private static bool IsKeyDown(int vk) => (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;

    private static void AddKeyUpIfDown(List<INPUT> inputs, ushort vk)
    {
        if (IsKeyDown(vk))
        {
            inputs.Add(CreateKeyInput(vk, keyUp: true));
        }
    }

    private static INPUT CreateKeyInput(ushort vk, bool keyUp)
    {
        return new INPUT
        {
            Type = InputKeyboard,
            Union = new InputUnion
            {
                Keyboard = new KEYBDINPUT
                {
                    VirtualKey = vk,
                    ScanCode = 0,
                    Flags = keyUp ? KeyEventFKeyUp : 0,
                    Time = 0,
                    ExtraInfo = IntPtr.Zero
                }
            }
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public int Type;
        public InputUnion Union;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MOUSEINPUT Mouse;

        [FieldOffset(0)]
        public KEYBDINPUT Keyboard;

        [FieldOffset(0)]
        public HARDWAREINPUT Hardware;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint Msg;
        public ushort ParamL;
        public ushort ParamH;
    }

    private static class NativeMethods
    {
        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        public static extern uint GetClipboardSequenceNumber();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
    }
}

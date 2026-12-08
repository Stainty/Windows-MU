using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ClipboardVault.Core.Hotkeys;
using ClipboardVault.Infrastructure.Services;

namespace ClipboardVault.Infrastructure.Hotkeys;

/// <summary>
/// Реализация глобальных горячих клавиш (RegisterHotKey) и кнопок мыши (WH_MOUSE_LL).
/// </summary>
public sealed class GlobalHotkeyService : IHotkeyService
{
    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000;
    private const int ErrorHotkeyAlreadyRegistered = 1409;

    private const int WhMouseLl = 14;
    private const int WmLButtonDown = 0x0201;
    private const int WmLButtonUp = 0x0202;
    private const int WmRButtonDown = 0x0204;
    private const int WmRButtonUp = 0x0205;
    private const int WmMButtonDown = 0x0207;
    private const int WmMButtonUp = 0x0208;
    private const int WmXButtonDown = 0x020B;
    private const int WmXButtonUp = 0x020C;

    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkShift = 0x10;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;

    private readonly HotkeyMessageWindow _messageWindow;
    private readonly Dictionary<int, HotkeyAction> _registeredIds = new();
    private readonly List<(HotkeyAction Action, HotkeyModifiers Modifiers, MouseBindingButton Button)> _mouseBindings = new();
    private readonly HashSet<MouseBindingButton> _suppressedDownButtons = new();
    private readonly NativeMethods.LowLevelMouseProc _mouseProc;
    private IntPtr _mouseHookHandle;
    private int _nextId = 100;
    private bool _disposed;

    public event EventHandler<HotkeyAction>? HotkeyPressed;

    public GlobalHotkeyService()
    {
        _messageWindow = new HotkeyMessageWindow(OnHotkeyMessage);
        _mouseProc = MouseHookCallback;
    }

    public IReadOnlyList<HotkeyRegistrationResult> RegisterAll(
        IReadOnlyDictionary<HotkeyAction, HotkeyGesture> bindings)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        UnregisterAll();

        var results = new List<HotkeyRegistrationResult>(bindings.Count);
        var pendingMouseResults = new List<(int Index, HotkeyAction Action, HotkeyGesture Gesture)>();

        foreach (var (action, gesture) in bindings)
        {
            if (gesture.InputKind == BindingInputKind.Mouse)
            {
                if (gesture.MouseButton == MouseBindingButton.None)
                {
                    results.Add(new HotkeyRegistrationResult(
                        action,
                        gesture,
                        false,
                        $"Некорректная кнопка мыши для {gesture.DisplayName}."));
                    continue;
                }

                _mouseBindings.Add((action, gesture.Modifiers, gesture.MouseButton));
                pendingMouseResults.Add((results.Count, action, gesture));
                results.Add(new HotkeyRegistrationResult(action, gesture, true));
                continue;
            }

            int id = _nextId++;
            uint modifiers = (uint)gesture.Modifiers | ModNoRepeat;
            bool ok = NativeMethods.RegisterHotKey(
                _messageWindow.Handle,
                id,
                modifiers,
                (uint)gesture.VirtualKey);

            if (ok)
            {
                _registeredIds[id] = action;
                results.Add(new HotkeyRegistrationResult(action, gesture, true));
            }
            else
            {
                int errorCode = Marshal.GetLastWin32Error();
                string message = errorCode == ErrorHotkeyAlreadyRegistered
                    ? $"Сочетание клавиш {gesture.DisplayName} уже занято другим приложением."
                    : $"Не удалось зарегистрировать {gesture.DisplayName}: {new Win32Exception(errorCode).Message}";
                results.Add(new HotkeyRegistrationResult(action, gesture, false, message));
            }
        }

        if (_mouseBindings.Count > 0 && !InstallMouseHook())
        {
            _mouseBindings.Clear();
            foreach (var (index, action, gesture) in pendingMouseResults)
            {
                results[index] = new HotkeyRegistrationResult(
                    action,
                    gesture,
                    false,
                    $"Не удалось установить системный перехватчик мыши для {gesture.DisplayName}.");
            }
        }

        return results;
    }

    public void UnregisterAll()
    {
        UninstallMouseHook();
        _mouseBindings.Clear();
        _suppressedDownButtons.Clear();

        if (_messageWindow.Handle == IntPtr.Zero)
        {
            _registeredIds.Clear();
            return;
        }

        foreach (int id in _registeredIds.Keys)
        {
            NativeMethods.UnregisterHotKey(_messageWindow.Handle, id);
        }

        _registeredIds.Clear();
    }

    private bool InstallMouseHook()
    {
        if (_mouseHookHandle != IntPtr.Zero)
        {
            return true;
        }

        using Process currentProcess = Process.GetCurrentProcess();
        using ProcessModule? mainModule = currentProcess.MainModule;
        IntPtr moduleHandle = mainModule is not null
            ? NativeMethods.GetModuleHandle(mainModule.ModuleName)
            : IntPtr.Zero;

        _mouseHookHandle = NativeMethods.SetWindowsHookEx(WhMouseLl, _mouseProc, moduleHandle, 0);
        if (_mouseHookHandle == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            SafeDiagnosticLogger.LogError("install-mouse-hook", new Win32Exception(err));
            return false;
        }

        return true;
    }

    private void UninstallMouseHook()
    {
        if (_mouseHookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_mouseHookHandle);
            _mouseHookHandle = IntPtr.Zero;
        }
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _mouseBindings.Count > 0)
        {
            int msg = wParam.ToInt32();
            (MouseBindingButton button, bool isDown, bool isUp) = ClassifyMouseMessage(msg, lParam);

            if (button != MouseBindingButton.None)
            {
                if (isUp && _suppressedDownButtons.Remove(button))
                {
                    // Подавляем парный *ButtonUp, чтобы не оставлять «осиротевший» клик в целевом окне.
                    return new IntPtr(1);
                }

                if (isDown)
                {
                    HotkeyModifiers currentMods = GetCurrentKeyboardModifiers();
                    foreach (var (action, modifiers, boundButton) in _mouseBindings)
                    {
                        if (boundButton == button && modifiers == currentMods)
                        {
                            _suppressedDownButtons.Add(button);
                            ThreadPool.QueueUserWorkItem(_ => HotkeyPressed?.Invoke(this, action));
                            return new IntPtr(1);
                        }
                    }
                }
            }
        }

        return NativeMethods.CallNextHookEx(_mouseHookHandle, nCode, wParam, lParam);
    }

    private static (MouseBindingButton Button, bool IsDown, bool IsUp) ClassifyMouseMessage(int msg, IntPtr lParam)
    {
        switch (msg)
        {
            case WmLButtonDown:
                return (MouseBindingButton.Left, true, false);
            case WmLButtonUp:
                return (MouseBindingButton.Left, false, true);
            case WmRButtonDown:
                return (MouseBindingButton.Right, true, false);
            case WmRButtonUp:
                return (MouseBindingButton.Right, false, true);
            case WmMButtonDown:
                return (MouseBindingButton.Middle, true, false);
            case WmMButtonUp:
                return (MouseBindingButton.Middle, false, true);
            case WmXButtonDown:
            case WmXButtonUp:
                var hookStruct = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                int xButton = (int)((hookStruct.MouseData >> 16) & 0xFFFF);
                MouseBindingButton btn = xButton switch
                {
                    1 => MouseBindingButton.XButton1,
                    2 => MouseBindingButton.XButton2,
                    _ => MouseBindingButton.None
                };
                return (btn, msg == WmXButtonDown, msg == WmXButtonUp);
            default:
                return (MouseBindingButton.None, false, false);
        }
    }

    private static HotkeyModifiers GetCurrentKeyboardModifiers()
    {
        HotkeyModifiers mods = HotkeyModifiers.None;
        if ((NativeMethods.GetAsyncKeyState(VkMenu) & 0x8000) != 0)
        {
            mods |= HotkeyModifiers.Alt;
        }

        if ((NativeMethods.GetAsyncKeyState(VkControl) & 0x8000) != 0)
        {
            mods |= HotkeyModifiers.Control;
        }

        if ((NativeMethods.GetAsyncKeyState(VkShift) & 0x8000) != 0)
        {
            mods |= HotkeyModifiers.Shift;
        }

        if ((NativeMethods.GetAsyncKeyState(VkLWin) & 0x8000) != 0 ||
            (NativeMethods.GetAsyncKeyState(VkRWin) & 0x8000) != 0)
        {
            mods |= HotkeyModifiers.Win;
        }

        return mods;
    }

    private void OnHotkeyMessage(int id)
    {
        if (_registeredIds.TryGetValue(id, out HotkeyAction action))
        {
            HotkeyPressed?.Invoke(this, action);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UnregisterAll();
        _messageWindow.DestroyHandle();
    }

    private sealed class HotkeyMessageWindow : NativeWindow
    {
        private static readonly IntPtr HwndMessage = new(-3);
        private readonly Action<int> _onHotkey;

        public HotkeyMessageWindow(Action<int> onHotkey)
        {
            _onHotkey = onHotkey;
            CreateHandle(new CreateParams
            {
                Caption = "ClipboardVaultHotkeyWindow",
                Parent = HwndMessage
            });
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmHotkey)
            {
                _onHotkey(m.WParam.ToInt32());
                return;
            }

            base.WndProc(ref m);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT Pt;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr DwExtraInfo;
    }

    private static class NativeMethods
    {
        public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        public static extern IntPtr GetModuleHandle(string? lpModuleName);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);
    }
}

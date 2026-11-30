using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ClipboardVault.Core.Hotkeys;

namespace ClipboardVault.Infrastructure.Hotkeys;

/// <summary>
/// Реализация глобальных горячих клавиш через Win32 RegisterHotKey / UnregisterHotKey.
/// </summary>
public sealed class GlobalHotkeyService : IHotkeyService
{
    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000;
    private const int ErrorHotkeyAlreadyRegistered = 1409;

    private readonly HotkeyMessageWindow _messageWindow;
    private readonly Dictionary<int, HotkeyAction> _registeredIds = new();
    private int _nextId = 100;
    private bool _disposed;

    public event EventHandler<HotkeyAction>? HotkeyPressed;

    public GlobalHotkeyService()
    {
        _messageWindow = new HotkeyMessageWindow(OnHotkeyMessage);
    }

    public IReadOnlyList<HotkeyRegistrationResult> RegisterAll(
        IReadOnlyDictionary<HotkeyAction, HotkeyGesture> bindings)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        UnregisterAll();

        var results = new List<HotkeyRegistrationResult>(bindings.Count);
        foreach (var (action, gesture) in bindings)
        {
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

        return results;
    }

    public void UnregisterAll()
    {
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

    private static class NativeMethods
    {
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    }
}

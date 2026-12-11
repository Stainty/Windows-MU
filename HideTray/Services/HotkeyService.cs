using System;
using System.Diagnostics;
using System.Windows.Interop;
using HideTray.Native;

namespace HideTray.Services
{
    public class HotkeyService : IDisposable
    {
        private const int HOTKEY_ID = 9001;
        private IntPtr _hwnd = IntPtr.Zero;
        private HwndSource? _source;
        private bool _ownsSource = false;
        private bool _isRegistered = false;

        private uint _currentMods = 0;
        private int _currentVk = 0;
        private bool _hasActiveBinding = false;

        public event Action? HotkeyPressed;

        public void Initialize()
        {
            if (_source != null) return;

            var parameters = new HwndSourceParameters("HideTray_HotkeySink")
            {
                Width = 0,
                Height = 0,
                WindowStyle = 0
            };

            _source = new HwndSource(parameters);
            _ownsSource = true;
            _hwnd = _source.Handle;
            _source.AddHook(HwndHook);
        }

        public void Initialize(IntPtr windowHandle)
        {
            if (_source != null) return;

            _hwnd = windowHandle;
            _source = HwndSource.FromHwnd(_hwnd);
            _ownsSource = false;
            _source?.AddHook(HwndHook);
        }

        public bool Register(uint modifiers, int virtualKey)
        {
            if (_hwnd == IntPtr.Zero) return false;

            if (_isRegistered)
            {
                Unregister();
            }

            uint mods = modifiers | (uint)HotkeyModifiers.NoRepeat;
            bool ok = Win32.RegisterHotKey(_hwnd, HOTKEY_ID, mods, (uint)virtualKey);
            Debug.WriteLine($"RegisterHotKey: result={ok}, mod={mods}, key={virtualKey}");

            if (ok)
            {
                _isRegistered = true;
                _currentMods = modifiers;
                _currentVk = virtualKey;
                _hasActiveBinding = true;
                return true;
            }

            // Restore previous working hotkey if the new one failed (e.g. conflict)
            if (_hasActiveBinding)
            {
                uint prevMods = _currentMods | (uint)HotkeyModifiers.NoRepeat;
                _isRegistered = Win32.RegisterHotKey(_hwnd, HOTKEY_ID, prevMods, (uint)_currentVk);
            }

            return false;
        }

        public void Suspend()
        {
            if (_isRegistered)
            {
                Unregister();
            }
        }

        public void Resume()
        {
            if (!_isRegistered && _hasActiveBinding && _hwnd != IntPtr.Zero)
            {
                uint mods = _currentMods | (uint)HotkeyModifiers.NoRepeat;
                _isRegistered = Win32.RegisterHotKey(_hwnd, HOTKEY_ID, mods, (uint)_currentVk);
            }
        }

        public void Unregister()
        {
            if (_hwnd != IntPtr.Zero && _isRegistered)
            {
                Win32.UnregisterHotKey(_hwnd, HOTKEY_ID);
                _isRegistered = false;
            }
        }

        private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Win32.WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
            {
                HotkeyPressed?.Invoke();
                handled = true;
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            Unregister();
            if (_source != null)
            {
                _source.RemoveHook(HwndHook);
                if (_ownsSource)
                {
                    _source.Dispose();
                }
                _source = null;
            }
        }
    }
}

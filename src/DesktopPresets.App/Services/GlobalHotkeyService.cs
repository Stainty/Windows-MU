using System.Runtime.InteropServices;
using System.Windows.Interop;
using DesktopPresets.App.Models;
using DesktopPresets.App.Win32;

namespace DesktopPresets.App.Services;

/// <summary>
/// Регистрация и обработка глобальных горячих клавиш Windows (RegisterHotKey) через скрытое окно HwndSource.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private readonly HwndSource _hwndSource;
    private readonly Action<string> _onPresetHotkeyTriggered;
    private readonly Dictionary<int, string> _idToPresetId = [];

    public GlobalHotkeyService(Action<string> onPresetHotkeyTriggered)
    {
        _onPresetHotkeyTriggered = onPresetHotkeyTriggered;

        var parameters = new HwndSourceParameters("DesktopPresets_HotkeySink")
        {
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0,
            WindowStyle = 0
        };

        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);
    }

    public IReadOnlyList<string> RegisterAll(
        IEnumerable<PresetHotkeyBinding> bindings,
        IReadOnlyDictionary<string, string> presetNamesById)
    {
        UnregisterAll();

        var warnings = new List<string>();
        var nextId = 1;

        foreach (var binding in bindings)
        {
            if (string.IsNullOrWhiteSpace(binding.PresetId) || binding.VirtualKey <= 0 || binding.Modifiers == 0)
            {
                continue;
            }

            if (!presetNamesById.TryGetValue(binding.PresetId, out var presetName))
            {
                continue;
            }

            var id = nextId++;
            var ok = NativeMethods.RegisterHotKey(
                _hwndSource.Handle,
                id,
                binding.Modifiers | NativeMethods.MOD_NOREPEAT,
                (uint)binding.VirtualKey);

            if (ok)
            {
                _idToPresetId[id] = binding.PresetId;
            }
            else
            {
                var err = Marshal.GetLastWin32Error();
                var msg = $"Не удалось зарегистрировать {binding.DisplayString} для пресета «{presetName}» (возможно, комбинация уже занята другой программой, код {err}).";
                LoggingService.Warn(msg);
                warnings.Add(msg);
            }
        }

        return warnings;
    }

    public void UnregisterAll()
    {
        foreach (var id in _idToPresetId.Keys)
        {
            NativeMethods.UnregisterHotKey(_hwndSource.Handle, id);
        }

        _idToPresetId.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            var id = wParam.ToInt32();
            if (_idToPresetId.TryGetValue(id, out var presetId))
            {
                _onPresetHotkeyTriggered(presetId);
                handled = true;
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _hwndSource.RemoveHook(WndProc);
        _hwndSource.Dispose();
    }
}

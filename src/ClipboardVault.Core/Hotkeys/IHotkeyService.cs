namespace ClipboardVault.Core.Hotkeys;

/// <summary>
/// Служба регистрации и обработки глобальных горячих клавиш.
/// </summary>
public interface IHotkeyService : IDisposable
{
    event EventHandler<HotkeyAction>? HotkeyPressed;

    IReadOnlyList<HotkeyRegistrationResult> RegisterAll(IReadOnlyDictionary<HotkeyAction, HotkeyGesture> bindings);

    void UnregisterAll();
}

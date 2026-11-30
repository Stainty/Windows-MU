namespace ClipboardVault.Core.Services;

/// <summary>
/// Служба системного трея и уведомлений.
/// </summary>
public interface ITrayService : IDisposable
{
    event EventHandler? OpenRequested;
    event EventHandler? SettingsRequested;
    event EventHandler? LockOrUnlockRequested;
    event EventHandler? ExitRequested;

    void Initialize(string tooltipText);

    void SetVaultState(bool isPasswordMode, bool isUnlocked);

    void ShowNotification(string title, string message, bool isError = false);
}

namespace ClipboardVault.Core.Services;

/// <summary>
/// Служба системного трея и уведомлений.
/// </summary>
public interface ITrayService : IDisposable
{
    event EventHandler? OpenRequested;
    event EventHandler? SettingsRequested;
    event EventHandler? ExitRequested;

    void Initialize(string tooltipText);

    void ShowNotification(string title, string message, bool isError = false);
}

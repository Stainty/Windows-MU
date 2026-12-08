namespace ClipboardVault.Core.Services;

public enum AutostartMode
{
    None = 0,
    RegistryRun = 1,
    TaskSchedulerFastStartup = 2
}

/// <summary>
/// Управление автозапуском приложения вместе с Windows.
/// </summary>
public interface IAutostartService
{
    Task<AutostartMode> GetCurrentModeAsync(CancellationToken cancellationToken = default);

    Task SetModeAsync(AutostartMode mode, CancellationToken cancellationToken = default);
}

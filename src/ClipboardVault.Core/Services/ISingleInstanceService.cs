namespace ClipboardVault.Core.Services;

/// <summary>
/// Контроль единственного экземпляра приложения.
/// </summary>
public interface ISingleInstanceService : IDisposable
{
    event EventHandler? SecondInstanceSignaled;

    bool TryAcquirePrimaryInstance();

    void SignalPrimaryInstance();
}

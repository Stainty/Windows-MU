using ClipboardVault.Core.Services;

namespace ClipboardVault.Infrastructure.Services;

/// <summary>
/// Обеспечивает запуск единственного экземпляра приложения через именованный Mutex и EventWaitHandle.
/// </summary>
public sealed class SingleInstanceService : ISingleInstanceService
{
    private const string MutexName = @"Local\ClipboardVault_SingleInstance_Mutex";
    private const string ActivateEventName = @"Local\ClipboardVault_Activate_Event";

    private Mutex? _mutex;
    private EventWaitHandle? _activateEvent;
    private ManualResetEventSlim? _shutdownEvent;
    private Thread? _listenerThread;
    private bool _isPrimary;
    private bool _disposed;

    public event EventHandler? SecondInstanceSignaled;

    public bool TryAcquirePrimaryInstance()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        _mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            _mutex.Dispose();
            _mutex = null;
            return false;
        }

        _isPrimary = true;
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        _shutdownEvent = new ManualResetEventSlim(false);

        _listenerThread = new Thread(ListenForSecondInstance)
        {
            Name = "ClipboardVault.SingleInstanceListener",
            IsBackground = true
        };
        _listenerThread.Start();

        return true;
    }

    public void SignalPrimaryInstance()
    {
        try
        {
            using var activateEvent = EventWaitHandle.OpenExisting(ActivateEventName);
            activateEvent.Set();
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // Основной экземпляр ещё инициализируется или уже завершается.
        }
    }

    private void ListenForSecondInstance()
    {
        if (_activateEvent is null || _shutdownEvent is null)
        {
            return;
        }

        var handles = new[] { _activateEvent, _shutdownEvent.WaitHandle };
        while (!_disposed)
        {
            int index = WaitHandle.WaitAny(handles);
            if (index == 0 && !_disposed)
            {
                SecondInstanceSignaled?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                break;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _shutdownEvent?.Set();

        if (_listenerThread is { IsAlive: true })
        {
            _listenerThread.Join(TimeSpan.FromMilliseconds(500));
        }

        _activateEvent?.Dispose();
        _shutdownEvent?.Dispose();

        if (_isPrimary && _mutex is not null)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Игнорируем, если поток уже не владеет мьютексом при завершении.
            }
        }

        _mutex?.Dispose();
        _mutex = null;
    }
}

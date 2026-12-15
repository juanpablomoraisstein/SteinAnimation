namespace SteinAnimation.App.Services;

/// <summary>
/// Ensures one instance per user session. A second launch signals the first one to show its
/// window (or, with <c>--exit</c>, to quit) and then exits.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\SteinAnimation.SingleInstance";
    private const string EventName = @"Local\SteinAnimation.Activate";
    private const string ExitEventName = @"Local\SteinAnimation.Exit";
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activate;
    private readonly EventWaitHandle _exit;
    private RegisteredWaitHandle? _registration;
    private RegisteredWaitHandle? _exitRegistration;
    private bool _ownsMutex;

    public SingleInstance()
    {
        _mutex = new Mutex(true, MutexName, out var createdNew);
        IsFirstInstance = createdNew;
        _ownsMutex = createdNew;
        _activate = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
        _exit = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
    }

    public bool IsFirstInstance { get; }

    public void SignalFirstInstance() => _activate.Set();

    /// <summary>
    /// Asks the running instance to exit cleanly (which restores the system animation) and waits
    /// until it has released the single-instance mutex. Returns false on timeout.
    /// </summary>
    public bool RequestExitAndWait(TimeSpan timeout)
    {
        if (IsFirstInstance)
        {
            return true;
        }

        _exit.Set();
        try
        {
            _ownsMutex = _mutex.WaitOne(timeout);
        }
        catch (AbandonedMutexException)
        {
            // The other instance died without releasing the mutex; we now own it.
            _ownsMutex = true;
        }

        return _ownsMutex;
    }

    public void ListenForActivation(Action onActivate)
    {
        _registration = ThreadPool.RegisterWaitForSingleObject(_activate, (_, _) => onActivate(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public void ListenForExit(Action onExit)
    {
        _exitRegistration = ThreadPool.RegisterWaitForSingleObject(_exit, (_, _) => onExit(), null, Timeout.Infinite, executeOnlyOnce: true);
    }

    public void Dispose()
    {
        _registration?.Unregister(null);
        _exitRegistration?.Unregister(null);
        if (_ownsMutex)
        {
            _mutex.ReleaseMutex();
            _ownsMutex = false;
        }

        _mutex.Dispose();
        _activate.Dispose();
        _exit.Dispose();
    }
}

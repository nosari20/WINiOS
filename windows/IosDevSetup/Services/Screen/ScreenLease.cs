namespace IosDevSetup.Services.Screen;

/// <summary>
/// Decides when the shared screen server runs: the first holder starts it, the last release stops it after
/// a linger, and acquiring during the linger keeps it alive. UI-free and thread-safe.
/// </summary>
public sealed partial class ScreenLease(
    Func<CancellationToken, Task> run,
    TimeSpan linger,
    Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    private readonly object _gate = new();
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    private int _holders;
    private bool _shutdown;                      // app exit: nothing starts again
    private CancellationTokenSource? _runCts;   // non-null while Running
    private CancellationTokenSource? _lingerCts; // non-null while a linger is pending

    public int Holders { get { lock (_gate) return _holders; } }

    public bool Running { get { lock (_gate) return _runCts != null; } }

    /// <summary>Takes a hold and starts the server if it is not running. Dispose the result to release (once).</summary>
    public IDisposable Acquire()
    {
        CancellationTokenSource? abandoned;
        CancellationTokenSource? start;
        lock (_gate)
        {
            _holders++;
            abandoned = _lingerCts;
            _lingerCts = null;
            start = _runCts == null && !_shutdown ? _runCts = new CancellationTokenSource() : null;
        }
        SafeCancel(abandoned);
        if (start != null) Start(start);
        return new Hold(this);
    }

    /// <summary>Restarts the server (the device changed) if anyone holds it; does nothing otherwise.</summary>
    public void Restart()
    {
        CancellationTokenSource? old = null;
        CancellationTokenSource? start = null;
        bool unheld;
        lock (_gate)
        {
            unheld = _holders == 0 || _shutdown;
            if (!unheld)
            {
                old = _runCts;
                start = _runCts = new CancellationTokenSource();
            }
        }
        if (unheld) { StopNow(); return; }
        SafeCancel(old);
        Start(start!);
    }

    /// <summary>Stops the server and any pending linger at once, whatever the holder count. The next Acquire starts afresh.</summary>
    public void StopNow()
    {
        CancellationTokenSource? stop;
        CancellationTokenSource? linger;
        lock (_gate)
        {
            stop = _runCts;
            linger = _lingerCts;
            _runCts = null;
            _lingerCts = null;
        }
        SafeCancel(linger);
        SafeCancel(stop);
    }

    /// <summary>The final stop (app exit): stops now like <see cref="StopNow"/>, and no Acquire or Restart starts a run afterwards.</summary>
    public void Shutdown()
    {
        lock (_gate) _shutdown = true;
        StopNow();
    }

    // Cancel runs registered callbacks synchronously and rethrows theirs; nothing may escape the lease.
    private static void SafeCancel(CancellationTokenSource? cts)
    {
        try { cts?.Cancel(); }
        catch { }
    }

    private void Release()
    {
        CancellationTokenSource mine;
        lock (_gate)
        {
            if (--_holders > 0 || _runCts == null) return;
            mine = _lingerCts = new CancellationTokenSource();
        }
        Task wait;
        try { wait = _delay(linger, mine.Token); }
        catch { wait = Task.CompletedTask; }
        wait.ContinueWith(t =>
        {
            _ = t.Exception; // observed
            if (t.IsCanceled) return;
            LingerElapsed(mine);
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private void LingerElapsed(CancellationTokenSource mine)
    {
        CancellationTokenSource? stop;
        lock (_gate)
        {
            if (_lingerCts != mine || _holders > 0) return;
            _lingerCts = null;
            stop = _runCts;
            _runCts = null;
        }
        SafeCancel(stop);
    }

    private void Start(CancellationTokenSource cts)
    {
        Task task;
        try { task = run(cts.Token); }
        catch (Exception e) { task = Task.FromException(e); }
        task.ContinueWith(t =>
        {
            _ = t.Exception; // observed, never rethrown
            lock (_gate)
            {
                if (_runCts == cts) _runCts = null;
            }
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private sealed partial class Hold(ScreenLease owner) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0) owner.Release();
        }
    }
}

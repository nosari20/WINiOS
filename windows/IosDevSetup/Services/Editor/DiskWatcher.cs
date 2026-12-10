namespace IosDevSetup.Services;

/// <summary>
/// Watches a project folder for files written, created, deleted or renamed, and reports them in one batch
/// once things are quiet for 300 ms (editors and tools write several times per save), or a second after the
/// first change when they never are (a build), on the thread that created the watcher. An empty batch means
/// events were lost (too many at once): check everything.
/// </summary>
public sealed partial class DiskWatcher : IDisposable
{
    private const long QuietMs = 300;
    private const long MaxWaitMs = 1000;

    private readonly FileSystemWatcher _watcher;
    private readonly Action<IReadOnlyCollection<string>> _changed;
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private readonly Timer _timer;
    private readonly HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private bool _lost;
    private long? _firstAt;  // Environment.TickCount64 of the batch's first event

    public DiskWatcher(string root, Action<IReadOnlyCollection<string>> changed)
    {
        Root = root;
        _changed = changed;
        _timer = new Timer(_ => Flush());
        _watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            InternalBufferSize = 64 * 1024,
        };
        _watcher.Changed += (_, e) => Add(e.FullPath);
        _watcher.Created += (_, e) => Add(e.FullPath);
        _watcher.Deleted += (_, e) => Add(e.FullPath);
        _watcher.Renamed += (_, e) => { Add(e.OldFullPath); Add(e.FullPath); };
        _watcher.Error += (_, _) => Lost();
        _watcher.EnableRaisingEvents = true;
    }

    public string Root { get; }

    internal void Add(string path)
    {
        lock (_gate)
        {
            _paths.Add(path);
            Arm();
        }
    }

    internal void Lost()
    {
        lock (_gate)
        {
            _lost = true;
            Arm();
        }
    }

    /// <summary>Due after 300 ms of quiet, but never later than a second after the batch's first event. Under _gate.</summary>
    private void Arm()
    {
        var now = Environment.TickCount64;
        _firstAt ??= now;
        var due = Math.Clamp(MaxWaitMs - (now - _firstAt.Value), 0, QuietMs);
        _timer.Change(TimeSpan.FromMilliseconds(due), Timeout.InfiniteTimeSpan);
    }

    private void Flush()
    {
        string[] paths;
        lock (_gate)
        {
            _firstAt = null;
            if (_paths.Count == 0 && !_lost) return;
            paths = _lost ? [] : [.. _paths];
            _paths.Clear();
            _lost = false;
        }
        if (_context != null) _context.Post(_ => _changed(paths), null);
        else _changed(paths);
    }

    public void Dispose()
    {
        _watcher.Dispose();
        _timer.Dispose();
    }
}

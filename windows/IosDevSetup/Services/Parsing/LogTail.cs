namespace IosDevSetup.Services;

/// <summary>
/// The new entries a following log command prints, in order, each once and whole. The stream reports each entry as
/// it starts; continuation lines of a multi-line message come after, so the newest entry is held back until the next
/// one arrives or nothing has come for a moment (<see cref="Flush"/>). Entries reported before <see cref="Start"/>
/// wait for it, which drops those the command printed from the buffer already (their Id at most the one given).
/// Thread-safe: the stream's reader thread reports, a timer flushes.
/// </summary>
public sealed class LogTail(LogFilter filter, Action<LogEntry> print)
{
    private readonly object _gate = new();
    private readonly List<LogEntry> _early = [];
    private long? _after;          // set by Start
    private LogEntry? _pending;     // the newest entry, which may still grow
    private long _pendingSince;

    /// <summary>Starts printing: entries up to <paramref name="printedUpToId"/> were printed from the buffer.</summary>
    public void Start(long printedUpToId)
    {
        lock (_gate)
        {
            _after = printedUpToId;
            foreach (var entry in _early) Accept(entry, _pendingSince);
            _early.Clear();
        }
    }

    /// <summary>A new entry from the stream (<paramref name="now"/>: a clock in milliseconds).</summary>
    public void OnEntry(LogEntry entry, long now)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            if (_after == null) { _early.Add(entry); _pendingSince = now; return; }
            Accept(entry, now);
        }
    }

    /// <summary>Prints the held-back entry when nothing has come for <paramref name="quietMs"/>.</summary>
    public void Flush(long now, long quietMs)
    {
        lock (_gate)
        {
            if (_pending == null || now - _pendingSince < quietMs) return;
            Print(_pending);
            _pending = null;
        }
    }

    /// <summary>Prints the held-back entry now (the follow is ending).</summary>
    public void FlushAll()
    {
        lock (_gate)
        {
            if (_pending == null) return;
            Print(_pending);
            _pending = null;
        }
    }

    // Under the lock.
    private void Accept(LogEntry entry, long now)
    {
        if (entry.Id <= _after) return;
        if (_pending != null) Print(_pending);
        _pending = entry;
        _pendingSince = now;
    }

    private void Print(LogEntry entry)
    {
        if (filter.Matches(entry)) print(entry);
    }
}

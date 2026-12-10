namespace IosDevSetup.Services;

/// <summary>
/// The newest log entries, up to a capacity: when full, adding drops the oldest. Thread-safe: the stream adds
/// from a background thread while the UI reads. Adding allocates nothing.
/// </summary>
/// <remarks>
/// Entries get Ids 1, 2, 3... in the order they are added; Ids are never reused, not even after
/// <see cref="Clear"/>, and the buffer always holds a run of consecutive Ids (<see cref="FirstId"/> to
/// <see cref="LastId"/>). <see cref="Version"/> goes up on every change, and each entry records the
/// version at which it was added or last grew, so a UI timer can poll cheaply:
/// <code>
/// if (buffer.Version != seen)
/// {
///     changes.Clear();
///     seen = buffer.CopySince(seen, filter, changes);
///     // changes: entries with an Id above the last one shown are new, the others grew (re-render them).
///     // Drop shown entries below buffer.FirstId: they were pushed out.
/// }
/// </code>
/// When the filter changes, start again from <see cref="Snapshot(LogFilter, int, out long)"/>.
/// </remarks>
public sealed class LogBuffer
{
    public const int DefaultCapacity = 50_000;

    private readonly Lock _gate = new();
    private readonly LogEntry?[] _items;
    private int _head;     // slot of the oldest entry
    private int _count;
    private long _lastId;  // Id of the newest entry ever added
    private long _version;

    // Changes to an entry other than the newest break the rule that versions grow with Ids, which lets
    // CopySince stop early; it looks back to the lowest such Id when one happened after the version asked for.
    private long _lateVersion;
    private long _lateMinId = long.MaxValue;

    public LogBuffer(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _items = new LogEntry?[capacity];
    }

    public int Capacity => _items.Length;

    public int Count
    {
        get { lock (_gate) return _count; }
    }

    /// <summary>Goes up on every Add, Changed and Clear. Reading it takes no lock.</summary>
    public long Version => Volatile.Read(ref _version);

    /// <summary>Id of the newest entry ever added (0 before the first). It may have been pushed out or cleared.</summary>
    public long LastId
    {
        get { lock (_gate) return _lastId; }
    }

    /// <summary>Id of the oldest entry held; <see cref="LastId"/> + 1 when the buffer is empty.</summary>
    public long FirstId
    {
        get { lock (_gate) return _lastId - _count + 1; }
    }

    /// <summary>Adds an entry, dropping the oldest if the buffer is full, and returns its new Id.</summary>
    /// <exception cref="ArgumentException">The entry was added before (to this or another buffer).</exception>
    public long Add(LogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            if (entry.Id != 0) throw new ArgumentException("This entry was already added to a buffer.", nameof(entry));
            _items[Slot(_count)] = entry;  // when full, that is the oldest entry's slot
            if (_count < _items.Length) _count++;
            else if (++_head == _items.Length) _head = 0;
            entry.Id = ++_lastId;
            entry.Version = NextVersion();
            return entry.Id;
        }
    }

    /// <summary>
    /// Records that an entry in the buffer grew (a continuation line, see <see cref="LogLineParser.Feed"/>),
    /// so pollers see it. Ignored for an entry that isn't held any more.
    /// </summary>
    public void Changed(LogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            var first = _lastId - _count + 1;
            if (entry.Id < first || entry.Id > _lastId || _items[Slot((int)(entry.Id - first))] != entry) return;
            entry.Version = NextVersion();
            if (entry.Id != _lastId)
            {
                _lateVersion = entry.Version;
                _lateMinId = Math.Min(_lateMinId, entry.Id);
            }
        }
    }

    /// <summary>Adds a new entry or records a grown one, as <see cref="LogLineParser.Feed"/> reported.</summary>
    public void Apply(LogFeedResult result)
    {
        if (result.Entry == null) return;
        if (result.Kind == LogFeedKind.New) Add(result.Entry);
        else if (result.Kind == LogFeedKind.Continued) Changed(result.Entry);
    }

    /// <summary>The newest <paramref name="max"/> entries that match the filter (null: all), oldest first.</summary>
    public List<LogEntry> Snapshot(LogFilter? filter, int max = int.MaxValue) => Snapshot(filter, max, out _);

    /// <summary>
    /// The newest <paramref name="max"/> entries that match the filter (null: all), oldest first, and the
    /// <see cref="Version"/> they reflect (pass it to <see cref="CopySince"/> next).
    /// </summary>
    public List<LogEntry> Snapshot(LogFilter? filter, int max, out long version)
    {
        var result = new List<LogEntry>();
        lock (_gate)
        {
            version = _version;
            for (var i = _count - 1; i >= 0 && result.Count < max; i--)
            {
                var entry = _items[Slot(i)]!;
                if (filter == null || filter.Matches(entry)) result.Add(entry);
            }
        }
        result.Reverse();
        return result;
    }

    /// <summary>
    /// Appends to <paramref name="into"/>, oldest first, the entries that match the filter (null: all) and were
    /// added or grew after <paramref name="sinceVersion"/>, and returns the current <see cref="Version"/> to
    /// pass next time. Its cost is the number of such entries, not the size of the buffer. An entry that grew
    /// may match only now, so it may not be shown yet.
    /// </summary>
    public long CopySince(long sinceVersion, LogFilter? filter, List<LogEntry> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        lock (_gate)
        {
            var start = into.Count;
            var floorId = _lateVersion > sinceVersion ? _lateMinId : long.MaxValue;
            for (var i = _count - 1; i >= 0; i--)
            {
                var entry = _items[Slot(i)]!;
                if (entry.Version > sinceVersion)
                {
                    if (filter == null || filter.Matches(entry)) into.Add(entry);
                }
                else if (entry.Id <= floorId) break;
            }
            into.Reverse(start, into.Count - start);
            return _version;
        }
    }

    /// <summary>Removes every entry. Ids carry on from where they were.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            Array.Clear(_items);
            _head = 0;
            _count = 0;
            _lateVersion = 0;
            _lateMinId = long.MaxValue;
            NextVersion();
        }
    }

    // Slot of the entry at position index (0 = oldest). Called under the lock.
    private int Slot(int index)
    {
        var slot = _head + index;
        return slot >= _items.Length ? slot - _items.Length : slot;
    }

    private long NextVersion()
    {
        var version = _version + 1;
        Volatile.Write(ref _version, version);
        return version;
    }
}

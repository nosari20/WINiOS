namespace IosDevSetup.Services;

/// <summary>
/// Who holds the device log stream, and what it streams: all processes when any holder asked for them (a null
/// app), else the app of the most recent holder (with its extensions). Not thread-safe: the stream calls it under
/// its own lock.
/// </summary>
public sealed class LogHolds
{
    private readonly List<Holder> _holders = [];   // oldest first

    /// <summary>One hold; pass it back to <see cref="Remove"/>.</summary>
    public sealed class Holder(string? app)
    {
        public string? App => app;
    }

    /// <summary>Someone holds the stream: it should run.</summary>
    public bool Held => _holders.Count > 0;

    /// <summary>The app the stream is limited to; null for all processes (or when no one holds it).</summary>
    public string? Filter =>
        _holders.Count == 0 || _holders.Any(h => h.App == null) ? null : _holders[^1].App;

    /// <summary>Takes a hold for <paramref name="app"/> (null: all processes).</summary>
    public Holder Add(string? app)
    {
        var holder = new Holder(string.IsNullOrEmpty(app) ? null : app);
        _holders.Add(holder);
        return holder;
    }

    /// <summary>Releases a hold; false when it was released before.</summary>
    public bool Remove(Holder holder) => _holders.Remove(holder);
}

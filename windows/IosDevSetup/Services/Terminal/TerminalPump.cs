namespace IosDevSetup.Services.Terminal;

/// <summary>
/// Moves the terminals' output to the page in bounded slices, with flow control. Per terminal, a drain sends at most
/// <see cref="Budget"/> chars, and nothing while the page holds <see cref="Watermark"/> chars it hasn't acknowledged
/// (the page acknowledges what xterm.js has parsed, with <c>ack</c> messages). xterm.js queues whatever it is given
/// and drops output past 50 M pending chars; held back here instead, the output fills up, its reader stops reading
/// and the shell slows down. Used on the UI thread only. No UI types, so the tests can use it.
/// </summary>
public sealed class TerminalPump
{
    /// <summary>Chars per terminal per drain.</summary>
    public const int Budget = 65536;

    /// <summary>Chars sent to a terminal and not yet acknowledged by the page, past which it gets no more.</summary>
    public const int Watermark = 524288;

    private readonly Action<string, string> _send;
    private readonly int _budget;
    private readonly int _watermark;
    private readonly List<Entry> _terminals = [];

    private sealed class Entry(string id, TerminalOutput output)
    {
        public string Id { get; } = id;
        public TerminalOutput Output { get; } = output;
        /// <summary>Sent to the page and not yet acknowledged.</summary>
        public long Unacked { get; set; }
    }

    /// <param name="send">Posts a terminal's output to the page: (terminal id, text).</param>
    public TerminalPump(Action<string, string> send, int budget = Budget, int watermark = Watermark)
    {
        _send = send;
        _budget = budget;
        _watermark = watermark;
    }

    /// <summary>Starts moving this terminal's output.</summary>
    public void Add(string id, TerminalOutput output)
    {
        if (_terminals.Exists(t => t.Id == id)) return;
        _terminals.Add(new Entry(id, output));
    }

    /// <summary>The terminal closed: forgets it and what the page held of it.</summary>
    public void Remove(string id) => _terminals.RemoveAll(t => t.Id == id);

    /// <summary>The page wrote this many more chars of the terminal's output. Unknown (closed) terminals are ignored;
    /// an ack can't open more room than was sent.</summary>
    public void Acked(string id, int chars)
    {
        if (_terminals.Find(t => t.Id == id) is { } t) t.Unacked = Math.Max(0, t.Unacked - chars);
    }

    /// <summary>The page was loaded again: it holds nothing.</summary>
    public void Reset()
    {
        foreach (var t in _terminals) t.Unacked = 0;
    }

    /// <summary>Sends each terminal up to one budget of its output, as far as the page has room for it.</summary>
    public void Drain()
    {
        foreach (var t in _terminals)
        {
            var room = _watermark - t.Unacked;
            if (room > 0) Send(t, (int)Math.Min(_budget, room));
        }
    }

    /// <summary>Sends everything left of a terminal whose shell has ended, whatever the page holds, so that the exit
    /// line the caller posts next comes after it. Bounded: the reader is done, so this is at most the output's limit.
    /// Still counted, like any output.</summary>
    public void DrainAll(string id)
    {
        if (_terminals.Find(t => t.Id == id) is not { } t) return;
        while (Send(t, _budget) > 0) { }
    }

    /// <summary>Sends up to <paramref name="max"/> chars of the terminal's output (one more to keep a surrogate pair
    /// whole); returns how many it sent.</summary>
    private int Send(Entry t, int max)
    {
        var sent = 0;
        while (sent < max)
        {
            var text = t.Output.Take(max - sent);
            if (text.Length == 0) break;
            _send(t.Id, text);
            t.Unacked += text.Length;
            sent += text.Length;
        }
        return sent;
    }
}

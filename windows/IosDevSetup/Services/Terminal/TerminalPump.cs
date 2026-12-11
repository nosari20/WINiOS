namespace IosDevSetup.Services.Terminal;

/// <summary>
/// Moves the terminals' output to the page in bounded slices, with flow control. Per terminal, a drain sends at most
/// <see cref="Budget"/> chars, and nothing while the page holds <see cref="Watermark"/> chars it hasn't acknowledged
/// (the page acknowledges what xterm.js has parsed, with <c>ack</c> messages). xterm.js queues whatever it is given
/// and drops output past 50 M pending chars; held back here instead, the output fills up, its reader stops reading
/// and the shell slows down.
/// <para>New output on an idle pump asks for a drain at once (<c>wake</c>), so an echo doesn't wait for a timer tick;
/// while output is left to send, <see cref="Drain"/> says so and the caller drains again on its next tick, and no
/// further wakes are posted meanwhile.</para>
/// Used on the UI thread, except that output arrives on the sessions' reader threads. No UI types, so the tests can
/// use it.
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
    private readonly Action? _wake;
    private readonly Action _onAvailable;
    // 1 while the UI side will look at the output soon (a wake is posted, the caller drains again on its next tick, or
    // it holds); 0 when idle, so the next output posts a wake. Also set from the reader threads.
    private int _busy;

    private sealed class Entry(string id, TerminalOutput output)
    {
        public string Id { get; } = id;
        public TerminalOutput Output { get; } = output;
        /// <summary>Sent to the page and not yet acknowledged.</summary>
        public long Unacked { get; set; }
    }

    /// <param name="send">Posts a terminal's output to the page: (terminal id, text).</param>
    /// <param name="wake">Posts a drain to the UI thread; called from any thread.</param>
    public TerminalPump(Action<string, string> send, Action? wake = null, int budget = Budget, int watermark = Watermark)
    {
        _send = send;
        _wake = wake;
        _budget = budget;
        _watermark = watermark;
        _onAvailable = Signal;
    }

    /// <summary>Starts moving this terminal's output.</summary>
    public void Add(string id, TerminalOutput output)
    {
        if (_terminals.Exists(t => t.Id == id)) return;
        _terminals.Add(new Entry(id, output));
        output.Available += _onAvailable;
        if (output.Pending > 0) Signal(); // printed before it was added
    }

    /// <summary>The terminal closed: forgets it and what the page held of it.</summary>
    public void Remove(string id)
    {
        foreach (var t in _terminals.FindAll(t => t.Id == id)) t.Output.Available -= _onAvailable;
        _terminals.RemoveAll(t => t.Id == id);
    }

    /// <summary>The page wrote this many more chars of the terminal's output. Unknown (closed) terminals are ignored;
    /// an ack can't open more room than was sent.</summary>
    public void Acked(string id, int chars)
    {
        if (_terminals.Find(t => t.Id == id) is not { } t) return;
        t.Unacked = Math.Max(0, t.Unacked - chars);
        if (CanSend(t)) Signal(); // it was held back: there is room again
    }

    /// <summary>The page was loaded again: it holds nothing.</summary>
    public void Reset()
    {
        foreach (var t in _terminals) t.Unacked = 0;
    }

    /// <summary>The caller won't drain for now (the page isn't up): output wakes nobody until it drains again.</summary>
    public void Hold() => Interlocked.Exchange(ref _busy, 1);

    /// <summary>Sends each terminal up to one budget of its output, as far as the page has room for it. True when
    /// output is left that could be sent: drain again on the next tick. False when there is none (or the page has no
    /// room for it): the pump is idle, and new output or an ack wakes it.</summary>
    public bool Drain()
    {
        foreach (var t in _terminals)
        {
            var room = _watermark - t.Unacked;
            if (room > 0) Send(t, (int)Math.Min(_budget, room));
        }
        if (AnyToSend()) { Interlocked.Exchange(ref _busy, 1); return true; }
        Interlocked.Exchange(ref _busy, 0);
        // Output that came in after that look found the pump busy and woke nobody: look once more.
        return AnyToSend() && Interlocked.Exchange(ref _busy, 1) == 0;
    }

    private bool CanSend(Entry t) => t.Unacked < _watermark && t.Output.Pending > 0;

    private bool AnyToSend() => _terminals.Exists(CanSend);

    /// <summary>New output (on a reader thread) or room again: posts one drain unless one is coming anyway. Never
    /// throws or blocks.</summary>
    private void Signal()
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0) return;
        try { _wake?.Invoke(); }
        catch (Exception) { Interlocked.Exchange(ref _busy, 0); } // nobody will come: let the next output try again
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

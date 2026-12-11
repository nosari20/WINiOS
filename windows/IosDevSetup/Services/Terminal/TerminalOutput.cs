using System.Text;

namespace IosDevSetup.Services.Terminal;

/// <summary>
/// Decoded shell output waiting for the display. The reader thread appends raw bytes; the UI side takes
/// bounded slices. <see cref="Append"/> says when too much is pending so the reader can stop reading
/// (back-pressure onto the pseudo-console). Slices never end inside a surrogate pair.
/// </summary>
public sealed class TerminalOutput
{
    readonly object _lock = new();
    readonly StringBuilder _pending = new();
    readonly Decoder _decoder = new UTF8Encoding(false).GetDecoder();
    readonly int _max;

    public TerminalOutput(int maxPending = 262144) => _max = maxPending;

    /// <summary>Raised (on the appending thread) when new text has been added.</summary>
    public event Action? Available;

    /// <summary>Chars waiting to be taken.</summary>
    public int Pending { get { lock (_lock) return _pending.Length; } }

    /// <summary>Adds output; false once the pending text has reached the limit.</summary>
    public bool Append(ReadOnlySpan<byte> utf8)
    {
        bool room, added;
        lock (_lock)
        {
            var chars = new char[_decoder.GetCharCount(utf8, false)];
            var n = _decoder.GetChars(utf8, chars, false);
            _pending.Append(chars, 0, n);
            added = n > 0;
            room = _pending.Length < _max;
        }
        if (added) Available?.Invoke();
        return room;
    }

    /// <summary>Removes and returns up to <paramref name="max"/> chars (one more if that keeps a surrogate pair whole).</summary>
    public string Take(int max = 65536)
    {
        lock (_lock)
        {
            var n = Math.Min(max, _pending.Length);
            if (n > 0 && n < _pending.Length && char.IsHighSurrogate(_pending[n - 1]))
                n = n > 1 ? n - 1 : 2;
            var s = _pending.ToString(0, n);
            _pending.Remove(0, n);
            Monitor.PulseAll(_lock);
            return s;
        }
    }

    /// <summary>True once pending text is below the limit; waits up to <paramref name="timeout"/> for that.</summary>
    public bool WaitForRoom(TimeSpan timeout)
    {
        var end = DateTime.UtcNow + timeout;
        lock (_lock)
        {
            while (_pending.Length >= _max)
            {
                var left = end - DateTime.UtcNow;
                if (left <= TimeSpan.Zero) return false;
                Monitor.Wait(_lock, left);
            }
            return true;
        }
    }
}

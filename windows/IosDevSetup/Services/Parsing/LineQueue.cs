using System.Threading.Channels;

namespace IosDevSetup.Services;

/// <summary>
/// One command-line connection's outgoing lines. <see cref="Send"/> queues a line and never waits: the
/// UI thread and the device log's reader call it, and a client that stops reading (a selection in the
/// console, a paused pipeline) must not freeze them. One task writes the lines, in order. When the
/// client has fallen <c>capacity</c> lines behind, the connection ends (<see cref="Ended"/>) rather than
/// lines being dropped: a follow then ends as if the client went away.
/// </summary>
public sealed class LineQueue
{
    /// <summary>Lines the client may fall behind: more than a whole device log snapshot (50,000 entries).</summary>
    public const int DefaultCapacity = 100_000;

    private const int Open = 0, Completing = 1, Over = 2;

    private readonly Channel<string> _lines;
    private readonly TextWriter _writer;
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task _drain;
    private int _state = Open;

    /// <param name="writer">The connection; flushed whenever the queue is empty. Its async writes should honour
    /// cancellation, so a stalled write can be given up.</param>
    public LineQueue(TextWriter writer, int capacity = DefaultCapacity)
    {
        _writer = writer;
        _lines = Channel.CreateBounded<string>(new BoundedChannelOptions(capacity) { SingleReader = true });
        _drain = Task.Run(DrainAsync);
    }

    /// <summary>Completes (its continuations on another thread) when the connection can take no more lines:
    /// a write failed, or the client fell too far behind.</summary>
    public Task Ended => _ended.Task;

    /// <summary>Queues a line; never waits. Ignored once the queue is completed or the connection ended.</summary>
    public void Send(string line)
    {
        if (_lines.Writer.TryWrite(line)) return;
        // Full, or completed (by CompleteAsync: ignore; by End: already over).
        if (Volatile.Read(ref _state) == Open) End();
    }

    /// <summary>No more lines: waits until every queued line is written, or the connection ended.</summary>
    public async Task CompleteAsync()
    {
        Interlocked.CompareExchange(ref _state, Completing, Open);
        _lines.Writer.TryComplete();
        await Task.WhenAny(_drain, Ended);
    }

    private async Task DrainAsync()
    {
        try
        {
            await foreach (var line in _lines.Reader.ReadAllAsync(_stop.Token))
            {
                await _writer.WriteLineAsync(line.AsMemory(), _stop.Token);
                if (_lines.Reader.Count == 0) await _writer.FlushAsync(_stop.Token);
            }
        }
        catch (Exception)
        {
            End();   // broken, closed, disposed or given up: the connection is over
        }
    }

    private void End()
    {
        if (Interlocked.Exchange(ref _state, Over) == Over) return;
        _lines.Writer.TryComplete();
        _ended.TrySetResult();
        try { _stop.Cancel(); } catch (AggregateException) { }   // a writer's cancellation callback failed
    }
}

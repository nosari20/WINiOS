using System.Text;
using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class LineQueueTests
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(5);

    /// <summary>A connection whose reader can stop reading: writes wait for Release (or cancellation).</summary>
    private sealed class StalledWriter(bool honoursCancellation = true, bool fails = false) : TextWriter
    {
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly object _gate = new();
        public readonly List<string> Lines = [];
        public readonly TaskCompletionSource FirstWrite = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override Encoding Encoding => Encoding.UTF8;
        public void Release() => _released.TrySetResult();
        public string[] Written { get { lock (_gate) return [.. Lines]; } }

        public override async Task WriteLineAsync(ReadOnlyMemory<char> buffer, CancellationToken ct = default)
        {
            FirstWrite.TrySetResult();
            if (fails) throw new IOException("Pipe is broken.");
            try { await (honoursCancellation ? _released.Task.WaitAsync(ct) : _released.Task); }
            catch (OperationCanceledException) { Cancelled.TrySetResult(); throw; }
            lock (_gate) Lines.Add(buffer.ToString());
        }

        public override Task FlushAsync(CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class Recorder : TextWriter
    {
        public readonly List<string> Lines = [];
        public override Encoding Encoding => Encoding.UTF8;
        public override Task WriteLineAsync(ReadOnlyMemory<char> buffer, CancellationToken ct = default)
        {
            Lines.Add(buffer.ToString());
            return Task.CompletedTask;
        }
        public override Task FlushAsync(CancellationToken ct) => Task.CompletedTask;
    }

    [Fact]
    public async Task Lines_are_written_in_order_and_the_last_one_before_completion_ends()
    {
        var writer = new Recorder();
        var queue = new LineQueue(writer);
        for (var i = 0; i < 1000; i++) queue.Send("L\t" + i);
        queue.Send("E\t0");
        await queue.CompleteAsync().WaitAsync(Soon);
        Assert.Equal(1001, writer.Lines.Count);
        Assert.Equal("L\t0", writer.Lines[0]);
        Assert.Equal("L\t999", writer.Lines[999]);
        Assert.Equal("E\t0", writer.Lines[^1]);
        Assert.False(queue.Ended.IsCompleted);
    }

    [Fact]
    public async Task Sending_never_waits_for_a_reader_that_stopped_reading()
    {
        var writer = new StalledWriter();
        var queue = new LineQueue(writer, capacity: 1000);
        queue.Send("first");
        await writer.FirstWrite.Task.WaitAsync(Soon);
        var sending = Task.Run(() => { for (var i = 0; i < 1000; i++) queue.Send("L\t" + i); });
        await sending.WaitAsync(Soon);   // a blocking send would hang here
        Assert.False(queue.Ended.IsCompleted);   // under the limit: nothing lost
        writer.Release();
        await queue.CompleteAsync().WaitAsync(Soon);
        Assert.Equal(1001, writer.Written.Length);
        Assert.Equal("L\t999", writer.Written[^1]);
    }

    [Fact]
    public async Task A_full_queue_ends_the_connection_rather_than_dropping_lines()
    {
        var writer = new StalledWriter();
        var queue = new LineQueue(writer, capacity: 3);
        queue.Send("first");
        await writer.FirstWrite.Task.WaitAsync(Soon);
        for (var i = 0; i < 3; i++) queue.Send("L\t" + i);
        Assert.False(queue.Ended.IsCompleted);
        queue.Send("one too many");
        await queue.Ended.WaitAsync(Soon);
        await queue.CompleteAsync().WaitAsync(Soon);
        await writer.Cancelled.Task.WaitAsync(Soon);   // the stalled write was given up
        Assert.Empty(writer.Written);
    }

    [Fact]
    public async Task Completion_does_not_wait_on_a_write_that_ignores_cancellation_once_the_connection_ended()
    {
        var writer = new StalledWriter(honoursCancellation: false);
        var queue = new LineQueue(writer, capacity: 1);
        queue.Send("first");
        await writer.FirstWrite.Task.WaitAsync(Soon);
        queue.Send("queued");
        queue.Send("overflow");
        await queue.Ended.WaitAsync(Soon);
        await queue.CompleteAsync().WaitAsync(Soon);
        writer.Release();
    }

    [Fact]
    public async Task A_failed_write_ends_the_connection()
    {
        var queue = new LineQueue(new StalledWriter(fails: true));
        queue.Send("L\tx");
        await queue.Ended.WaitAsync(Soon);
        await queue.CompleteAsync().WaitAsync(Soon);
    }

    // --no-wait: the command goes on sending after the answer: those lines are dropped quietly.
    [Fact]
    public async Task Lines_sent_after_completion_are_ignored()
    {
        var writer = new Recorder();
        var queue = new LineQueue(writer, capacity: 1);
        queue.Send("E\t0");
        await queue.CompleteAsync().WaitAsync(Soon);
        queue.Send("late");
        queue.Send("later");
        Assert.False(queue.Ended.IsCompleted);
        Assert.Equal(["E\t0"], writer.Lines);
    }
}

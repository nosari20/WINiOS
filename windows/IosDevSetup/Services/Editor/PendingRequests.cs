namespace IosDevSetup.Services;

/// <summary>
/// Requests to the editor page that wait for its answer (the text of some tabs): each gets an id, and its
/// task ends with the answer, or with null when the page doesn't answer in time.
/// </summary>
public sealed class PendingRequests
{
    private readonly Dictionary<int, TaskCompletionSource<IReadOnlyDictionary<string, string>?>> _waiting = [];
    private readonly object _gate = new();
    private int _next;

    public (int Id, Task<IReadOnlyDictionary<string, string>?> Result) Start(TimeSpan timeout)
    {
        var source = new TaskCompletionSource<IReadOnlyDictionary<string, string>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        int id;
        lock (_gate)
        {
            id = ++_next;
            _waiting[id] = source;
        }
        _ = Task.Delay(timeout).ContinueWith(_ => Finish(id, null), TaskScheduler.Default);
        return (id, source.Task);
    }

    /// <summary>The page's answer; unknown, late or repeated answers are ignored.</summary>
    public void Complete(int id, IReadOnlyDictionary<string, string> texts) => Finish(id, texts);

    private void Finish(int id, IReadOnlyDictionary<string, string>? texts)
    {
        TaskCompletionSource<IReadOnlyDictionary<string, string>?>? source;
        lock (_gate)
        {
            if (!_waiting.Remove(id, out source)) return;
        }
        source.TrySetResult(texts);
    }
}

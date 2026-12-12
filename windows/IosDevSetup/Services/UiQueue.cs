using Microsoft.UI.Dispatching;

namespace IosDevSetup.Services;

/// <summary>TryEnqueue through <see cref="Guarded"/>: an exception in the callback goes to errors.log
/// instead of ending the app.</summary>
public static class UiQueue
{
    public static bool Post(this DispatcherQueue queue, Action callback) =>
        queue.TryEnqueue(() => Guarded.Run(callback));

    public static bool Post(this DispatcherQueue queue, DispatcherQueuePriority priority, Action callback) =>
        queue.TryEnqueue(priority, () => Guarded.Run(callback));

    /// <summary>For an async callback: its exceptions after an await are reported too.</summary>
    public static bool Post(this DispatcherQueue queue, Func<Task> callback) =>
        queue.TryEnqueue(() => _ = Guarded.RunAsync(callback));
}

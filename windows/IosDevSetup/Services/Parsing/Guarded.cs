namespace IosDevSetup.Services;

/// <summary>Runs code that the UI thread's queue calls (queued callbacks, timer ticks) so an exception in it
/// is reported instead of thrown. WinUI doesn't pass those exceptions to Application.UnhandledException:
/// thrown, they end the process with 0xc000027b and nothing in errors.log.</summary>
public static class Guarded
{
    /// <summary>Where exceptions go when Run is given no report. The app sets it to its error log.</summary>
    public static Action<Exception>? Report { get; set; }

    /// <summary>Set when the window closes: from then on nothing runs. The queue still delivers ticks and
    /// callbacks until the process ends, and the controls they would touch are gone (a tick of the device
    /// log's timer then threw E_UNEXPECTED from ToggleButton.IsChecked).</summary>
    public static volatile bool Ended;

    public static void Run(Action body, Action<Exception>? report = null)
    {
        if (Ended) return;
        try { body(); }
        catch (Exception ex)
        {
            try { (report ?? Report)?.Invoke(ex); }
            catch (Exception) { } // a failing report must not bring the exception back
        }
    }

    /// <summary>The same for an async body: an exception after an await would otherwise be rethrown on the
    /// UI thread's queue, with the same end.</summary>
    public static async Task RunAsync(Func<Task> body, Action<Exception>? report = null)
    {
        if (Ended) return;
        try { await body(); }
        catch (Exception ex)
        {
            try { (report ?? Report)?.Invoke(ex); }
            catch (Exception) { }
        }
    }
}

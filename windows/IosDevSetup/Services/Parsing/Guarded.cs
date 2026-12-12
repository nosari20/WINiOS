namespace IosDevSetup.Services;

/// <summary>Runs code that the UI thread's queue calls (queued callbacks, timer ticks) so an exception in it
/// is reported instead of thrown. WinUI doesn't pass those exceptions to Application.UnhandledException:
/// thrown, they end the process with 0xc000027b and nothing in errors.log.</summary>
public static class Guarded
{
    /// <summary>Where exceptions go when Run is given no report. The app sets it to its error log.</summary>
    public static Action<Exception>? Report { get; set; }

    public static void Run(Action body, Action<Exception>? report = null)
    {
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
        try { await body(); }
        catch (Exception ex)
        {
            try { (report ?? Report)?.Invoke(ex); }
            catch (Exception) { }
        }
    }
}

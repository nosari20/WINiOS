using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

/// <summary>
/// The app's one device log stream (pymobiledevice3 syslog live, or idevicesyslog without it, as root in WSL) and its
/// buffer. Holders keep it running, like the screen server: the Device log tab while it is started, a following log
/// command, and the latest command-line run or launch. It streams one app and its extensions, or all processes
/// (<see cref="LogHolds.Filter"/>); when that changes, the stream restarts and the buffer stays. It stops with the last
/// hold, or by itself when the tool ends (a new hold starts it again). Thread-safe; <see cref="Entry"/> and
/// <see cref="RunningChanged"/> are raised on any thread.
/// </summary>
public sealed partial class DeviceLogStream
{
    private const string Pymobiledevice3 = "/opt/pymobiledevice3/bin/pymobiledevice3";

    public static DeviceLogStream Shared { get; } = new();

    private readonly object _gate = new();
    private readonly LogHolds _holds = new();
    private CancellationTokenSource? _run;   // the current run; null when stopped
    private string? _app;                    // what the current run streams (null: all processes)
    private bool _shutdown;

    private DeviceLogStream() { }

    /// <summary>The entries, kept across restarts (Clear empties it).</summary>
    public LogBuffer Buffer { get; } = new();

    public bool Running { get { lock (_gate) return _run != null; } }

    /// <summary>The app the running stream is limited to (with its extensions); null for all processes or when stopped.</summary>
    public string? App { get { lock (_gate) return _run != null ? _app : null; } }

    /// <summary>A new entry, once it is in the buffer (continuation lines are added to it afterwards). Reader thread.</summary>
    public event Action<LogEntry>? Entry;

    /// <summary>The stream started or stopped (not raised for a restart). Any thread.</summary>
    public event Action? RunningChanged;

    /// <summary>Holds the stream for <paramref name="appName"/> and its extensions (null: all processes), starting it,
    /// or restarting it with the new filter, as needed. Dispose the result to release it (once).</summary>
    public IDisposable Hold(string? appName)
    {
        LogHolds.Holder holder;
        lock (_gate) holder = _holds.Add(appName);
        Update();
        return new Release(this, holder);
    }

    /// <summary>Stops the stream for good (app exit), whoever holds it.</summary>
    public void Shutdown()
    {
        CancellationTokenSource? stop;
        lock (_gate)
        {
            _shutdown = true;
            stop = _run;
            _run = null;
        }
        if (stop == null) return;
        Cancel(stop);
        RunningChanged?.Invoke();
    }

    private sealed partial class Release(DeviceLogStream stream, LogHolds.Holder holder) : IDisposable
    {
        public void Dispose()
        {
            bool removed;
            lock (stream._gate) removed = stream._holds.Remove(holder);
            if (removed) stream.Update();
        }
    }

    /// <summary>Makes the run match the holders: none, the same filter, or a new run (the old one is stopped).</summary>
    private void Update()
    {
        CancellationTokenSource? old = null, start = null;
        string? app;
        bool changed;
        lock (_gate)
        {
            var wasRunning = _run != null;
            app = _holds.Filter;
            if (!_holds.Held || _shutdown)
            {
                old = _run;
                _run = null;
            }
            else if (_run == null || app != _app)
            {
                old = _run;
                start = _run = new CancellationTokenSource();
                _app = app;
            }
            changed = wasRunning != (_run != null);
        }
        if (old != null) Cancel(old);
        if (start != null) _ = RunAsync(start, app);
        if (changed) RunningChanged?.Invoke();
    }

    private static void Cancel(CancellationTokenSource cts)
    {
        try { cts.Cancel(); }
        catch (ObjectDisposedException) { }   // that run already ended
    }

    private async Task RunAsync(CancellationTokenSource cts, string? app)
    {
        var parser = new LogLineParser();
        var feed = new object();   // stdout and stderr are read on two threads; the parser takes one line at a time
        try
        {
            await Wsl.RunAsync(AppState.Current.Settings.Distro, Command(app), line =>
            {
                lock (feed)
                {
                    var result = parser.Feed(line);
                    Buffer.Apply(result);
                    // In order, one line at a time: a follower sees entries as the buffer got them.
                    if (result.IsNew) Entry?.Invoke(result.Entry!);
                }
            }, user: "root", cancellationToken: cts.Token).ConfigureAwait(false);
        }
        finally
        {
            bool ended;
            lock (_gate)
            {
                // Still the current run: it ended by itself (the tool quit). A replaced or stopped run says nothing.
                ended = _run == cts;
                if (ended) _run = null;
            }
            cts.Dispose();
            if (ended) RunningChanged?.Invoke();
        }
    }

    /// <summary>The stream's command: the app and its extensions, or every process (null).</summary>
    private static string Command(string? app)
    {
        if (AppState.Current.Status?.LauncherInstalled == true)
        {
            // The app and its extensions (a broadcast or widget extension runs as "<App>Broadcast"...):
            // processes whose name starts with the product name. The regex applies to the whole line,
            // "date time Process{image}[pid] <Level>: message". Other names: that process only.
            var processes = app == null ? ""
                : PlainNameRegex().IsMatch(app) ? " -e " + Wsl.Quote($@"^\S+ \S+ {app}[A-Za-z0-9_]*[\[{{]")
                : " --process-name " + Wsl.Quote(app);
            return "export USBMUXD_SOCKET_ADDRESS=/var/run/usbmuxd NO_COLOR=1 TERM=dumb; " +
                   $"exec {Pymobiledevice3} syslog live{processes}";
        }
        // Without pymobiledevice3: idevicesyslog, filtered here by process name.
        return "exec idevicesyslog --no-colors" + (app != null ? " --process " + Wsl.Quote(app) : "");
    }

    [GeneratedRegex("^[A-Za-z0-9_]+$")]
    private static partial Regex PlainNameRegex();
}

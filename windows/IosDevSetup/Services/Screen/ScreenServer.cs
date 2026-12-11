using System.Diagnostics;
using System.Net;
using IosDevSetup.Models;

namespace IosDevSetup.Services.Screen;

/// <summary>What the shared screen server is doing.</summary>
public enum ScreenServerKind { Stopped, Preparing, Starting, Ready, Failed }

/// <summary>
/// The shared screen server's state. <see cref="Port"/> and <see cref="Password"/> belong to the current run (0 and
/// "" without one); the password goes to the page in the init message and nowhere else. <see cref="Message"/> says
/// why it failed.
/// </summary>
public sealed record ScreenServerState(ScreenServerKind Kind, int Port, string Password, string? Message)
{
    public static ScreenServerState Stopped { get; } = new(ScreenServerKind.Stopped, 0, "", null);

    public static ScreenServerState Failed(string message) => new(ScreenServerKind.Failed, 0, "", message);

    /// <summary>Without the password (a record would print every property).</summary>
    public override string ToString() => $"{Kind} (port {Port})" + (Message is null ? "" : ": " + Message);
}

/// <summary>
/// The app's one screen server: pymobiledevice3's serve-web for the selected device (device-tools.sh screen, run as
/// root in WSL) on a free loopback port, with a new password each run. Views hold it while they are on screen: it
/// starts with the first hold and stops 15 s after the last (<see cref="ScreenLease"/>), restarts when the device
/// changes, and stops at once on <see cref="Shutdown"/> (app exit). Stopping a run kills wsl.exe, and pymobiledevice3
/// with it (the script execs it). Thread-safe; <see cref="Changed"/> is raised on any thread.
/// </summary>
public sealed class ScreenServer
{
    private const string NoDevice = "No device";
    private const string OldIos = "Device needs iOS 27 or later";
    private const string NoLauncher = "pymobiledevice3 isn't installed (Environment > Build tools).";

    private static readonly TimeSpan Linger = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan PollEvery = TimeSpan.FromMilliseconds(500);
    /// <summary>serve-web answering /codec, after the last line of the mount.</summary>
    private static readonly TimeSpan AnswerLimit = TimeSpan.FromSeconds(30);
    /// <summary>The script's look for a mounted image (its own timeout), before serve-web when nothing is mounted.</summary>
    private static readonly TimeSpan CheckLimit = TimeSpan.FromSeconds(30);
    /// <summary>The mount, between its lines (the script's own auto-mount timeout).</summary>
    private static readonly TimeSpan MountLimit = TimeSpan.FromSeconds(300);
    /// <summary>How long <see cref="Shutdown"/> waits for a stopped run (its kill, then up to 3 s for its output).</summary>
    private static readonly TimeSpan StopWait = TimeSpan.FromSeconds(4);

    private static readonly Action<string> Log = Output.To(Output.Screen);

    // Loopback only, so never through a proxy; each try is short.
    private static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(5) };

    public static ScreenServer Shared { get; } = new();

    private readonly object _gate = new();
    private readonly ScreenLease _lease;
    private readonly List<Task> _runs = [];   // runs not finished yet, a stopped one included
    private ScreenServerState _state = ScreenServerState.Stopped;
    private long _run;          // the newest run: what older runs report is dropped
    private string? _device;    // the device the server is for: the ready device's UDID, or null

    private ScreenServer()
    {
        _lease = new ScreenLease(ct => Track(RunAsync(ct)), Linger);
        AppState.Current.StatusChanged += (_, _) => OnStatusChanged();
    }

    public ScreenServerState State { get { lock (_gate) return _state; } }

    /// <summary>The state changed (any thread). Read <see cref="State"/> for the latest when handling it later.</summary>
    public event Action<ScreenServerState>? Changed;

    /// <summary>Holds the server (starting it if needed) until the result is disposed.</summary>
    public IDisposable Acquire() => _lease.Acquire();

    /// <summary>Stops the server now, whoever holds it (app exit), and waits a moment until its process is killed:
    /// the app may end right after, before a kill left to a background thread would happen. Final: nothing starts a
    /// run afterwards (a view shown while the app closes must not start one that never gets stopped).</summary>
    public void Shutdown()
    {
        _lease.Shutdown();
        Task[] runs;
        lock (_gate) runs = [.. _runs];
        try { Task.WhenAll(runs).Wait(StopWait); }
        catch (AggregateException) { }
    }

    // Runs continue off the UI thread (ConfigureAwait(false) throughout), so Shutdown can wait on that thread.
    private Task Track(Task run)
    {
        lock (_gate) _runs.Add(run);
        run.ContinueWith(t => { lock (_gate) _runs.Remove(t); },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return run;
    }

    // ------------------------------------------------------------------ the device

    /// <summary>A different device, or none: the server restarts for it (when held), or stops.</summary>
    private void OnStatusChanged()
    {
        var device = DeviceOf(AppState.Current.Status);
        lock (_gate)
        {
            if (device == _device) return;
            _device = device;
        }
        _lease.Restart();
    }

    private static string? DeviceOf(EnvStatus? s) => s is { DeviceReady: true, DeviceUdid: { Length: > 0 } udid } ? udid : null;

    // ------------------------------------------------------------------ a run

    private async Task RunAsync(CancellationToken ct)
    {
        var status = AppState.Current.Status;
        var device = DeviceOf(status);
        var distro = AppState.Current.Settings.Distro;
        long run;
        lock (_gate)
        {
            run = ++_run;
            _device = device;
        }
        try
        {
            var problem = device == null ? NoDevice
                : !ScreenSupport.IosSupports(status!.DeviceOs) ? OldIos
                : !status.LauncherInstalled ? NoLauncher
                : null;
            if (problem != null)
            {
                if (problem == NoLauncher) Log(problem);
                Set(run, ScreenServerState.Failed(problem));
                return;
            }
            var script = Scripts.ExtractForWsl(Scripts.DeviceTools);
            // A port free on Windows can still be taken in WSL: one more try on another.
            if (await ServeAsync(run, distro, script, device!, lastTry: false, ct).ConfigureAwait(false))
            {
                Log("The port was taken; trying another.");
                await ServeAsync(run, distro, script, device!, lastTry: true, ct).ConfigureAwait(false);
            }
        }
        catch (Exception e)
        {
            Set(run, ct.IsCancellationRequested ? ScreenServerState.Stopped : ScreenServerState.Failed(e.Message));
        }
    }

    /// <summary>One serve-web, until it ends or is stopped; sets the state it ends in. True when it couldn't take
    /// its port and should be tried again (not on the last try).</summary>
    private async Task<bool> ServeAsync(long run, string distro, string script, string udid, bool lastTry, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();   // stopped before a second try: no process for nothing
        var port = ScreenSupport.FreeLoopbackPort();
        var password = ScreenSupport.NewPassword();
        var watch = new RunWatch();
        Set(run, new(ScreenServerKind.Starting, port, password, null));

        // Cancelled by the lease, by the readiness poll giving up, or once the process has ended.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var quiet = stop.Token;
        var ready = WaitReadyAsync(run, port, password, watch, stop);
        // Unbuffered: serve-web's lines arrive as it prints them, not when it exits.
        var command = "export PYTHONUNBUFFERED=1; " + ScreenSupport.Command(script, port, password, udid);
        var code = await Wsl.RunAsync(distro, command, line => OnLine(run, port, password, line, watch, quiet),
            user: "root", cancellationToken: stop.Token).ConfigureAwait(false);
        stop.Cancel();
        await ready.ConfigureAwait(false);

        lock (watch)
        {
            ScreenServerState end;
            if (ct.IsCancellationRequested) end = ScreenServerState.Stopped;
            else if (watch.GaveUp is { } late) end = ScreenServerState.Failed(late);
            else if (!watch.Ready && watch.PortTaken && !lastTry) return true;
            else if (_lease.Holders == 0) end = ScreenServerState.Stopped;
            else end = ScreenServerState.Failed(watch.LastLine ?? $"The screen server stopped (exit code {code}).");
            Set(run, end);
            return false;
        }
    }

    /// <summary>A line of the script or serve-web: to the Screen channel without the password, and the state it shows.</summary>
    private void OnLine(long run, int port, string password, string line, RunWatch watch, CancellationToken quiet)
    {
        if (ScreenSupport.CleanLine(line, password) is not { } text) return;
        Log(text);
        lock (watch)
        {
            watch.LastLine = text;
            if (text.Contains("address already in use", StringComparison.OrdinalIgnoreCase)) watch.PortTaken = true;
            ScreenServerKind? next = null;
            if (ScreenSupport.IsPreparing(line))
            {
                watch.Preparing = watch.Mounting = true;
                watch.LastMountLine = watch.Clock.Elapsed;
                next = ScreenServerKind.Preparing;
            }
            else if (watch.Preparing)
            {
                // The mount's output is tidied; serve-web's own log lines keep their prefix.
                if (ScreenSupport.IsServerLog(line))
                {
                    watch.Preparing = false;
                    next = ScreenServerKind.Starting;
                }
                else watch.LastMountLine = watch.Clock.Elapsed;
            }
            if (next is { } kind && !watch.Ready && !quiet.IsCancellationRequested)
                Set(run, new(kind, port, password, null));
        }
    }

    /// <summary>Asks /codec every 500 ms until it answers 200 (Ready), or gives up and stops the run.</summary>
    private async Task WaitReadyAsync(long run, int port, string password, RunWatch watch, CancellationTokenSource stop)
    {
        var codec = new Uri($"http://127.0.0.1:{port}/codec");
        var auth = ScreenSupport.AuthHeader(password);
        try
        {
            for (;;)
            {
                await Task.Delay(PollEvery, stop.Token).ConfigureAwait(false);
                var answered = await AnswersAsync(codec, auth, stop.Token).ConfigureAwait(false);
                string? late;
                lock (watch)
                {
                    if (stop.IsCancellationRequested) return;
                    if (answered)
                    {
                        watch.Ready = true;
                        Set(run, new(ScreenServerKind.Ready, port, password, null));
                        return;
                    }
                    late = watch.Late();
                    if (late == null) continue;
                    watch.GaveUp = late;
                }
                Log(late);
                stop.Cancel();
                return;
            }
        }
        catch (OperationCanceledException) { }
    }

    private static async Task<bool> AnswersAsync(Uri codec, string auth, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, codec);
        request.Headers.TryAddWithoutValidation("Authorization", auth);
        try
        {
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            return response.StatusCode == HttpStatusCode.OK;
        }
        catch (HttpRequestException) { return false; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return false; } // this try's own timeout
    }

    /// <summary>Records a run's state and tells the views, unless a newer run has started since.</summary>
    private void Set(long run, ScreenServerState state)
    {
        lock (_gate)
        {
            if (run != _run || _state == state) return;
            _state = state;
        }
        try { Changed?.Invoke(state); }
        catch (Exception) { } // a view's handler must not stop the run from reading its output
    }

    /// <summary>What one serve-web run has shown so far. Locked on itself.</summary>
    private sealed class RunWatch
    {
        public readonly Stopwatch Clock = Stopwatch.StartNew();
        public bool Mounting;            // the script said it is mounting the developer disk image
        public bool Preparing;           // ... and serve-web hasn't printed yet
        public TimeSpan LastMountLine;   // when the mount last printed (the run's start before that)
        public bool Ready;
        public bool PortTaken;
        public string? GaveUp;
        public string? LastLine;

        /// <summary>Why waiting longer is pointless, or null: serve-web gets 30 s after the mount's last line; the
        /// mount 5 minutes between its lines; with nothing to mount, the script's check gets its 30 s first.</summary>
        public string? Late()
        {
            var waited = Clock.Elapsed - LastMountLine;
            if (Preparing) return waited > MountLimit ? "The developer disk image didn't mount within 5 minutes." : null;
            var limit = Mounting ? AnswerLimit : CheckLimit + AnswerLimit;
            return waited > limit ? "The screen server didn't answer within 30 s." : null;
        }
    }
}

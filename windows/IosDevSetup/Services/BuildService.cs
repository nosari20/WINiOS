namespace IosDevSetup.Services;

public enum BuildPhase { Idle, Running, Succeeded, Failed, Stopped }

public enum ResultKind { Info, Success, Warning, Error }

/// <summary>
/// The project commands (build, run, export, clean, open and close the app), one at a time, with their
/// output and the issues found in it. Call members from the UI thread; events are raised on it.
/// </summary>
public sealed class BuildService
{
    public static BuildService Current { get; } = new();

    private static AppState State => AppState.Current;
    private static AppSettings Settings => State.Settings;

    private CancellationTokenSource? _cts;

    /// <summary>Where command output goes (the Build output channel). Any thread.</summary>
    public Action<string> Log { get; set; } = _ => { };

    /// <summary>Shows the Apple ID sign-in; true once signed in. Set by the window.</summary>
    public Func<Action<string>, Task<bool>>? SignIn { get; set; }

    public IssueParser Issues { get; } = new();

    public bool IsRunning => _cts != null;
    public BuildPhase Phase { get; private set; }
    /// <summary>The command running or last run, e.g. "Build and run".</summary>
    public string? Command { get; private set; }
    /// <summary>What the running command is doing now, e.g. "Installing 40%".</summary>
    public string? Step { get; private set; }
    public DateTime? StartedAt { get; private set; }
    public TimeSpan? Duration { get; private set; }

    public ResultKind ResultKind { get; private set; }
    public string? ResultTitle { get; private set; }
    public string? ResultMessage { get; private set; }

    /// <summary>When Run last opened the app on the device (null once closed from here).</summary>
    public DateTime? AppOpenedAt { get; private set; }

    public event EventHandler? Changed;
    /// <summary>Run opened the app; the argument is the product name.</summary>
    public event EventHandler<string>? AppOpened;

    public string Config => Settings.Configuration == "release" ? "release" : "debug";

    private string Project => Settings.ProjectPath;

    public bool CanBuild => !IsRunning && State.Status is { ProjectValid: true, SdkInstalled: true };

    /// <summary>What still stands between the project and Run, in plain words (empty when ready).</summary>
    public List<string> Missing()
    {
        var s = State.Status;
        var missing = new List<string>();
        if (s == null) return missing;
        if (!s.ProjectValid) missing.Add("an xtool project");
        if (!s.SdkInstalled) missing.Add("the iOS SDK");
        if (!s.SignedIn) missing.Add("Apple ID sign-in (asked when you run)");
        if (!s.DeviceReady) missing.Add("a connected, trusted device (to install)");
        if (s.DeveloperMode == false) missing.Add("Developer Mode on the device (Settings > Privacy & Security), to open the app");
        if (s.BundleId?.StartsWith("com.example.", StringComparison.OrdinalIgnoreCase) == true) missing.Add("your own bundle ID");
        return missing;
    }

    public void Stop() => _cts?.Cancel();

    private void Raise() => Changed?.Invoke(this, EventArgs.Empty);

    private void SetResult(ResultKind kind, string title, string message)
    {
        ResultKind = kind;
        ResultTitle = title;
        ResultMessage = message;
    }

    // ------------------------------------------------------------------ commands
    /// <summary>Builds, installs on the device and opens the app (F5).</summary>
    public Task RunAsync()
    {
        // Opening the app from here needs Developer Mode; without it, explain instead of trying.
        var developerModeOff = State.Status?.DeveloperMode == false;
        return RunXtool("Build and run", $"dev run -c {Config} --usb", needsDevice: true, needsSignIn: true,
            developerModeOff
                ? "The app is installed. To open it, turn on Developer Mode on the device (Settings > Privacy & Security), " +
                  "then trust your Apple ID in Settings > General > VPN & Device Management."
                : "The app is installed.",
            launch: !developerModeOff);
    }

    public Task BuildAsync() =>
        RunXtool("Build", $"dev build -c {Config}", needsDevice: false, needsSignIn: false,
            "Built. The app is in the project's xtool folder.");

    /// <summary>Builds a signed .ipa; true when it was written.</summary>
    public async Task<bool> ExportIpaAsync()
    {
        await RunXtool("Export .ipa", $"dev build -c {Config} --sign --ipa", needsDevice: false, needsSignIn: true,
            "Signed .ipa written to the project's xtool folder.");
        return Phase == BuildPhase.Succeeded;
    }

    public Task CleanAsync() => RunSimple("Clean", ct => Actions.CleanAsync(Project, Write, ct),
        "Build folder removed. The next build starts from scratch.");

    public Task OpenAppAsync() => RunSimple("Open app", async ct =>
    {
        if (!await Actions.EnsureDeviceAsync(Write)) return false;
        var problem = await Actions.LaunchAppAsync(Project, Write, ct);
        if (problem != null) { Write("Couldn't open the app: " + problem + "."); return false; }
        AppOpenedAt = DateTime.Now;
        AppOpened?.Invoke(this, State.Status?.ProductName ?? "");
        return true;
    }, "The app is open on the device.");

    public Task CloseAppAsync() => RunSimple("Close app", async ct =>
    {
        if (!await Actions.EnsureDeviceAsync(Write)) return false;
        var problem = await Actions.StopAppAsync(Project, Write, ct);
        if (problem != null) { Write("Couldn't close the app: " + problem + "."); return false; }
        AppOpenedAt = null;
        return true;
    }, "The app is closed.");

    // Output of every command: to the Build channel, and through the issue parser.
    private void Write(string line)
    {
        Log(line);
        Issues.Feed(line);
    }

    private void Begin(string title)
    {
        _cts = new CancellationTokenSource();
        Command = title;
        Step = title;
        Phase = BuildPhase.Running;
        StartedAt = DateTime.Now;
        Duration = null;
        ResultTitle = null;
        ResultMessage = null;
        Issues.BaseDir = Project;
        Issues.Distro = Settings.Distro;
        Issues.Clear();
        Log("");
        Log($"===== {title}  {DateTime.Now:HH:mm:ss} =====");
        Raise();
    }

    private void End(BuildPhase phase)
    {
        Phase = phase;
        Duration = DateTime.Now - StartedAt;
        Step = null;
        _cts?.Dispose();
        _cts = null;
        Raise();
        _ = State.RefreshAsync();
    }

    private async Task RunSimple(string title, Func<CancellationToken, Task<bool>> work, string successMessage)
    {
        if (IsRunning) return;
        Begin(title);
        var phase = BuildPhase.Failed;
        try
        {
            var ok = await work(_cts!.Token);
            if (_cts.IsCancellationRequested) { phase = BuildPhase.Stopped; SetResult(ResultKind.Info, "Stopped", $"{title} was stopped."); }
            else if (ok) { phase = BuildPhase.Succeeded; SetResult(ResultKind.Success, title + ": done", successMessage); }
            else SetResult(ResultKind.Error, title + " failed", "See the Output panel.");
        }
        catch (Exception ex)
        {
            SetResult(ResultKind.Error, title + " failed", ex.Message);
        }
        finally
        {
            End(phase);
        }
    }

    /// <param name="launch">Open the app on the device once it is installed.</param>
    private async Task RunXtool(string title, string arguments, bool needsDevice, bool needsSignIn,
        string successMessage, bool launch = false, bool isRetry = false)
    {
        if (IsRunning) return;
        if (needsSignIn && State.Status?.SignedIn != true && !isRetry)
        {
            Log($"{title} needs an Apple ID sign-in.");
            if (SignIn == null || !await SignIn(Log))
            {
                SetResult(ResultKind.Warning, "Not signed in", $"{title} needs an Apple ID sign-in to sign the app.");
                Phase = BuildPhase.Failed;
                Command = title;
                Raise();
                return;
            }
        }

        Begin(title);
        var phase = BuildPhase.Failed;
        var authProblem = false;
        string? errorLine = null;
        var ct = _cts!.Token;
        try
        {
            if (needsDevice)
            {
                SetStep("Checking the device");
                if (!await Actions.EnsureDeviceAsync(Write))
                {
                    SetResult(ResultKind.Error, "Device not ready", "See the Output panel and the device menu in the toolbar.");
                    return;
                }
            }
            var started = DateTime.Now;
            // An app opened from here blocks its own reinstall: close it first, like Xcode does.
            if (launch)
            {
                SetStep("Closing the app");
                await Actions.StopAppAsync(Project, Write, ct);
                AppOpenedAt = null;
            }
            SetStep(launch || needsDevice ? "Building" : title);
            var code = await Actions.RunXtoolAsync(arguments, line =>
            {
                // "Please log in with `xtool auth`..." / "You were logged out. Please log in again with `xtool auth`."
                if (line.Contains("`xtool auth`", StringComparison.Ordinal)) authProblem = true;
                if (errorLine == null && line.StartsWith("Error: ", StringComparison.Ordinal)) errorLine = line;
                NoteProgress(line);
                Write(line);
            }, ct, Project);
            var took = DateTime.Now - started;
            if (ct.IsCancellationRequested)
            {
                phase = BuildPhase.Stopped;
                SetResult(ResultKind.Info, "Stopped", $"{title} was stopped.");
            }
            else if (code == 0)
            {
                phase = BuildPhase.Succeeded;
                if (launch)
                {
                    SetStep("Opening the app");
                    var problem = await Actions.LaunchAppAsync(Project, Write, ct);
                    if (problem == null)
                    {
                        AppOpenedAt = DateTime.Now;
                        successMessage = "The app is open on the device.";
                    }
                    else
                        successMessage = $"The app is installed, but it couldn't be opened from here: {problem}. Tap its icon on the device.";
                }
                var (_, warnings) = Issues.Counts();
                SetResult(ResultKind.Success, $"{title}: done in {took.TotalSeconds:0} s",
                    successMessage + (warnings > 0 ? $" {warnings} warning{(warnings == 1 ? "" : "s")}." : ""));
            }
            else if (authProblem)
                SetResult(ResultKind.Error, "Apple ID sign-in needed", "xtool has no valid sign-in. Sign in, then run again.");
            else
            {
                var (errors, _) = Issues.Counts();
                SetResult(ResultKind.Error, $"{title} failed (exit code {code})",
                    errors > 0 ? $"{errors} error{(errors == 1 ? "" : "s")}: see the Issues panel."
                    : errorLine != null ? XtoolLogin.Explain(errorLine) + " Full text in the Output panel."
                    : "See the Output panel.");
            }
        }
        catch (Exception ex)
        {
            SetResult(ResultKind.Error, title + " failed", ex.Message);
        }
        finally
        {
            End(phase);
        }

        if (phase == BuildPhase.Succeeded && AppOpenedAt != null && launch)
            AppOpened?.Invoke(this, State.Status?.ProductName ?? "");

        // Sign-in missing or expired: sign in from here and run once more.
        if (authProblem && !isRetry && SignIn != null && await SignIn(Log))
            await RunXtool(title, arguments, needsDevice, needsSignIn, successMessage, launch, isRetry: true);
    }

    private void SetStep(string step)
    {
        Step = step;
        Raise();
    }

    // xtool prints "[Installing] 40%" and similar phases; show them in the status bar.
    private void NoteProgress(string line)
    {
        if (line.Length < 2 || line[0] != '[') return;
        var close = line.IndexOf(']');
        if (close < 2) return;
        var word = line[1..close];
        if (!word.All(char.IsLetter)) return;  // "[3/7]" build steps
        var step = (word + " " + line[(close + 1)..].Trim()).Trim();
        if (step.Length > 40) step = step[..40];
        // Lines arrive on a reader thread.
        Microsoft.UI.Dispatching.DispatcherQueue? queue = _queue;
        queue?.TryEnqueue(() => { if (IsRunning) SetStep(step); });
    }

    private Microsoft.UI.Dispatching.DispatcherQueue? _queue;

    /// <summary>Gives the service the UI thread's queue (for progress from reader threads).</summary>
    public void Attach(Microsoft.UI.Dispatching.DispatcherQueue queue) => _queue = queue;
}

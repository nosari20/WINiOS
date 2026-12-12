using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

public enum BuildPhase { Idle, Running, Succeeded, Failed, Stopped }

public enum ResultKind { Info, Success, Warning, Error }

/// <summary>Where Run is, for the timeline: device check, build, sign, install, open.</summary>
public enum RunStage { None, Device, Build, Sign, Install, Open }

/// <summary>
/// The project commands (build, run, export, clean, test, open and close the app), one at a time, with
/// their output and the issues found in it. Call members from the UI thread; events are raised on it.
/// </summary>
public sealed partial class BuildService
{
    public static BuildService Current { get; } = new();

    private static AppState State => AppState.Current;
    private static AppSettings Settings => State.Settings;

    private CancellationTokenSource? _cts;
    private Microsoft.UI.Dispatching.DispatcherQueue? _queue;
    private string? _project;

    /// <summary>Where command output goes (the Build output channel). Any thread.</summary>
    public Action<string> Log { get; set; } = _ => { };

    /// <summary>Extra listeners for command output (the command-line clients). Any thread.</summary>
    public event Action<string>? Line;

    /// <summary>Shows the Apple ID sign-in; true once signed in. Set by the window.</summary>
    public Func<Action<string>, Task<bool>>? SignIn { get; set; }

    /// <summary>
    /// Opens the app with its console (Settings > Run > Show the app's console): set by the window to the
    /// Console panel. Takes the project, the launch options for this launch only (null: the saved Run
    /// options) and a command-line follow (null: none; see <see cref="Controls.AppConsoleView.LaunchAsync"/>).
    /// Returns null once the app is open, otherwise why it couldn't be opened.
    /// </summary>
    public Func<string, string?, ConsoleFollower?, Task<string?>>? ConsoleLauncher { get; set; }

    public IssueParser Issues { get; } = new();

    public bool IsRunning => _cts != null;
    public BuildPhase Phase { get; private set; }
    /// <summary>How many commands have finished (Finished raised): tells whether one ran at all.</summary>
    public int Finishes { get; private set; }
    /// <summary>How many times a command opened the app: tells whether this one did.</summary>
    public int AppOpens { get; private set; }
    /// <summary>The command running or last run, e.g. "Build and run".</summary>
    public string? Command { get; private set; }
    /// <summary>The id of that command ("run", "build", ...).</summary>
    public string? CommandId { get; private set; }
    /// <summary>What the running command is doing now, e.g. "Installing 40%".</summary>
    public string? Step { get; private set; }
    public RunStage Stage { get; private set; }
    public DateTime? StartedAt { get; private set; }
    public TimeSpan? Duration { get; private set; }
    /// <summary>When the running command last printed something (to notice a stall).</summary>
    public DateTime LastOutputAt { get; private set; }
    /// <summary>Compile progress from SwiftPM's "[n/m]" lines; null when unknown.</summary>
    public int? ProgressDone { get; private set; }
    public int? ProgressTotal { get; private set; }
    /// <summary>Time spent in each stage of the last command, in order.</summary>
    public IReadOnlyList<(RunStage Stage, TimeSpan Time)> Timings => _timings;
    private readonly List<(RunStage Stage, TimeSpan Time)> _timings = [];
    private DateTime _stageStart;

    public ResultKind ResultKind { get; private set; }
    public string? ResultTitle { get; private set; }
    public string? ResultMessage { get; private set; }
    /// <summary>A command that fixes what made the last command fail ("pair", "sign-in", ...), and its label.</summary>
    public string? ResultAction { get; private set; }
    public string? ResultActionLabel { get; private set; }
    /// <summary>xtool's exit code for the last command (null when it didn't run xtool).</summary>
    public int? ExitCode { get; private set; }

    /// <summary>When Run last opened the app on the device (null once closed from here).</summary>
    public DateTime? AppOpenedAt { get; private set; }
    /// <summary>The project whose app was opened.</summary>
    public string? AppOpenedFor { get; private set; }
    /// <summary>When this window last started closing the app (close-app, stop, run before installing, or run's
    /// install, which replaces it), UTC: an app that quits after that was closed from here
    /// (<see cref="ConsoleSession.LooksForCrash"/>). A close that fails puts the previous value back.</summary>
    public DateTime? AppClosedAt { get; private set; }

    public event EventHandler? Changed;
    /// <summary>Run opened the app; the argument is the product name.</summary>
    public event EventHandler<string>? AppOpened;
    /// <summary>A command ended (after <see cref="Changed"/>).</summary>
    public event EventHandler? Finished;

    public string Config => Settings.Configuration == "release" ? "release" : "debug";

    /// <summary>The project of the running command (taken when it started), else the open one.</summary>
    public string Project => _project ?? Settings.ProjectPath;

    public bool CanBuild => !IsRunning && State.Status is { ProjectValid: true, SdkInstalled: true };

    /// <summary>Stop has something to stop: a command, or the app opened from here.</summary>
    public bool CanStop => IsRunning || AppOpenedAt != null;

    /// <summary>What prevents building at all, in plain words (empty when the project can build).</summary>
    public List<string> Blockers()
    {
        var s = State.Status;
        var missing = new List<string>();
        if (s == null) return missing;
        if (!s.ProjectValid) missing.Add("an xtool project (Package.swift and xtool.yml)");
        if (!s.SdkInstalled) missing.Add("the iOS SDK (Environment)");
        return missing;
    }

    /// <summary>What Run still needs once the project builds; Run asks for or explains each.</summary>
    public List<string> RunNeeds()
    {
        var s = State.Status;
        var needs = new List<string>();
        if (s == null) return needs;
        if (!s.SignedIn) needs.Add("an Apple ID sign-in (Run asks for it)");
        if (!s.DeviceReady) needs.Add("a connected, trusted device");
        if (s.DeveloperMode == false) needs.Add("Developer Mode on the device (Settings > Privacy & Security)");
        return needs;
    }

    /// <summary>The placeholder bundle ID from xtool new: it works, but the app should have its own.</summary>
    public static bool HasPlaceholderBundleId => IsPlaceholderBundleId(State.Status?.BundleId);

    public static bool IsPlaceholderBundleId(string? bundleId) =>
        bundleId?.StartsWith("com.example.", StringComparison.OrdinalIgnoreCase) == true;

    public void Stop() => _cts?.Cancel();

    /// <summary>Stops the running command, or else closes the app opened from here (like Xcode's Stop).</summary>
    /// <param name="consoleProject">The project whose app the Console tab shows (null: none): closed too, whoever
    /// opened it.</param>
    public Task StopAsync(string? consoleProject = null)
    {
        if (IsRunning) { _cts!.Cancel(); return Task.CompletedTask; }
        return AppOpenedAt != null || consoleProject != null ? CloseAppAsync(consoleProject) : Task.CompletedTask;
    }

    /// <summary>Gives the service the UI thread's queue (for progress from reader threads).</summary>
    public void Attach(Microsoft.UI.Dispatching.DispatcherQueue queue) => _queue = queue;

    private void Raise() => Changed?.Invoke(this, EventArgs.Empty);

    private void SetResult(ResultKind kind, string title, string message, string? action = null, string? actionLabel = null)
    {
        ResultKind = kind;
        ResultTitle = title;
        ResultMessage = message;
        ResultAction = action;
        ResultActionLabel = actionLabel;
    }

    // ------------------------------------------------------------------ commands
    /// <summary>Builds, installs on the device and opens the app (F5).</summary>
    /// <param name="launchOptions">Launch options for this launch only (the command line's one-shot options,
    /// <see cref="LaunchOptions.FromOneShot"/>), never saved; null: the project's saved Run options.</param>
    /// <param name="follow">A command-line --console: opens the app with its console whatever the setting says,
    /// and subscribes the follower (see <see cref="ConsoleLauncher"/>).</param>
    public Task RunAsync(string? launchOptions = null, ConsoleFollower? follow = null)
    {
        // Opening the app from here needs Developer Mode; without it, explain instead of trying.
        var developerModeOff = State.Status?.DeveloperMode == false;
        return RunXtool("run", "Build and run", $"dev run -c {Config} --usb", needsDevice: true, needsSignIn: true,
            developerModeOff
                ? "The app is installed. To open it, turn on Developer Mode on the device (Settings > Privacy & Security), " +
                  "then trust your Apple ID in Settings > General > VPN & Device Management."
                : "The app is installed.",
            launch: !developerModeOff, launchOptions: launchOptions, follow: follow);
    }

    public Task BuildAsync() =>
        RunXtool("build", "Build", $"dev build -c {Config}", needsDevice: false, needsSignIn: false,
            "Built. The app is in the project's xtool folder.");

    /// <summary>Builds a signed .ipa; true when it was written.</summary>
    public async Task<bool> ExportIpaAsync()
    {
        await RunXtool("ipa", "Export .ipa", $"dev build -c {Config} --sign --ipa", needsDevice: false, needsSignIn: true,
            "Signed .ipa written to the project's xtool folder.");
        return Phase == BuildPhase.Succeeded;
    }

    public Task CleanAsync() => RunSimple("clean", "Clean", ct => Actions.CleanAsync(Project, Write, ct),
        "Build folder removed. The next build starts from scratch.");

    /// <summary>Opens the installed app on the device, without building.</summary>
    /// <param name="launchOptions">Launch options for this launch only, as for <see cref="RunAsync"/>; null: the saved ones.</param>
    /// <param name="follow">A command-line --console, as for <see cref="RunAsync"/>.</param>
    public Task OpenAppAsync(string? launchOptions = null, ConsoleFollower? follow = null) => RunSimple("open-app", "Open app", async ct =>
    {
        if (launchOptions != null) Write(LaunchOptions.FromCommandLineNote);
        if (!await Actions.EnsureDeviceAsync(Write)) return false;
        var problem = follow != null && ConsoleLauncher != null
            ? await ConsoleLauncher(Project, launchOptions, follow)
            : await Actions.LaunchAppAsync(Project, Write, ct, launchOptions);
        if (problem != null) { Write("Couldn't open the app: " + problem + "."); return false; }
        MarkAppOpened();
        return true;
    }, "The app is open on the device.");

    /// <param name="project">The project whose app to close when none was opened from here (the console's).</param>
    public Task CloseAppAsync(string? project = null) => RunSimple("close-app", "Close app", async ct =>
    {
        if (!await Actions.EnsureDeviceAsync(Write)) return false;
        var closedBefore = AppClosedAt;
        AppClosedAt = DateTime.UtcNow;
        var problem = await Actions.StopAppAsync(AppOpenedFor ?? project ?? Project, Write, ct);
        if (problem != null)
        {
            AppClosedAt = closedBefore;   // still open: a quit later is the app's own (a crash is reported)
            Write("Couldn't close the app: " + problem + ".");
            return false;
        }
        AppOpenedAt = null;
        AppOpenedFor = null;
        return true;
    }, "The app is closed.");

    /// <summary>The app opened from here ended (its console saw it quit).</summary>
    public void AppEnded()
    {
        if (AppOpenedAt == null) return;
        AppOpenedAt = null;
        AppOpenedFor = null;
        Raise();
    }

    private void MarkAppOpened()
    {
        if (!Settings.HasRunApp)
        {
            Settings.HasRunApp = true;
            Settings.Save();
        }
        AppOpenedAt = DateTime.Now;
        AppOpenedFor = Project;
        AppOpens++;
        var product = State.Status?.ProductName ?? "";
        _queue?.TryEnqueue(() => AppOpened?.Invoke(this, product));
    }

    /// <summary>
    /// Before signing: entitlements that xtool will drop or refuse, as warnings at their line in the
    /// entitlements file (Issues panel). Whether the team is free comes from its profiles on the device.
    /// </summary>
    private void ReportSigningProblems()
    {
        try
        {
            var config = ProjectConfig.Load(Project);
            if (config.Entitlements == null || config.Xtool.EntitlementsPath is not { Length: > 0 } file) return;
            bool? free = State.Status?.AuthField("Team ID") is { } team && Settings.TeamIsFree.TryGetValue(team, out var f) ? f : null;
            foreach (var w in Capabilities.Check(config.Entitlements, free))
                Write($"{file}:{Capabilities.LineOf(config.EntitlementsText ?? "", w.Key)}:1: warning: {w.Message}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // An unreadable project shows its problem when xtool reads it.
        }
    }

    // Output of every command: to the Build channel, the command-line clients and the issue parser.
    private void Write(string line)
    {
        LastOutputAt = DateTime.Now;
        Log(line);
        Line?.Invoke(line);
        Issues.Feed(line);
    }

    private void Begin(string id, string title, bool clearIssues)
    {
        _cts = new CancellationTokenSource();
        _project = Settings.ProjectPath;
        CommandId = id;
        Command = title;
        Step = title;
        Stage = RunStage.None;
        Phase = BuildPhase.Running;
        StartedAt = LastOutputAt = _stageStart = DateTime.Now;
        Duration = null;
        ExitCode = null;
        ProgressDone = ProgressTotal = null;
        _timings.Clear();
        SetResult(ResultKind.Info, "", "");
        ResultTitle = null;
        ResultMessage = null;
        // Opening or closing the app or cleaning says nothing about the code: keep the issues of the last build.
        if (clearIssues)
        {
            Issues.BaseDir = Project;
            Issues.Distro = Settings.Distro;
            Issues.Clear();
        }
        Log("");
        Log($"===== {title}  {DateTime.Now:HH:mm:ss} =====");
        Line?.Invoke($"===== {title} =====");
        Raise();
    }

    private void End(BuildPhase phase)
    {
        SetStage(RunStage.None);
        Phase = phase;
        Duration = DateTime.Now - StartedAt;
        Step = null;
        _cts?.Dispose();
        _cts = null;
        _project = null;
        Raise();
        Finishes++;
        Finished?.Invoke(this, EventArgs.Empty);
        _ = State.RefreshAsync();
    }

    private async Task RunSimple(string id, string title, Func<CancellationToken, Task<bool>> work, string successMessage)
    {
        if (IsRunning) return;
        Begin(id, title, clearIssues: false);
        var phase = BuildPhase.Failed;
        try
        {
            var ok = await work(_cts!.Token);
            if (_cts.IsCancellationRequested) { phase = BuildPhase.Stopped; SetResult(ResultKind.Info, "Stopped", $"{title} was stopped."); }
            else if (ok) { phase = BuildPhase.Succeeded; SetResult(ResultKind.Success, title + ": done", successMessage); }
            else SetResult(ResultKind.Error, title + " failed", "The Output panel has the details.", "view:device", "Device");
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

    /// <summary>Runs `swift test` in WSL for the project's platform-independent targets.</summary>
    /// <param name="filter">Only these tests (swift test --filter); null for all.</param>
    public async Task TestAsync(Action<string> onLine, string? filter = null)
    {
        if (IsRunning) return;
        Begin("test", "Test", clearIssues: true);
        var phase = BuildPhase.Failed;
        try
        {
            SetStep(filter == null ? "Testing" : "Testing again");
            var code = await Actions.RunSwiftTestAsync(Project, line => { onLine(line); Write(line); }, _cts!.Token, filter);
            ExitCode = code;
            if (_cts.IsCancellationRequested) { phase = BuildPhase.Stopped; SetResult(ResultKind.Info, "Stopped", "Test was stopped."); }
            else if (code == 0) { phase = BuildPhase.Succeeded; SetResult(ResultKind.Success, "Tests passed", "Every test passed."); }
            else
            {
                var (errors, _) = Issues.Counts();
                SetResult(ResultKind.Error, errors > 0 ? $"Tests didn't build: {Plural(errors, "error")}" : "Tests failed",
                    errors > 0 ? TestBuildHint.For(Issues.Snapshot()) ?? "See the Issues panel." : "See the Tests panel.");
            }
        }
        catch (Exception ex)
        {
            SetResult(ResultKind.Error, "Test failed", ex.Message);
        }
        finally
        {
            End(phase);
        }
    }

    /// <param name="launch">Open the app on the device once it is installed.</param>
    /// <param name="launchOptions">With <paramref name="launch"/>: options for this launch instead of the saved ones.</param>
    private async Task RunXtool(string id, string title, string arguments, bool needsDevice, bool needsSignIn,
        string successMessage, bool launch = false, bool isRetry = false, string? launchOptions = null, ConsoleFollower? follow = null)
    {
        if (IsRunning) return;
        if (needsSignIn && State.Status?.SignedIn != true && !isRetry)
        {
            Log($"{title} needs an Apple ID sign-in.");
            if (SignIn == null || !await SignIn(Log))
            {
                SetResult(ResultKind.Warning, "Not signed in", $"{title} needs an Apple ID sign-in to sign the app.", "sign-in", "Sign in");
                Phase = BuildPhase.Failed;
                Command = title;
                CommandId = id;
                Raise();
                Finishes++;
                Finished?.Invoke(this, EventArgs.Empty);
                return;
            }
            // Another command (from the command line, say) may have started while the dialog was open:
            // never run two at once.
            if (IsRunning)
            {
                Log($"{title} didn't start: {Command} started while you were signing in. Run it again when that finishes.");
                return;
            }
        }

        Begin(id, title, clearIssues: true);
        _installClosed = false;
        var phase = BuildPhase.Failed;
        var authProblem = false;
        string? errorLine = null;
        var ct = _cts!.Token;
        try
        {
            if (id is "run" or "ipa") ReportSigningProblems();
            // The command line's options replace the saved ones: a saved managed configuration isn't read.
            if (launch && launchOptions != null)
                Write(LaunchOptions.FromCommandLineNote);
            // A managed configuration that can't be passed stops Run before it builds (Project settings > Run).
            else if (launch)
            {
                try
                {
                    if (Actions.ManagedConfigArgument(Project) != null)
                        Write($"The app gets {Settings.For(Project).ManagedConfigPath.Trim()} as its managed app configuration.");
                }
                catch (ManagedConfigException ex)
                {
                    SetResult(ResultKind.Error, "Managed configuration can't be used", $"{ex.FilePath}: {ex.Reason}", "view:project", "Project");
                    return;
                }
            }
            if (needsDevice)
            {
                SetStage(RunStage.Device);
                SetStep("Checking the device");
                if (!await Actions.EnsureDeviceAsync(Write))
                {
                    var s = State.Status;
                    var (action, label) = s?.DeviceUdid != null && !s.DeviceReady ? ("pair", "Pair")
                        : s?.AppleServiceRunning == true ? ("restart-connection", "Restart connection")
                        : ("view:device", "Device");
                    SetResult(ResultKind.Error, "Device not ready", DeviceProblem(), action, label);
                    return;
                }
            }
            var started = DateTime.Now;
            // An app opened from here blocks its own reinstall: close it first, like Xcode does.
            if (launch)
            {
                SetStep("Closing the app");
                var closedBefore = AppClosedAt;
                AppClosedAt = DateTime.UtcNow;
                if (await Actions.StopAppAsync(Project, Write, ct) != null) AppClosedAt = closedBefore;
                AppOpenedAt = null;
                AppOpenedFor = null;
            }
            SetStage(RunStage.Build);
            var prefs = Settings.For(Project);
            if (prefs.PreBuild.Trim().Length > 0)
            {
                SetStep("Pre-build script");
                var pre = await RunProjectScriptAsync("pre-build", prefs.PreBuild, ct);
                if (pre != 0 && !ct.IsCancellationRequested)
                {
                    ExitCode = pre;
                    SetResult(ResultKind.Error, "Pre-build script failed",
                        $"The pre-build script (Project settings) ended with exit code {pre}: {title} didn't start.", "show-output", "Show output");
                    return;
                }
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
            ExitCode = code;
            var took = DateTime.Now - started;
            if (ct.IsCancellationRequested)
            {
                phase = BuildPhase.Stopped;
                SetResult(ResultKind.Info, "Stopped", $"{title} was stopped.");
            }
            else if (code == 0)
            {
                phase = BuildPhase.Succeeded;
                if (prefs.PostBuild.Trim().Length > 0)
                {
                    SetStep("Post-build script");
                    var post = await RunProjectScriptAsync("post-build", prefs.PostBuild, ct);
                    if (post != 0) Write($"The post-build script ended with exit code {post}.");
                }
                if (launch)
                {
                    SetStage(RunStage.Open);
                    SetStep("Opening the app");
                    var problem = (Settings.ConsoleOnRun || follow != null) && ConsoleLauncher != null
                        ? await ConsoleLauncher(Project, launchOptions, follow)
                        : await Actions.LaunchAppAsync(Project, Write, ct, launchOptions);
                    if (problem == null)
                    {
                        MarkAppOpened();
                        successMessage = "The app is open on the device.";
                    }
                    else
                        successMessage = $"The app is installed, but it couldn't be opened from here: {problem}. Tap its icon on the device.";
                }
                var (_, warnings) = Issues.Counts();
                var verb = id switch { "run" => "Run succeeded", "ipa" => "Export succeeded", _ => "Build succeeded" };
                SetResult(ResultKind.Success, warnings > 0 ? $"{verb}: {Plural(warnings, "warning")}" : verb,
                    $"{successMessage} Done in {took.TotalSeconds:0} s.");
            }
            else if (authProblem)
                SetResult(ResultKind.Error, "Apple ID sign-in needed", "xtool has no valid sign-in. Sign in, then run again.", "sign-in", "Sign in");
            else
            {
                var (errors, _) = Issues.Counts();
                var failed = id == "run" && Stage >= RunStage.Install ? "Install failed" : $"{title} failed";
                SetResult(ResultKind.Error, errors > 0 ? $"{failed}: {Plural(errors, "error")}" : failed,
                    (errors > 0 ? "Open the Issues panel (F8 goes to the first)."
                        : errorLine != null ? XtoolLogin.Explain(errorLine) + " Full text in the Output panel."
                        : "The Output panel has the details.") + $" xtool exit code {code}.",
                    errors > 0 ? "show-issues" : "show-output", errors > 0 ? "Show issues" : "Show output");
            }
        }
        catch (Exception ex)
        {
            SetResult(ResultKind.Error, title + " failed", ex.Message);
        }
        finally
        {
            // The install failed or was stopped: the old app may still run, and a later quit is its own.
            if (phase != BuildPhase.Succeeded && _installClosed) AppClosedAt = _closedBeforeInstall;
            _installClosed = false;
            End(phase);
        }

        // Sign-in missing or expired: sign in from here and run once more.
        if (authProblem && !isRetry && SignIn != null && await SignIn(Log))
            await RunXtool(id, title, arguments, needsDevice, needsSignIn, successMessage, launch, isRetry: true, launchOptions, follow);
    }

    // A project's pre- or post-build commands: bash in WSL, in the project folder.
    private Task<int> RunProjectScriptAsync(string what, string commands, CancellationToken ct)
    {
        Write($"> {what} script");
        return Wsl.RunAsync(Settings.Distro, commands.Replace("\r\n", "\n"), Write, Project, cancellationToken: ct);
    }

    private static string DeviceProblem()
    {
        var s = State.Status;
        if (s?.DeviceUdid == null) return "No device found. Plug in the iPhone or iPad with a USB cable and unlock it.";
        return "The device doesn't trust this computer yet: pair it, then tap Trust on the device.";
    }

    private static string Plural(int count, string word) => $"{count} {word}{(count == 1 ? "" : "s")}";

    private void SetStep(string step)
    {
        Step = step;
        Raise();
    }

    // run's install set AppClosedAt, and its value before: put back when the run doesn't succeed.
    private bool _installClosed;
    private DateTime? _closedBeforeInstall;

    private void SetStage(RunStage stage)
    {
        if (stage == Stage) return;
        // run's install replaces the app: an attached console then sees it end, closed from here.
        if (stage == RunStage.Install && CommandId == "run" && !_installClosed)
        {
            _installClosed = true;
            _closedBeforeInstall = AppClosedAt;
            AppClosedAt = DateTime.UtcNow;
        }
        var now = DateTime.Now;
        if (Stage != RunStage.None) _timings.Add((Stage, now - _stageStart));
        Stage = stage;
        _stageStart = now;
    }

    [GeneratedRegex(@"^\[(\d+)\s*/\s*(\d+)\]")]
    private static partial Regex CountRegex();

    // xtool prints "[Installing] 40%" and similar phases, SwiftPM "[108/123] Compiling ...": show them.
    private void NoteProgress(string line)
    {
        if (line.Length < 3 || line[0] != '[') return;
        if (CountRegex().Match(line) is { Success: true } count)
        {
            var done = int.Parse(count.Groups[1].Value);
            var total = int.Parse(count.Groups[2].Value);
            _queue?.TryEnqueue(() =>
            {
                if (!IsRunning) return;
                ProgressDone = done;
                ProgressTotal = total;
                Raise();
            });
            return;
        }
        var close = line.IndexOf(']');
        if (close < 2) return;
        var word = line[1..close];
        if (!word.All(char.IsLetter)) return;
        var step = (word + " " + line[(close + 1)..].Trim()).Trim();
        if (step.Length > 40) step = step[..40];
        var stage = StageOf(word);
        // Lines arrive on a reader thread.
        _queue?.TryEnqueue(() =>
        {
            if (!IsRunning) return;
            if (stage != RunStage.Build) { ProgressDone = ProgressTotal = null; }
            if (stage > Stage) SetStage(stage);
            SetStep(step);
        });
    }

    private static RunStage StageOf(string word) => word.ToLowerInvariant() switch
    {
        var w when w.Contains("sign") || w.Contains("provision") || w.Contains("register") || w.Contains("profile") => RunStage.Sign,
        var w when w.Contains("install") || w.Contains("upload") || w.Contains("transfer") || w.Contains("verif") => RunStage.Install,
        _ => RunStage.Build,
    };
}

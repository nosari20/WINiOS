using IosDevSetup.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace IosDevSetup.Controls;

/// <summary>
/// The app's own output, print() included, like Xcode's console: Run opens the app through the developer
/// services with its stdout and stderr attached (Scripts/launch-app.sh console). Opt-in (Settings > Run):
/// the device log covers Logger, os_log and NSLog without it. Tells when the app quits.
/// </summary>
public sealed partial class AppConsoleView : UserControl
{
    private static AppSettings Settings => AppState.Current.Settings;
    private readonly DispatcherQueue _queue;
    private CancellationTokenSource? _cts;
    private bool _detaching;
    private bool _takenOver;
    private string? _product;
    private int? _pid;

    /// <summary>Raised on the UI thread when the console attaches or detaches.</summary>
    public event EventHandler? RunningChanged;

    /// <summary>
    /// The app ended while attached, without Detach or Stop: the window's report (it closes the app's run and
    /// looks for a crash report), given the product name. Returns the crash (<see cref="FollowLimit.CrashDetail"/>),
    /// or null when it just quit. Set by the window.
    /// </summary>
    public Func<string, Task<string?>>? AppQuitReport { get; set; }

    /// <summary>
    /// A line the app printed, in the session being followed (a reader thread). Subscribe in the follow callback
    /// of <see cref="LaunchAsync"/>; the session's end drops the subscribers.
    /// </summary>
    public event Action<string>? Line;

    /// <summary>
    /// The followed session ended (UI thread), once, with the crash for <see cref="FollowEnd.AppCrashed"/>. Not
    /// raised when the app never opened (the launch's result says why).
    /// </summary>
    public event Action<FollowEnd, string?>? Ended;

    public bool IsRunning => _cts != null;

    public AppConsoleView()
    {
        InitializeComponent();
        _queue = DispatcherQueue.GetForCurrentThread();
        Lines.ShowToolbar = true;
        Lines.BaseDir = () => Workspace.Current.IsOpen ? Workspace.Current.Path : null;
        Lines.OpenFile = (file, line, column) => EditorLauncher.OpenFile(file, line, column);
        Update();
    }

    /// <summary>The panel was brought to the front.</summary>
    public void Shown() => Update();

    private void Update()
    {
        OnRunBox.IsChecked = Settings.ConsoleOnRun;  // also set in Settings
        DetachButton.IsEnabled = IsRunning;
        Lines.Placeholder = Settings.ConsoleOnRun
            ? "Run opens the app here: what it prints (print(), stdout and stderr) shows up as it runs."
            : "Turn on \"Open the app with its console on Run\" to see what the app prints (print(), stdout and stderr). " +
              "Messages from Logger, os_log and NSLog are in the Device log without it.";
        StateText.Text = IsRunning
            ? (_pid is { } pid ? $"{_product} is running (process {pid})" : "Opening the app...")
            : _product != null ? $"{_product}: detached" : "";
    }

    private void OnRun_Click(object sender, RoutedEventArgs e)
    {
        Settings.ConsoleOnRun = OnRunBox.IsChecked == true;
        Settings.Save();
        Update();
    }

    private void Detach_Click(object sender, RoutedEventArgs e) => Stop();

    /// <summary>Stops showing the output; the app keeps running.</summary>
    public void Stop()
    {
        if (_cts == null) return;
        _detaching = true;
        _cts.Cancel();
    }

    /// <summary>A command-line --console launch is starting: the session showing now (the window's or another
    /// follower's) ends as taken over, before the launch closes the app (run does, to install it again).</summary>
    public void TakeOver()
    {
        if (!IsRunning) return;
        _takenOver = true;
        Stop();
    }

    public void Clear() => Lines.Clear();

    /// <summary>
    /// Opens the project's app with its console attached. Returns null once it is open (the output keeps
    /// coming until it quits or Detach), otherwise why it couldn't be opened.
    /// </summary>
    /// <param name="launchOptions">Launch options for this launch only; null: the saved Run options.</param>
    /// <param name="follow">A command-line follow (--console): it takes the console over from whoever has it, and
    /// is called on the UI thread once the previous session has ended, before this one starts, to subscribe
    /// to <see cref="Line"/> and <see cref="Ended"/>.</param>
    public Task<string?> LaunchAsync(string projectPath, string? launchOptions = null, Action? follow = null)
    {
        var opened = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.TryEnqueue(() => _ = RunAsync(projectPath, opened, launchOptions, follow));
        return opened.Task;
    }

    private async Task RunAsync(string projectPath, TaskCompletionSource<string?> opened, string? launchOptions, Action? follow)
    {
        if (follow != null && IsRunning) _takenOver = true;   // the session being stopped says so
        Stop();
        for (var i = 0; i < 50 && IsRunning; i++) await Task.Delay(100);
        var cts = new CancellationTokenSource();
        _cts = cts;
        _detaching = false;
        _takenOver = false;
        _pid = null;
        follow?.Invoke();
        _product = AppState.Current.Status?.ProductName ?? Path.GetFileName(projectPath);
        var exited = false;
        var appOpened = false;
        string? last = null;
        Lines.Append($"===== {_product} {DateTime.Now:HH:mm:ss} =====");
        Update();
        RunningChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            await Actions.LaunchWithConsoleAsync(projectPath, line =>
            {
                if (line.StartsWith("@@pid ", StringComparison.Ordinal))
                {
                    var parts = line.Split(' ', 3);
                    if (int.TryParse(parts[1], out var pid)) _queue.TryEnqueue(() => { _pid = pid; Update(); });
                    appOpened = true;
                    opened.TrySetResult(null);
                    return;
                }
                if (line.StartsWith("@@exited", StringComparison.Ordinal)) { exited = true; return; }
                if (!string.IsNullOrWhiteSpace(line)) last = line.Trim();
                Lines.Append(line);
                Line?.Invoke(line);
            }, cts.Token, launchOptions);
        }
        catch (Exception ex)
        {
            last = ex.Message;
        }
        finally
        {
            opened.TrySetResult(last?.TrimEnd('.') ?? "the app couldn't be opened");
            var quit = exited && !_detaching;
            var takenOver = _takenOver;
            Lines.Append(takenOver ? FollowLimit.TakenOverText
                : quit ? $"===== {_product} quit {DateTime.Now:HH:mm:ss} =====" : $"===== Detached {DateTime.Now:HH:mm:ss} =====");
            cts.Dispose();
            _cts = null;
            Update();
            if (quit) StateText.Text = $"{_product} quit at {DateTime.Now:HH:mm:ss}";
            // This session's followers are done: the next session (maybe starting while the crash is looked
            // for) has its own.
            var ended = Ended;
            Line = null;
            Ended = null;
            RunningChanged?.Invoke(this, EventArgs.Empty);
            string? crash = null;
            if (quit && AppQuitReport is { } report)
            {
                try { crash = await report(_product ?? ""); }
                catch (Exception ex) { App.LogCrash(ex); }   // the follower still hears that it quit
            }
            if (appOpened)
                ended?.Invoke(quit ? (crash == null ? FollowEnd.AppQuit : FollowEnd.AppCrashed) : takenOver ? FollowEnd.TakenOver : FollowEnd.Detached, crash);
        }
    }
}

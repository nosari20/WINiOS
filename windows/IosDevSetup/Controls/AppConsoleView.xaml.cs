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
    // The session showing now (null: none), its project, and when its launcher has stopped (before the quit report).
    private ConsoleSession? _session;
    private string? _sessionProject;
    private Task _sessionStopped = Task.CompletedTask;
    private string? _product;
    private int? _pid;

    /// <summary>How long a new launch waits for the previous session's launcher to stop.</summary>
    private static readonly TimeSpan PreviousSessionWait = TimeSpan.FromSeconds(30);

    /// <summary>Raised on the UI thread when the console attaches or detaches.</summary>
    public event EventHandler? RunningChanged;

    /// <summary>
    /// The app ended while attached, without Detach or Stop: the window's report (it closes the app's run and
    /// looks for a crash report), given the product name and when the app opened (<see cref="ConsoleSession.OpenedAt"/>).
    /// Returns the crash (<see cref="FollowLimit.CrashDetail"/>), or null when it just quit. Set by the window.
    /// </summary>
    public Func<string, DateTime?, Task<string?>>? AppQuitReport { get; set; }

    public bool IsRunning => _session != null;

    /// <summary>The project whose app the console shows; null when none runs.</summary>
    public string? ProjectPath => _session != null ? _sessionProject : null;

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
    public void Stop() => _session?.Detach();

    /// <summary>A command-line --console launch is starting: the session showing now (the window's or another
    /// follower's) ends as taken over, before the launch closes the app (run does, to install it again).</summary>
    public void TakeOver() => _session?.TakeOver();

    public void Clear() => Lines.Clear();

    /// <summary>
    /// Opens the project's app with its console attached. Returns null once it is open (the output keeps
    /// coming until it quits or Detach), otherwise why it couldn't be opened.
    /// </summary>
    /// <param name="launchOptions">Launch options for this launch only; null: the saved Run options.</param>
    /// <param name="follower">A command-line follow (--console): it takes the console over from whoever has it, and
    /// gets this session's lines and end only.</param>
    public Task<string?> LaunchAsync(string projectPath, string? launchOptions = null, ConsoleFollower? follower = null)
    {
        var opened = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.TryEnqueue(() => _ = RunAsync(projectPath, opened, launchOptions, follower));
        return opened.Task;
    }

    private async Task RunAsync(string projectPath, TaskCompletionSource<string?> opened, string? launchOptions, ConsoleFollower? follower)
    {
        if (follower != null) TakeOver(); else Stop();
        // One launcher at a time: wait for the previous one to stop (its quit report may go on). A session's state
        // is its own, so one that stops even later never touches this one.
        var previous = _sessionStopped;
        if (await Task.WhenAny(previous, Task.Delay(PreviousSessionWait)) != previous)
            Lines.Append("===== The previous console didn't stop: its lines may still show here =====");

        var session = new ConsoleSession(follower);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _session = session;
        _sessionProject = projectPath;
        _sessionStopped = stopped.Task;
        _pid = null;
        var product = _product = AppState.Current.Status?.ProductName ?? Path.GetFileName(projectPath);
        Lines.Append($"===== {product} {DateTime.Now:HH:mm:ss} =====");
        Update();
        RunningChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            await Actions.LaunchWithConsoleAsync(projectPath, line =>
            {
                switch (session.Read(line))
                {
                    case SessionOutput.Opened:
                        if (session.Pid is { } pid) _queue.TryEnqueue(() => { if (_session == session) { _pid = pid; Update(); } });
                        opened.TrySetResult(null);
                        break;
                    case SessionOutput.Line:
                        Lines.Append(line);
                        break;
                }
            }, session.Token, launchOptions);
        }
        catch (Exception ex)
        {
            session.Last = ex.Message;
        }
        finally
        {
            try
            {
                opened.TrySetResult(session.Last?.TrimEnd('.') ?? "the app couldn't be opened");
                var quit = session.Quit;
                Lines.Append(session.TakenOver ? FollowLimit.TakenOverText
                    : quit ? $"===== {product} quit {DateTime.Now:HH:mm:ss} =====" : $"===== Detached {DateTime.Now:HH:mm:ss} =====");
                session.Dispose();
                if (_session == session)
                {
                    _session = null;
                    Update();
                    if (quit) StateText.Text = $"{product} quit at {DateTime.Now:HH:mm:ss}";
                    RunningChanged?.Invoke(this, EventArgs.Empty);
                }
            }
            finally
            {
                // Whatever went wrong above, the next launch mustn't wait PreviousSessionWait for this one.
                stopped.TrySetResult();
            }
        }

        string? crash = null;
        if (session.Quit && AppQuitReport is { } report)
        {
            try { crash = await report(product, session.OpenedAt); }
            catch (Exception ex) { App.LogCrash(ex); }   // the follower still hears that it quit
        }
        session.Finish(crash);
    }
}

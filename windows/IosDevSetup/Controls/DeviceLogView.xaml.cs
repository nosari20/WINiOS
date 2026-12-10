using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace IosDevSetup.Controls;

/// <summary>
/// Live log of the device. "Only my app" follows the project's processes, app and extensions
/// (pymobiledevice3 syslog live --regex); "All processes" is idevicesyslog. Messages from os_log, Logger and NSLog show up;
/// print() output doesn't (iOS sends an app's stdout nowhere unless a debugger is attached).
/// </summary>
public sealed partial class DeviceLogView : UserControl
{
    private const string Pymobiledevice3 = "/opt/pymobiledevice3/bin/pymobiledevice3";

    private static AppState State => AppState.Current;
    private static AppSettings Settings => State.Settings;
    private CancellationTokenSource? _cts;

    /// <summary>Raised on the UI thread when streaming starts or stops.</summary>
    public event EventHandler? RunningChanged;

    public bool IsRunning => _cts != null;

    public DeviceLogView()
    {
        InitializeComponent();
        OutputConsole.ShowClearButton = false;  // the panel has Clear
        FilterBox.Text = Settings.LogMatch;
        ScopeBox.SelectedIndex = Settings.LogAllProcesses ? 1 : 0;
        State.StatusChanged += (_, _) => UpdateState();
        Workspace.Current.Changed += (_, _) => UpdateState();
        UpdateState();
    }

    private bool AppOnly => ScopeBox.SelectedIndex == 0;

    private string? AppName => State.Status?.ProductName;

    private void UpdateState()
    {
        AppItem.Content = AppName is { Length: > 0 } name ? $"Only my app ({name})" : "Only my app";
        QuietBox.Visibility = AppOnly ? Visibility.Collapsed : Visibility.Visible;
        StartText.Text = IsRunning ? "Stop" : "Start";
        StartIcon.Glyph = IsRunning ? "" : "";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(StartButton, IsRunning ? "Stop the device log" : "Start the device log");
        ScopeBox.IsEnabled = FilterBox.IsEnabled = QuietBox.IsEnabled = !IsRunning;
        if (IsRunning) return;

        var s = State.Status;
        var ready = s is { DeviceReady: true };
        StartButton.IsEnabled = ready && (!AppOnly || AppName != null);
        StateText.Text = !ready ? "Connect and trust the device first."
            : AppOnly && AppName == null ? "Open a project to follow its app, or choose All processes."
            : "";
    }

    private void ScopeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (QuietBox == null) return;  // during InitializeComponent
        Settings.LogAllProcesses = !AppOnly;
        Settings.Save();
        UpdateState();
    }

    private void FilterBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter && !IsRunning && StartButton.IsEnabled) _ = StartAsync();
    }

    private void StartStop_Click(object sender, RoutedEventArgs e)
    {
        if (IsRunning) Stop();
        else _ = StartAsync();
    }

    /// <summary>Starts following the project's app (after Run), unless a log is already running.</summary>
    public void FollowApp()
    {
        if (IsRunning || AppName == null || State.Status?.DeviceReady != true) return;
        ScopeBox.SelectedIndex = 0;
        _ = StartAsync();
    }

    public async Task StartAsync()
    {
        if (IsRunning) return;
        var filter = FilterBox.Text.Trim();
        Settings.LogMatch = filter;
        Settings.Save();

        string command, description;
        var app = AppName;
        if (AppOnly && app != null && State.Status?.LauncherInstalled == true)
        {
            // The app and its extensions (a broadcast or widget extension runs as "<App>Broadcast"...):
            // processes whose name starts with the product name. The regex applies to the whole line,
            // "date time Process{subsystem}[pid] <Level>: message". Other names: that process only.
            var processes = PlainNameRegex().IsMatch(app)
                ? "-e " + Wsl.Quote($@"^\S+ \S+ {app}[A-Za-z0-9_]*[\[{{]")
                : "--process-name " + Wsl.Quote(app);
            command = "export USBMUXD_SOCKET_ADDRESS=/var/run/usbmuxd NO_COLOR=1 TERM=dumb; " +
                      $"exec {Pymobiledevice3} syslog live {processes}";
            if (filter.Length > 0) command += " --match-insensitive " + Wsl.Quote(filter);
            description = $"{app} and its extensions" + (filter.Length > 0 ? $", lines containing \"{filter}\"" : "");
        }
        else
        {
            // Without pymobiledevice3, "my app" falls back to idevicesyslog matching its name.
            command = "exec idevicesyslog --no-colors";
            if (QuietBox.IsChecked == true || AppOnly) command += " --quiet";
            var match = filter.Length > 0 ? filter : AppOnly ? app ?? "" : "";
            if (match.Length > 0) command += " --match " + Wsl.Quote(match);
            description = match.Length > 0 ? $"lines containing \"{match}\"" : "everything";
        }

        _cts = new CancellationTokenSource();
        UpdateState();
        StateText.Text = "Streaming: " + description;
        RunningChanged?.Invoke(this, EventArgs.Empty);
        OutputConsole.Append($"===== Log started {DateTime.Now:HH:mm:ss}: {description} =====");
        try
        {
            await Wsl.RunAsync(Settings.Distro, command, OutputConsole.Writer, user: "root", cancellationToken: _cts.Token);
        }
        finally
        {
            OutputConsole.Append($"===== Log stopped {DateTime.Now:HH:mm:ss} =====");
            _cts.Dispose();
            _cts = null;
            UpdateState();
            RunningChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Stop() => _cts?.Cancel();

    public void Clear() => OutputConsole.Clear();

    [System.Text.RegularExpressions.GeneratedRegex("^[A-Za-z0-9_]+$")]
    private static partial System.Text.RegularExpressions.Regex PlainNameRegex();
}

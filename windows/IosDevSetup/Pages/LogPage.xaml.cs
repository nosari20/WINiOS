using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace IosDevSetup.Pages;

public sealed partial class LogPage : Page
{
    private static AppState State => AppState.Current;
    private CancellationTokenSource? _cts;

    public LogPage()
    {
        InitializeComponent();
        FilterBox.Text = string.IsNullOrEmpty(State.Settings.LogFilter)
            ? State.Status?.ProductName ?? ""
            : State.Settings.LogFilter;
        State.StatusChanged += (_, _) => UpdateState();
        UpdateState();
    }

    private void UpdateState()
    {
        if (_cts != null) return;
        var s = State.Status;
        if (FilterBox.Text.Length == 0 && string.IsNullOrEmpty(State.Settings.LogFilter) && s?.ProductName != null)
            FilterBox.Text = s.ProductName;
        var ready = s is { DeviceReady: true };
        StartButton.IsEnabled = ready;
        StateBar.IsOpen = !ready;
        if (!ready)
        {
            StateBar.Severity = InfoBarSeverity.Informational;
            StateBar.Title = "No device";
            StateBar.Message = "Connect and trust the device first (see the bar above).";
        }
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) return;
        var filter = FilterBox.Text.Trim();
        State.Settings.LogFilter = filter;
        State.Settings.Save();

        var command = "exec idevicesyslog --no-colors";
        if (QuietBox.IsChecked == true) command += " --quiet";
        if (filter.Length > 0) command += " --match " + Wsl.Quote(filter);

        _cts = new CancellationTokenSource();
        StartButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        StateBar.Severity = InfoBarSeverity.Success;
        StateBar.Title = "Streaming";
        StateBar.Message = filter.Length > 0 ? $"Showing lines containing \"{filter}\"." : "Showing everything.";
        StateBar.IsOpen = true;
        OutputConsole.Append($"===== Log started {DateTime.Now:HH:mm:ss} =====");
        try
        {
            await Wsl.RunAsync(State.Settings.Distro, command, OutputConsole.Writer, cancellationToken: _cts.Token);
        }
        finally
        {
            OutputConsole.Append($"===== Log stopped {DateTime.Now:HH:mm:ss} =====");
            _cts.Dispose();
            _cts = null;
            StopButton.IsEnabled = false;
            StateBar.IsOpen = false;
            UpdateState();
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();

    /// <summary>Stops streaming (used when the app closes).</summary>
    public void StopLog() => _cts?.Cancel();
}

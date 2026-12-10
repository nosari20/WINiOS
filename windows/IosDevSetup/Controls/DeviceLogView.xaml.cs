using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using IosDevSetup.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using VirtualKey = Windows.System.VirtualKey;

namespace IosDevSetup.Controls;

/// <summary>
/// Live log of the device, like Console.app: "Only my app" streams the project's processes, app and
/// extensions (pymobiledevice3 syslog live --regex); "All processes" streams everything. Lines go
/// into a ring buffer; levels, image and text filters apply to it while streaming, and are kept per
/// project. Messages from os_log, Logger and NSLog show up; print() output goes to the app console.
/// </summary>
public sealed partial class DeviceLogView : UserControl
{
    private const string Pymobiledevice3 = "/opt/pymobiledevice3/bin/pymobiledevice3";
    private const int MaxShown = 20000;

    private static AppState State => AppState.Current;
    private static AppSettings Settings => State.Settings;

    private readonly LogBuffer _buffer = new();
    private readonly LogLineParser _parser = new();
    private readonly ObservableCollection<LogEntry> _rows = [];
    private readonly List<LogEntry> _fresh = [];
    private readonly DispatcherQueueTimer _timer;
    private LogFilter _filter = new();
    private long _shownVersion;
    private CancellationTokenSource? _cts;
    private string? _streamApp;
    private bool _loading;

    /// <summary>Raised on the UI thread when streaming starts or stops.</summary>
    public event EventHandler? RunningChanged;

    public bool IsRunning => _cts != null;

    public DeviceLogView()
    {
        InitializeComponent();
        List.ItemsSource = _rows;
        ScopeBox.SelectedIndex = Settings.LogAllProcesses ? 1 : 0;
        LoadProjectFilter();
        State.StatusChanged += (_, _) => UpdateState();
        UpdateState();
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(150);
        _timer.Tick += (_, _) => Pull();
        _timer.Start();
    }

    private bool AppOnly => ScopeBox.SelectedIndex == 0;

    private static string? AppName => State.Status?.ProductName;

    // ------------------------------------------------------------------ appearance (x:Bind functions)
    public static string ShortTime(string time)
    {
        // "2026-12-10 09:38:14.748617" → "09:38:14.748"; "Dec 10 09:38:14" → "09:38:14"
        var space = time.LastIndexOf(' ');
        var clock = space >= 0 ? time[(space + 1)..] : time;
        return clock.Length > 12 ? clock[..12] : clock;
    }

    public static string LevelText(LogLevel level) => level switch
    {
        LogLevel.Debug => "debug",
        LogLevel.Info => "info",
        LogLevel.Default => "notice",
        LogLevel.Error => "error",
        LogLevel.Fault => "fault",
        _ => "",
    };

    public static Brush LevelBackground(LogLevel level) => level switch
    {
        LogLevel.Error => Brush("SystemFillColorCriticalBackgroundBrush"),
        LogLevel.Fault => Brush("SystemFillColorCriticalBrush"),
        _ => new SolidColorBrush(Microsoft.UI.Colors.Transparent),
    };

    public static Brush LevelForeground(LogLevel level) => level switch
    {
        LogLevel.Error => Brush("SystemFillColorCriticalBrush"),
        LogLevel.Fault => Brush("TextOnAccentFillColorPrimaryBrush"),
        LogLevel.Debug => Brush("TextFillColorTertiaryBrush"),
        _ => Brush("TextFillColorSecondaryBrush"),
    };

    public static Brush MessageBrush(LogLevel level) => level switch
    {
        LogLevel.Error or LogLevel.Fault => Brush("SystemFillColorCriticalBrush"),
        LogLevel.Debug => Brush("TextFillColorSecondaryBrush"),
        _ => Brush("TextFillColorPrimaryBrush"),
    };

    public static string Source(string process, string? subsystem) =>
        subsystem == null || subsystem == process ? process : $"{process} {{{subsystem}}}";

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    // ------------------------------------------------------------------ filters
    /// <summary>The project changed: load its filter (each project keeps its own).</summary>
    public void ProjectChanged()
    {
        LoadProjectFilter();
        UpdateState();
    }

    private ProjectPrefs? Prefs => Workspace.Current.IsOpen ? Settings.For(Workspace.Current.Path) : null;

    private void LoadProjectFilter()
    {
        _loading = true;
        var prefs = Prefs;
        SearchBox.Text = prefs?.LogMatch ?? "";
        SubsystemBox.Text = "";
        var hidden = prefs?.LogHiddenLevels ?? ["Debug"];
        foreach (var chip in Chips()) chip.IsChecked = !hidden.Contains((string)chip.Tag);
        _loading = false;
        ApplyFilter(save: false);
    }

    private IEnumerable<ToggleButton> Chips() => [DebugChip, InfoChip, DefaultChip, ErrorChip, FaultChip];

    private void Filter_Changed(object sender, TextChangedEventArgs e) => ApplyFilter(save: true);

    private void Level_Click(object sender, RoutedEventArgs e) => ApplyFilter(save: true);

    private void ApplyFilter(bool save)
    {
        if (_loading || SubsystemBox == null) return;
        var filter = new LogFilter { HiddenLevels = LogLevels.None }.WithSearch(SearchBox.Text);
        foreach (var chip in Chips())
            filter = filter.WithLevel(Enum.Parse<LogLevel>((string)chip.Tag), chip.IsChecked == true);
        filter = filter with
        {
            Subsystem = SubsystemBox.Text.Trim() is { Length: > 0 } sub ? sub : null,
            App = AppOnly ? _streamApp ?? AppName : null,
        };
        if (filter == _filter && _rows.Count > 0) return;
        _filter = filter;
        if (save && Prefs is { } prefs)
        {
            prefs.LogMatch = SearchBox.Text.Trim();
            prefs.LogHiddenLevels = Chips().Where(c => c.IsChecked != true).Select(c => (string)c.Tag).ToList();
            Settings.Save();
        }
        Rebuild();
    }

    // ------------------------------------------------------------------ view
    private void Rebuild()
    {
        var entries = _buffer.Snapshot(_filter, MaxShown, out _shownVersion);
        _rows.Clear();
        foreach (var entry in entries) _rows.Add(entry);
        AfterChange(scroll: true);
    }

    /// <summary>New and grown lines since the last look, a few times a second.</summary>
    private void Pull()
    {
        if (PauseButton.IsChecked == true || _buffer.Version == _shownVersion) return;
        _fresh.Clear();
        _shownVersion = _buffer.CopySince(_shownVersion, _filter, _fresh);
        if (_fresh.Count == 0) { UpdateCounts(); return; }
        var lastId = _rows.Count > 0 ? _rows[^1].Id : -1;
        foreach (var entry in _fresh)
        {
            if (entry.Id > lastId) { _rows.Add(entry); lastId = entry.Id; continue; }
            // A message that grew (continuation lines): refresh it where it is.
            var index = IndexOf(entry.Id);
            if (index >= 0) _rows[index] = entry;
        }
        var excess = _rows.Count - MaxShown;
        for (var i = 0; i < excess; i++) _rows.RemoveAt(0);
        AfterChange(scroll: FollowButton.IsChecked == true);
    }

    private int IndexOf(long id)
    {
        int low = 0, high = _rows.Count - 1;
        while (low <= high)
        {
            var mid = (low + high) / 2;
            var value = _rows[mid].Id;
            if (value == id) return mid;
            if (value < id) low = mid + 1; else high = mid - 1;
        }
        return -1;
    }

    private void AfterChange(bool scroll)
    {
        if (scroll && _rows.Count > 0) List.ScrollIntoView(_rows[^1]);
        UpdateCounts();
    }

    private void UpdateCounts()
    {
        var total = _buffer.Count;
        EmptyView.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (total > 0 && _rows.Count == 0)
        {
            EmptyTitle.Text = $"All {total} lines are hidden by the filters.";
            EmptyText.Text = "Clear the filter text, or turn on more levels (the chips), to see them.";
        }
        else if (total == 0)
        {
            EmptyTitle.Text = IsRunning ? "Waiting for the first line..." : "The device log starts by itself when Run opens your app.";
            EmptyText.Text = "It shows what your app logs with Logger, os_log and NSLog, plus system messages about it. " +
                             "print() output goes to the Console tab instead (Settings > Run > Show the app's console). " +
                             "Debug lines are hidden until you turn on the Debug chip.";
        }
        var stream = IsRunning ? $"Streaming {Description()}" : total > 0 ? "Stopped" : "";
        var shown = total > 0 ? $"{_rows.Count:N0} of {total:N0} lines shown" : "";
        var paused = PauseButton.IsChecked == true ? "view paused" : "";
        StateText.Text = string.Join("  ·  ", new[] { stream, shown, paused, _problem }.Where(s => !string.IsNullOrEmpty(s)));
    }

    private string? _problem;

    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        if (PauseButton.IsChecked != true) Pull();
        UpdateCounts();
    }

    private void Follow_Click(object sender, RoutedEventArgs e)
    {
        if (FollowButton.IsChecked == true && _rows.Count > 0) List.ScrollIntoView(_rows[^1]);
    }

    // ------------------------------------------------------------------ streaming
    private void UpdateState()
    {
        AppItem.Content = AppName is { Length: > 0 } name ? $"Only my app ({name})" : "Only my app";
        StartText.Text = IsRunning ? "Stop" : "Start";
        StartIcon.Glyph = IsRunning ? "" : "";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(StartButton, IsRunning ? "Stop the device log" : "Start the device log");
        if (!IsRunning)
        {
            var ready = State.Status is { DeviceReady: true };
            StartButton.IsEnabled = ready && (!AppOnly || AppName != null);
            _problem = !ready ? "Connect and trust the device to stream its log."
                : AppOnly && AppName == null ? "Open a project to follow its app, or choose All processes." : null;
        }
        UpdateCounts();
    }

    private void ScopeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (StartButton == null) return;  // during InitializeComponent
        Settings.LogAllProcesses = !AppOnly;
        Settings.Save();
        UpdateState();
        // The scope is applied where the log is read: restart the stream with the new one.
        if (IsRunning) { Stop(); DispatcherQueue.TryEnqueue(() => _ = StartWhenStoppedAsync()); }
        else ApplyFilter(save: false);
    }

    private async Task StartWhenStoppedAsync()
    {
        for (var i = 0; i < 50 && IsRunning; i++) await Task.Delay(100);
        await StartAsync();
    }

    private void StartStop_Click(object sender, RoutedEventArgs e)
    {
        if (IsRunning) Stop();
        else _ = StartAsync();
    }

    /// <summary>Starts following the project's app (after Run), unless a log is already running.</summary>
    public void FollowApp()
    {
        if (State.Status?.DeviceReady != true || AppName == null) return;
        if (IsRunning && (!AppOnly || _streamApp == AppName)) return;
        if (IsRunning) Stop();
        ScopeBox.SelectedIndex = 0;
        _ = StartWhenStoppedAsync();
    }

    private string Description() =>
        _streamApp != null ? $"{_streamApp} and its extensions" : "all processes";

    public async Task StartAsync()
    {
        if (IsRunning) return;
        var app = AppOnly ? AppName : null;
        string command;
        if (State.Status?.LauncherInstalled == true)
        {
            // The app and its extensions (a broadcast or widget extension runs as "<App>Broadcast"...):
            // processes whose name starts with the product name. The regex applies to the whole line,
            // "date time Process{image}[pid] <Level>: message". Other names: that process only.
            var processes = app == null ? ""
                : PlainNameRegex().IsMatch(app) ? " -e " + Wsl.Quote($@"^\S+ \S+ {app}[A-Za-z0-9_]*[\[{{]")
                : " --process-name " + Wsl.Quote(app);
            command = "export USBMUXD_SOCKET_ADDRESS=/var/run/usbmuxd NO_COLOR=1 TERM=dumb; " +
                      $"exec {Pymobiledevice3} syslog live{processes}";
        }
        else
        {
            // Without pymobiledevice3: idevicesyslog, filtered here by process name.
            command = "exec idevicesyslog --no-colors" + (app != null ? " --process " + Wsl.Quote(app) : "");
        }

        _streamApp = app;
        _cts = new CancellationTokenSource();
        _parser.Reset();
        ApplyFilter(save: false);
        UpdateState();
        RunningChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            await Wsl.RunAsync(Settings.Distro, command, line =>
            {
                var result = _parser.Feed(line);
                if (result.Entry != null) _buffer.Apply(result);
            }, user: "root", cancellationToken: _cts.Token);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            UpdateState();
            RunningChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Stop() => _cts?.Cancel();

    public void Clear()
    {
        _buffer.Clear();
        _rows.Clear();
        _shownVersion = _buffer.Version;
        UpdateCounts();
    }

    // ------------------------------------------------------------------ copy, save, context
    private IEnumerable<LogEntry> Selected() =>
        List.SelectedItems.OfType<LogEntry>().OrderBy(e => e.Id);

    private static void Copy(IEnumerable<LogEntry> entries)
    {
        var data = new DataPackage();
        data.SetText(string.Join(Environment.NewLine, entries.Select(e => e.Raw)));
        Clipboard.SetContent(data);
    }

    private void Copy_Click(object sender, RoutedEventArgs e) => Copy(_rows);

    private void List_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (ctrl && e.Key == VirtualKey.C) { Copy(Selected()); e.Handled = true; }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = $"device-log-{DateTime.Now:yyyyMMdd-HHmmss}" };
        picker.FileTypeChoices.Add("Log", [".log", ".txt"]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.WindowHandle);
        if (await picker.PickSaveFileAsync() is { } file)
            await File.WriteAllLinesAsync(file.Path, _rows.Select(r => r.Raw));
    }

    private void List_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if ((args.OriginalSource as FrameworkElement)?.DataContext is not LogEntry entry) return;
        args.Handled = true;
        var menu = new MenuFlyout();
        var copy = new MenuFlyoutItem { Text = "Copy", Icon = new FontIcon { Glyph = "" } };
        copy.Click += (_, _) => Copy(List.SelectedItems.Contains(entry) ? Selected() : [entry]);
        menu.Items.Add(copy);
        if (entry.Subsystem is { Length: > 0 } image)
        {
            var only = new MenuFlyoutItem { Text = $"Only lines from {image}" };
            only.Click += (_, _) => SubsystemBox.Text = image;
            menu.Items.Add(only);
        }
        var hide = new MenuFlyoutItem { Text = $"Hide lines from {entry.Process}" };
        hide.Click += (_, _) => SearchBox.Text = "!" + entry.Process;
        menu.Items.Add(hide);
        if (args.TryGetPosition(sender, out var point)) menu.ShowAt(sender, point);
        else menu.ShowAt(args.OriginalSource as FrameworkElement ?? (FrameworkElement)sender);
    }

    [GeneratedRegex("^[A-Za-z0-9_]+$")]
    private static partial Regex PlainNameRegex();
}

using System.Collections.ObjectModel;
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
/// extensions (pymobiledevice3 syslog live --regex); "All processes" streams everything. The stream and
/// its ring buffer are the app's one <see cref="DeviceLogStream"/>, which this view holds while it is
/// started (the command line holds it too); levels, image and text filters apply to the buffer while
/// streaming, and are kept per project. Messages from os_log, Logger and NSLog show up; print() output
/// goes to the app console.
/// </summary>
public sealed partial class DeviceLogView : UserControl
{
    private const int MaxShown = 20000;

    private static AppState State => AppState.Current;
    private static AppSettings Settings => State.Settings;
    private static DeviceLogStream Stream => DeviceLogStream.Shared;

    private readonly LogBuffer _buffer = Stream.Buffer;
    private readonly ObservableCollection<LogEntry> _rows = [];
    private readonly List<LogEntry> _fresh = [];
    private readonly DispatcherQueueTimer _timer;
    private LogFilter _filter = new();
    private long _shownVersion;
    private IDisposable? _hold;     // this view's hold on the stream, while it is started
    private string? _streamApp;     // the app it was started for (null: all processes)
    private bool _loading;

    /// <summary>Raised on the UI thread when streaming starts or stops.</summary>
    public event EventHandler? RunningChanged;

    /// <summary>Raised on the UI thread when the view is stopped (Stop): the window drops the command line's launch
    /// hold too, so the stream stops unless a following log command holds it.</summary>
    public event EventHandler? Stopped;

    /// <summary>The window holds the stream for the latest command-line run or launch (Stop drops it). Set by the
    /// window, which calls <see cref="CommandLineChanged"/> when that changes.</summary>
    public Func<bool>? LaunchHolds { get; set; }

    /// <summary>The view is started (it holds the stream).</summary>
    public bool IsRunning => _hold != null;

    // What the button does now (LogTab.Button): Stop while the tab or a command-line run/launch holds the stream.
    private LogTabButton Button()
    {
        var ready = State.Status is { DeviceReady: true };
        return LogTab.Button(IsRunning, Stream.Running, LaunchHolds?.Invoke() == true, ready && (!AppOnly || AppName != null));
    }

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
        _timer.Tick += (_, _) => Guarded.Run(() => Pull());
        _timer.Start();
        Stream.RunningChanged += () => DispatcherQueue.Post(OnStreamRunningChanged);
    }

    /// <summary>The tool ended by itself (the device went away): the view stops, as the stream did.</summary>
    private void OnStreamRunningChanged()
    {
        if (!Stream.Running && _hold != null)
        {
            _hold.Dispose();
            _hold = null;
            RunningChanged?.Invoke(this, EventArgs.Empty);
        }
        UpdateState();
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
        var stream = LogTab.Status(IsRunning, Stream.Running, Description(), total);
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
        var button = Button();
        StartText.Text = button.Stop ? "Stop" : "Start";
        StartIcon.Glyph = button.Stop ? "" : "";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(StartButton, button.Stop ? "Stop the device log" : "Start the device log");
        StartButton.IsEnabled = button.Enabled;
        var ready = State.Status is { DeviceReady: true };
        _problem = button.Stop ? null
            : !ready ? "Connect and trust the device to stream its log."
            : AppOnly && AppName == null ? "Open a project to follow its app, or choose All processes." : null;
        UpdateCounts();
    }

    private void ScopeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (StartButton == null) return;  // during InitializeComponent
        Settings.LogAllProcesses = !AppOnly;
        Settings.Save();
        UpdateState();
        // The scope is applied where the log is read: hold the stream with the new one (it restarts).
        if (IsRunning) Restart();
        else ApplyFilter(save: false);
    }

    // A new hold for the current scope, then the old one released: the stream doesn't stop in between.
    private void Restart()
    {
        var old = _hold;
        _hold = null;
        Start();
        old?.Dispose();
    }

    private void StartStop_Click(object sender, RoutedEventArgs e) => Toggle();

    /// <summary>What the button does (<see cref="LogTab.Button"/>): Stop or Start.</summary>
    public void Toggle()
    {
        var button = Button();
        if (!button.Enabled) return;
        if (button.Stop) Stop();
        else Start();
    }

    /// <summary>The window took or dropped its command-line launch hold: the button may change.</summary>
    public void CommandLineChanged() => UpdateState();

    /// <summary>Starts following the project's app (after Run), unless a log is already running.</summary>
    public void FollowApp()
    {
        if (State.Status?.DeviceReady != true || AppName == null) return;
        if (IsRunning && (!AppOnly || _streamApp == AppName)) return;
        var old = _hold;   // released once the new hold is taken: the stream doesn't stop in between
        _hold = null;
        ScopeBox.SelectedIndex = 0;
        Start();
        old?.Dispose();
    }

    // What the stream reads now: the command line may have widened it to all processes.
    private string Description() =>
        Stream.App is { } app ? $"{app} and its extensions" : "all processes";

    /// <summary>Starts the view: holds the stream for the scope chosen (Only my app, or All processes).</summary>
    public void Start()
    {
        if (IsRunning) return;
        var app = AppOnly ? AppName : null;
        _streamApp = app;
        _hold = Stream.Hold(app);
        ApplyFilter(save: false);
        UpdateState();
        RunningChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Stops the view: releases its hold, if it has one, and the window drops the command-line launch's
    /// (the stream goes on only while a following log command holds it). Also when only the command line holds it.</summary>
    public void Stop()
    {
        if (_hold == null && !Stream.Running) return;
        var hold = _hold;
        _hold = null;
        Stopped?.Invoke(this, EventArgs.Empty);   // the launch hold first: one restart less if it read another app
        hold?.Dispose();
        UpdateState();
        if (hold != null) RunningChanged?.Invoke(this, EventArgs.Empty);
    }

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
}

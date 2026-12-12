using IosDevSetup.Controls;
using IosDevSetup.Models;
using IosDevSetup.Pages;
using IosDevSetup.Services;
using IosDevSetup.Services.Screen;
using IosDevSetup.Services.Terminal;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;
using VirtualKey = Windows.System.VirtualKey;
using VirtualKeyModifiers = Windows.System.VirtualKeyModifiers;

namespace IosDevSetup;

/// <summary>
/// The IDE shell: menus and toolbar on top, views on the left rail (Project, Screen, Device,
/// Environment, Settings), the project explorer, a bottom panel (Output, Issues, Tests, Device log,
/// Console, Crashes, Monitor) and a status bar. Every command has an id and runs through
/// <see cref="RunCommandAsync"/>, whether it comes from a menu, a button, a shortcut, the command
/// palette or the command line.
/// </summary>
public sealed partial class MainWindow : Window
{
    // Views are created once so running work and output survive switching.
    private readonly ProjectPage _project = new();
    private readonly SetupPage _setup = new();
    private readonly DevicePage _device = new();
    private readonly ScreenPage _screen = new();
    private readonly SettingsPage _settings = new();
    private readonly EditorView _code = new();
    private bool _closeConfirmed;           // the user said what to do with unsaved editor changes
    private bool _savingBeforeCommand;      // editor saves made by Build/Run don't trigger build-on-save
    private bool _keepTabState = true;      // off while tabs close for a project switch
    private string? _lastEditorProblem;
    private Window? _screenWindow;

    private readonly Dictionary<string, ConsoleView> _consoles = [];
    private readonly DispatcherQueueTimer _clock;
    private readonly DispatcherQueueTimer _gitTimer;
    private List<CommandInfo> _commands = [];
    private Keybindings _keys = Keybindings.Create(null);
    private DateTime _keysWritten;
    private string _view = "project";
    private bool _firstStatus = true;
    private bool _appsListed;
    private int _issueIndex = -1;
    private DateTime? _stallNoticeFor;

    private static AppState State => AppState.Current;
    private static AppSettings Settings => State.Settings;
    private static BuildService Build => BuildService.Current;
    private static Workspace Ws => Workspace.Current;

    private nint Hwnd => WinRT.Interop.WindowNative.GetWindowHandle(this);

    private sealed record CommandInfo(string Id, string Title, string Glyph = "");

    public MainWindow()
    {
        // Before InitializeComponent: it creates the Terminal view, which reads the shared sessions.
        TerminalSessions.Init(a => DispatcherQueue.Post(() => a()), () => Settings.ProjectPath, () => Settings.Distro);
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        SystemBackdrop = new MicaBackdrop();
        ApplyTheme();

        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);
        PlaceWindow();

        LoadKeybindings();
        _commands = BuildCommandList();
        SetUpOutput();
        SetUpLayout();
        SetUpShortcuts();
        LabelMenus();

        // Pages and controls talk to the window through these.
        _project.Execute = id => _ = RunCommandAsync(id);
        _project.OpenRecent = OpenProjectAsync;
        _setup.Execute = id => _ = RunCommandAsync(id);
        _device.Execute = id => _ = RunCommandAsync(id);
        _screen.Execute = id => _ = RunCommandAsync(id);
        _settings.Execute = id => _ = RunCommandAsync(id);
        _settings.AppearanceChanged += (_, _) =>
        {
            ApplyTheme();
            if (Settings.Theme != App.StartTheme)
                ShowNotice(InfoBarSeverity.Informational, "Theme changed",
                    "A few colors (log levels, status icons) switch when iOS Dev Setup restarts.", null);
        };
        EditorLauncher.InApp = (file, line, column) =>
        {
            if (!_code.TryOpen(file, line, column)) return false;
            Navigate("code");
            return true;
        };
        _code.CommandRequested += (_, id) => _ = RunCommandAsync(id);
        _code.Notice += (_, notice) =>
        {
            _lastEditorProblem = notice.Message;
            ShowNotice(InfoBarSeverity.Warning, notice.Title, notice.Message, null);
        };
        _code.DialogRoot = () => Root.XamlRoot;
        _code.Zoomed += (_, size) =>
        {
            Settings.EditorFontSize = size;
            TerminalPanel.TerminalFontSize = size;
            Settings.Save();
        };
        _code.DocumentsChanged += (_, _) => SaveTabs();
        _code.DocumentsChanged += (_, _) => ShowCursor();
        _code.CursorChanged += (_, _) => ShowCursor();
        _code.Saved += (_, doc) =>
        {
            // Saves made before a build or run don't start another one.
            if (_savingBeforeCommand || !Settings.BuildOnSave || !doc.Path.EndsWith(".swift", StringComparison.OrdinalIgnoreCase)) return;
            if (!Build.IsRunning && Build.CanBuild) _ = RunCommandAsync("build");
        };
        _settings.EditorRuntimeMissing = () => _code.RuntimeMissing;
        AppWindow.Closing += async (_, args) =>
        {
            if (_closeConfirmed || !_code.HasUnsaved) return;
            args.Cancel = true;
            if (!await _code.ConfirmUnsavedAsync()) return;
            _closeConfirmed = true;
            Close();
        };
        DeviceMenu.Navigate = Navigate;
        DeviceMenu.Failed += (title, message) => ShowNotice(InfoBarSeverity.Error, title, message, Output.Device);
        AccountMenu.Navigate = Navigate;
        AccountMenu.Failed += (title, message) => ShowNotice(InfoBarSeverity.Error, title, message, Output.General);
        Explorer.OpenRequested += (_, _) => _ = RunCommandAsync("open-folder");
        Explorer.NewRequested += (_, _) => _ = RunCommandAsync("new-project");
        Explorer.Notice += (_, text) => ShowNotice(InfoBarSeverity.Warning, text, "Choose the code editor in Settings.", null);
        Explorer.SourceSaved += (_, _) => { if (Settings.BuildOnSave && !Build.IsRunning && Build.CanBuild) _ = RunCommandAsync("build"); };
        Explorer.Problem += (_, p) => ShowNotice(InfoBarSeverity.Warning, p.Title, p.Message, null);
        // Before the explorer renames or deletes: nothing with unsaved changes on it, and its tabs closed.
        Explorer.UnsavedFileIn = item =>
            _code.Documents.FirstOrDefault(d => d.IsDirty && FileOps.IsSameOrInside(d.Path, item)) is { } dirty
                ? Path.GetFileName(dirty.Path) : null;
        Explorer.ReleaseFiles = async item =>
        {
            var open = _code.Documents.Where(d => FileOps.IsSameOrInside(d.Path, item)).ToList();
            foreach (var doc in open)
                if (!await _code.CloseTabAsync(doc)) return null;
            return open.Select(d => d.Path).ToList();
        };
        IssuesPanel.CountsChanged += (_, _) => UpdateIssueCounts();
        DeviceLog.Stopped += (_, _) => DropLaunchLogHold();
        DeviceLog.LaunchHolds = () => _launchLogHold != null;
        DeviceLog.RunningChanged += (_, _) => { LogTab.Text = DeviceLog.IsRunning ? "Device log ●" : "Device log"; UpdateAppStatus(); };
        AppConsole.RunningChanged += (_, _) => { ConsoleTab.Text = AppConsole.IsRunning ? "Console ●" : "Console"; UpdateAppStatus(); };
        AppConsole.AppQuitReport = (product, openedAt) => { Build.AppEnded(); return ShowAppQuitAsync(product, openedAt); };
        TestsPanel.RunRequested += (_, filter) => _ = RerunTestsAsync(filter);
        TestsPanel.Notice += (_, text) => ShowNotice(InfoBarSeverity.Warning, text, "", null);
        IssuesPanel.Notice += (_, text) => ShowNotice(InfoBarSeverity.Warning, text, "", null);
        TestsPanel.SummaryChanged += (_, _) => { UpdateTestsStatus(); UpdateProblems(); };
        CrashesPanel.Notice += (_, text) => ShowNotice(InfoBarSeverity.Warning, text, "", Output.Device);

        Build.Log = Output.To(Output.Build);
        Build.SignIn = _ =>
        {
            // From the command line, no one may be at the window to sign in: say so instead of waiting.
            if (_commandLine is not { } report) return AccountMenu.SignInAsync();
            report("Sign in with your Apple ID in iOS Dev Setup (the account menu at the top right), then run this again.");
            return Task.FromResult(false);
        };
        Build.ConsoleLauncher = AppConsole.LaunchAsync;
        Build.Attach(DispatcherQueue);
        Build.Changed += (_, _) => UpdateBuildUi();
        Build.Finished += (_, _) => { OnFinished(); UpdateProblems(); };
        Build.AppOpened += (_, product) =>
        {
            // A command-line --console opens the console whatever the setting says.
            var console = Settings.ConsoleOnRun || AppConsole.IsRunning;
            if (Settings.LogOnRun)
            {
                if (!console) ShowDock("log");
                DeviceLog.FollowApp();
            }
            if (console) ShowDock("console");
            MonitorPanel.Follow(product);
            _ = UpdateExpiryAsync(force: true);
            UpdateAppStatus();
        };

        Ws.Init();
        if (Ws.IsOpen) _code.Restore(Settings.For(Ws.Path).OpenFiles);
        Ws.Changed += (_, _) => { UpdateProjectUi(); DeviceLog.ProjectChanged(); _ = UpdateGitAsync(); RefreshVsCodeTasks(); };
        State.StatusChanged += (_, _) => OnStatus();
        State.RefreshingChanged += (_, _) =>
        {
            CheckingRing.IsActive = State.IsRefreshing;
            CheckingText.Text = State.IsRefreshing ? "Checking..."
                : State.Status is { } s ? $"Checked {s.CheckedAt:HH:mm}" : "";
        };

        _clock = DispatcherQueue.CreateTimer();
        _clock.Interval = TimeSpan.FromSeconds(1);
        _clock.Tick += (_, _) => Guarded.Run(() => UpdateActivity());
        _gitTimer = DispatcherQueue.CreateTimer();
        _gitTimer.Interval = TimeSpan.FromSeconds(20);
        _gitTimer.Tick += (_, _) => Guarded.Run(() => _ = UpdateGitAsync());
        _gitTimer.Start();

        Notifier.Clicked += () => DispatcherQueue.Post(() => WindowChrome.BringToFront(Hwnd));
        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated) return;
            if (Build.Phase is not BuildPhase.Running) WindowChrome.SetProgress(Hwnd, WindowChrome.Progress.None);
            ReloadKeybindingsIfChanged();
            _code.CheckDisk();  // files changed elsewhere (outside the project too) while the window was away
            Explorer.RefreshIfUnwatched();
        };

        ConfigBox.SelectedIndex = Settings.Configuration == "release" ? 1 : 0;
        Nav.SelectedItem = ProjectItem;
        UpdateProjectUi();
        UpdateBuildUi();
        _ = UpdateGitAsync();
        RefreshVsCodeTasks();

        Closed += (_, _) =>
        {
            // The controls are going away: no timer tick or queued callback may touch them after this.
            Guarded.Ended = true;
            SaveTabs();
            SavePlacement();
            Build.Stop();
            DeviceLog.Stop();
            DeviceLogStream.Shared.Shutdown();
            AppConsole.Stop();
            MonitorPanel.Stop();
            TerminalSessions.Shared.CloseAll();
            // Stop for good first: closing the pop-out shows the page again, which must not start a run.
            ScreenServer.Shared.Shutdown();
            _screen.SetShown(false);
            _screenWindow?.Close();
            _screen.SetShown(false);
            UsbmuxBridge.Stop();
            Notifier.Unregister();
            CommandServer.Stop();
        };
        State.Start(DispatcherQueue);
    }

    /// <summary>Called once the window is shown: maximize if it was, and start the command server.</summary>
    public void OnShown()
    {
        if (Settings.WindowMaximized && AppWindow.Presenter is OverlappedPresenter presenter) presenter.Maximize();
        CommandServer.Start(this);
        if (AppSettings.LoadProblem is { } problem)
            ShowNotice(InfoBarSeverity.Warning, "Settings couldn't be read", problem, null, CommandButton("Open the data folder", "data-folder"));
        // Keep keyboard focus off the menu bar at start (no focus rectangle on "File").
        DispatcherQueue.Post(DispatcherQueuePriority.Low, () => Nav.Focus(FocusState.Programmatic));
    }

    // ------------------------------------------------------------------ window placement
    private void PlaceWindow()
    {
        var scale = WindowChrome.GetDpiForWindow(Hwnd) / 96.0;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(760 * scale);
            presenter.PreferredMinimumHeight = (int)(520 * scale);
        }
        if (Settings.WindowBounds is [var x, var y, var w, var h] && w > 200 && h > 200)
        {
            var rect = new RectInt32(x, y, w, h);
            // Only where a display still is (a monitor may have been unplugged).
            if (DisplayArea.GetFromRect(rect, DisplayAreaFallback.None) is { } display)
            {
                var work = display.WorkArea;
                rect.Width = Math.Min(rect.Width, work.Width);
                rect.Height = Math.Min(rect.Height, work.Height);
                AppWindow.MoveAndResize(rect);
                return;
            }
        }
        // First run: 1360x880, but never larger than 92% of the screen (laptops at 150%).
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var width = Math.Min((int)(1360 * scale), (int)(area.Width * 0.92));
        var height = Math.Min((int)(880 * scale), (int)(area.Height * 0.92));
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
    }

    private void SavePlacement()
    {
        if (WindowChrome.GetPlacement(Hwnd) is not { } p) return;
        Settings.WindowBounds = [p.X, p.Y, p.Width, p.Height];
        Settings.WindowMaximized = p.Maximized;
        Settings.Save();
    }

    public void ApplyTheme()
    {
        _popOutThemeChanged?.Invoke();
        Root.RequestedTheme = Settings.Theme switch { "light" => ElementTheme.Light, "dark" => ElementTheme.Dark, _ => ElementTheme.Default };
        // Minimize, maximize and close are drawn by Windows: tell it the theme.
        AppWindow.TitleBar.PreferredTheme = Settings.Theme switch
        {
            "light" => TitleBarTheme.Light,
            "dark" => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
        var compact = Settings.Compact;
        const string density = "ms-appx:///Microsoft.UI.Xaml/DensityStyles/Compact.xaml";
        var merged = Root.Resources.MergedDictionaries;
        var existing = merged.FirstOrDefault(d => d.Source?.OriginalString == density);
        if (compact && existing == null) merged.Add(new ResourceDictionary { Source = new Uri(density) });
        else if (!compact && existing != null) merged.Remove(existing);
        _code.Compact = compact;
        _code.EditorFontSize = Settings.EditorFontSize;
        TerminalPanel.TerminalFontSize = Settings.EditorFontSize;
    }

    // ------------------------------------------------------------------ layout
    private void SetUpLayout()
    {
        DevicePane.CanPopOut = true;
        DevicePane.RunCommand = c => { _ = RunCommandAsync(c); return true; };
        DevicePane.Keys = _keys.ForScreen();
        _screen.RemoteKeys = _keys.ForScreen();
        TerminalPanel.Keys = _keys.ForTerminal();
        TerminalPanel.RunCommand = id =>
        {
            // A command from the page proves the terminal had the keyboard (toggle-terminal needs that).
            // The command runs synchronously up to its first await, which is before it reads the flag.
            _terminalSource = true;
            try { _ = RunCommandAsync(id); }
            finally { _terminalSource = false; }
        };
        ApplyExplorer();
        ApplyDevice();
        ApplyDock();

        DeviceSplitter.Dragged += delta =>
            DeviceColumn.Width = new GridLength(Math.Clamp(DeviceColumn.ActualWidth - delta, 280, Math.Max(280, Body.ActualWidth / 2)));
        DeviceSplitter.DragCompleted += () => { Settings.DeviceWidth = DeviceColumn.ActualWidth; Settings.Save(); };
        ExplorerSplitter.Dragged += delta =>
            ExplorerColumn.Width = new GridLength(Math.Clamp(ExplorerColumn.ActualWidth + delta, 160, Math.Max(200, Body.ActualWidth - 360)));
        ExplorerSplitter.DragCompleted += () => { Settings.ExplorerWidth = ExplorerColumn.ActualWidth; Settings.Save(); };
        DockSplitter.Dragged += delta =>
            DockRow.Height = new GridLength(Math.Clamp(DockRow.ActualHeight - delta, 100, MaxDockHeight()));
        DockSplitter.DragCompleted += () => { Settings.DockHeight = DockRow.ActualHeight; Settings.Save(); };

        // The menu bar sits in the title bar: let clicks through to it.
        Menus.SizeChanged += (_, _) => UpdateTitleBarRegions();
        AppTitleBar.SizeChanged += (_, _) => UpdateTitleBarRegions();
        // Small windows: the page keeps room, the explorer folds away, the toolbar gets compact.
        Main.SizeChanged += (_, _) => FitDock();
        Body.SizeChanged += (_, _) => { ApplyExplorer(); ApplyDevice(); };
        Toolbar.SizeChanged += (_, _) => FitToolbar();
    }

    private void UpdateTitleBarRegions()
    {
        if (Menus.XamlRoot == null) return;
        var scale = Menus.XamlRoot.RasterizationScale;
        var bounds = Menus.TransformToVisual(null).TransformBounds(new Rect(0, 0, Menus.ActualWidth, Menus.ActualHeight));
        var rect = new RectInt32((int)(bounds.X * scale), (int)(bounds.Y * scale),
            (int)Math.Ceiling(bounds.Width * scale), (int)Math.Ceiling(bounds.Height * scale));
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(NonClientRegionKind.Passthrough, [rect]);
    }

    /// <summary>The explorer shows the project's files: only on the Project view, and only when there's room.</summary>
    private void ApplyExplorer()
    {
        var wanted = Settings.ExplorerVisible;
        var show = wanted && _view is "project" or "code" &&(Body.ActualWidth == 0 || Body.ActualWidth >= 720);
        Explorer.Visibility = ExplorerSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ExplorerColumn.Width = show ? new GridLength(Math.Clamp(Settings.ExplorerWidth, 160, Math.Max(160, Body.ActualWidth / 3))) : new GridLength(0);
        ExplorerMenuItem.IsChecked = wanted;
    }

    /// <summary>The device screen sits to the right of the code, on the Code view only.</summary>
    private void ApplyDevice()
    {
        var wanted = Settings.DeviceVisible;
        var show = wanted && _view == "code";
        DeviceBorder.Visibility = DeviceSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        DeviceColumn.Width = show ? new GridLength(Math.Clamp(Settings.DeviceWidth, 280, Math.Max(280, Body.ActualWidth / 2))) : new GridLength(0);
        DevicePane.Active = show;
        DeviceMenuItem.IsChecked = wanted;
        DeviceToggle.IsChecked = wanted;
    }

    private void DeviceToggle_Click(object sender, RoutedEventArgs e) => ToggleDevice();

    private void ToggleDevice()
    {
        Settings.DeviceVisible = !Settings.DeviceVisible;
        Settings.Save();
        if (Settings.DeviceVisible && _view != "code") Navigate("code");
        ApplyDevice();
    }

    private void ApplyDock()
    {
        var show = Settings.DockVisible;
        Dock.Visibility = DockSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        PanelMenuItem.IsChecked = show;
        FitDock();
    }

    /// <summary>Views need this much height above the panel (the Screen view more).</summary>
    private double MinPageHeight => _view switch { "screen" => 320, "project" => 180, _ => 220 };

    private double MaxDockHeight() => Math.Max(100, Main.ActualHeight - MinPageHeight - NoticeBar.ActualHeight);

    private void FitDock()
    {
        if (!Settings.DockVisible) { DockRow.Height = new GridLength(0); return; }
        var height = Math.Clamp(Settings.DockHeight, 100, 900);
        if (Main.ActualHeight > 0) height = Math.Min(height, MaxDockHeight());
        DockRow.Height = new GridLength(height);
    }

    private void FitToolbar()
    {
        var width = Toolbar.ActualWidth;
        DeviceToggle.Visibility = width < 900 ? Visibility.Collapsed : Visibility.Visible;
        ProjectText.Visibility = width < 980 ? Visibility.Collapsed : Visibility.Visible;
        ProjectText.MaxWidth = width < 1200 ? 130 : 220;
        ConfigBox.Width = width < 1100 ? 96 : 112;
        DeviceMenu.Compact = width < 1150;
        AccountMenu.Compact = width < 1150;
        DeviceChevron.Visibility = width < 900 ? Visibility.Collapsed : Visibility.Visible;
        ActivityBorder.Margin = new Thickness(width < 1000 ? 4 : 12, 0, width < 1000 ? 4 : 12, 0);
    }

    private void ToggleExplorer()
    {
        Settings.ExplorerVisible = !Settings.ExplorerVisible;
        Settings.Save();
        if (Settings.ExplorerVisible && _view is not ("project" or "code")) Navigate("project");
        ApplyExplorer();
    }

    private void ToggleDock()
    {
        Settings.DockVisible = !Settings.DockVisible;
        Settings.Save();
        ApplyDock();
    }

    /// <summary>Shows the panel on a tab: "output", "issues", "tests", "log", "console", "crashes", "monitor", "terminal".</summary>
    private void ShowDock(string tab, string? channel = null)
    {
        if (!Settings.DockVisible) { Settings.DockVisible = true; Settings.Save(); ApplyDock(); }
        DockTabs.SelectedItem = tab switch
        {
            "issues" => IssuesTab,
            "tests" => TestsTab,
            "log" => LogTab,
            "console" => ConsoleTab,
            "crashes" => CrashesTab,
            "monitor" => MonitorTab,
            "terminal" => TerminalTab,
            _ => OutputTab,
        };
        if (channel != null && _consoles.ContainsKey(channel)) ChannelBox.SelectedItem = channel;
    }

    private bool _terminalSource;   // the command being run came from the terminal page

    /// <summary>Ctrl+`: hides the panel when the terminal has the keyboard, else shows it, on the terminal.</summary>
    private void ToggleTerminal()
    {
        var focused = Root.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null;
        var inTerminal = Settings.DockVisible && DockTab == "terminal" && (_terminalSource || IsWithin(focused, TerminalPanel));
        if (inTerminal)
        {
            ToggleDock();
            if (_view == "code" && _code.Current != null) _code.FocusEditor();
            return;
        }
        ShowDock("terminal");
        if (TerminalSessions.Shared.Tabs.Count == 0) TerminalPanel.NewTerminal(TerminalKind.PowerShell);
        TerminalPanel.FocusCurrent();
    }

    private void ShowNewTerminal(TerminalKind kind)
    {
        ShowDock("terminal");
        TerminalPanel.NewTerminal(kind);
        TerminalPanel.FocusCurrent();
    }

    private string DockTab => DockTabs.SelectedItem?.Tag as string ?? "output";

    private void DockTabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (DockContent == null || ChannelBox == null) return;  // while loading
        var tab = DockTab;
        OutputHost.Visibility = ChannelBox.Visibility = tab == "output" ? Visibility.Visible : Visibility.Collapsed;
        IssuesPanel.Visibility = tab == "issues" ? Visibility.Visible : Visibility.Collapsed;
        TestsPanel.Visibility = tab == "tests" ? Visibility.Visible : Visibility.Collapsed;
        DeviceLog.Visibility = tab == "log" ? Visibility.Visible : Visibility.Collapsed;
        AppConsole.Visibility = tab == "console" ? Visibility.Visible : Visibility.Collapsed;
        CrashesPanel.Visibility = tab == "crashes" ? Visibility.Visible : Visibility.Collapsed;
        MonitorPanel.Visibility = tab == "monitor" ? Visibility.Visible : Visibility.Collapsed;
        TerminalPanel.Visibility = tab == "terminal" ? Visibility.Visible : Visibility.Collapsed;
        ClearDockButton.Visibility = tab is "crashes" or "monitor" ? Visibility.Collapsed : Visibility.Visible;
        if (tab == "crashes") CrashesPanel.Shown();
        if (tab == "console") AppConsole.Shown();
    }

    private void ClearDock_Click(object sender, RoutedEventArgs e)
    {
        switch (DockTab)
        {
            case "issues": Build.Issues.Clear(); UpdateProblems(); break;
            case "tests": TestsPanel.Clear(); UpdateProblems(); break;
            case "log": DeviceLog.Clear(); break;
            case "console": AppConsole.Clear(); break;
            case "terminal": TerminalPanel.ClearCurrent(); break;
            default:
                if (ChannelBox.SelectedItem is string channel && _consoles.TryGetValue(channel, out var console)) console.Clear();
                break;
        }
    }

    // ------------------------------------------------------------------ output
    private void SetUpOutput()
    {
        foreach (var channel in Output.Channels)
        {
            var console = new ConsoleView { ShowToolbar = true, OpenFile = OpenFileFromOutput };
            _consoles[channel] = console;
            Output.Attach(channel, ScreenshotMode.On ? line => console.Append(ScreenshotMode.Text(line)) : console.Append);
            ChannelBox.Items.Add(channel);
        }
        ChannelBox.SelectedItem = Output.Build;
        Output.Reveal = channel => DispatcherQueue.Post(() => ShowDock("output", channel));
    }

    private void OpenFileFromOutput(string file, int line, int column)
    {
        if (!EditorLauncher.OpenFile(file, line, column))
            ShowNotice(InfoBarSeverity.Warning, $"Couldn't open {Path.GetFileName(file)}", "Choose the code editor in Settings.", null);
    }

    private void ChannelBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ChannelBox.SelectedItem is string channel && _consoles.TryGetValue(channel, out var console))
            OutputHost.Content = console;
    }

    /// <summary>A message above the view, with the buttons that act on it (or a link to the output that explains it).</summary>
    private void ShowNotice(InfoBarSeverity severity, string title, string message, string? channel, params Button[] actions)
    {
        _commandLine?.Invoke(message.Length > 0 ? $"{title}: {message}" : title);
        NoticeBar.Severity = severity;
        NoticeBar.Title = title;
        NoticeBar.Message = message;
        var buttons = actions.ToList();
        if (channel != null)
        {
            var output = new Button { Content = "Show output" };
            output.Click += (_, _) => { NoticeBar.IsOpen = false; ShowDock("output", channel); };
            buttons.Add(output);
        }
        NoticeBar.ActionButton = buttons.Count > 0 ? buttons[0] : null;
        NoticeBar.Content = buttons.Count > 1 ? new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 8), Children = { } } : null;
        if (NoticeBar.Content is StackPanel more) foreach (var b in buttons.Skip(1)) more.Children.Add(b);
        NoticeBar.IsOpen = true;
    }

    /// <summary>A notice button that runs a command and closes the notice.</summary>
    private Button CommandButton(string label, string command)
    {
        var button = new Button { Content = label };
        button.Click += (_, _) => { NoticeBar.IsOpen = false; _ = RunCommandAsync(command); };
        return button;
    }

    // ------------------------------------------------------------------ views
    private void Navigate(string tag)
    {
        if (tag == "settings") { Nav.SelectedItem = Nav.SettingsItem; return; }
        foreach (var item in Nav.MenuItems.OfType<NavigationViewItem>())
        {
            if (item.Tag as string == tag) { Nav.SelectedItem = item; return; }
        }
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var tag = args.IsSettingsSelected ? "settings" : (args.SelectedItem as NavigationViewItem)?.Tag as string ?? "project";
        _view = tag;
        PageHost.Content = tag switch
        {
            "settings" => _settings,
            "screen" => _screenWindow == null ? _screen : ScreenElsewhere(),
            "device" => _device,
            "environment" => _setup,
            "code" => _code,
            _ => _project,
        };
        _screen.SetShown(_screenWindow != null || tag == "screen");
        ApplyExplorer();
        ApplyDevice();
        FitDock();
        ShowCursor();
        if (tag == "device" && !_appsListed && State.Status is { DeviceReady: true, LauncherInstalled: true })
        {
            _appsListed = true;
            _ = _device.RefreshAppsAsync();
        }
    }

    // The cursor of the Code view's current tab, in the status bar (Monaco's Ctrl+G goes to a line).
    private void ShowCursor()
    {
        var doc = _view == "code" ? _code.Current : null;
        StatusCursor.Visibility = doc != null ? Visibility.Visible : Visibility.Collapsed;
        if (doc != null) StatusCursor.Text = $"Ln {doc.Line}, Col {doc.Column}";
    }

    // ------------------------------------------------------------------ state → UI
    private void OnStatus()
    {
        var todo = _setup.Steps.Count(s => s.State == StepState.Todo);
        SetupBadge.Value = todo;
        SetupBadge.Visibility = todo > 0 ? Visibility.Visible : Visibility.Collapsed;
        StatusEnvironment.Visibility = todo > 0 ? Visibility.Visible : Visibility.Collapsed;
        EnvironmentText.Text = todo == 1 ? "1 step to do" : $"{todo} steps to do";
        AutomationProperties.SetName(StatusEnvironment, "Environment: " + EnvironmentText.Text);
        CheckingText.Text = State.IsRefreshing ? "Checking..." : State.Status is { } st ? $"Checked {st.CheckedAt:HH:mm}" : "";

        // First run, or tools missing: start on the checklist.
        if (_firstStatus && State.Status != null)
        {
            _firstStatus = false;
            if (todo > 0 && !Ws.IsProject) Navigate("environment");
        }
        UpdateProjectUi();
        UpdateBuildUi();
        _ = UpdateExpiryAsync();
    }

    // This copy of the app, which VS Code's tasks run.
    private static string AppExe => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "iOSDevSetup.exe");

    private string? _tasksCheckedFor;

    // A tasks.json this app wrote for a copy of it elsewhere (moved, or another PC) names this one again.
    private void RefreshVsCodeTasks()
    {
        if (!Ws.IsOpen || string.Equals(_tasksCheckedFor, Ws.Path, StringComparison.OrdinalIgnoreCase)) return;
        _tasksCheckedFor = Ws.Path;
        if (VsCodeSetup.RefreshTasks(Ws.Path, AppExe, Wsl.TryToWslPath(AppExe)))
            Output.To(Output.General)("Updated .vscode\\tasks.json: it named another copy of iOS Dev Setup.");
    }

    private void UpdateProjectUi()
    {
        var name = Ws.IsOpen ? Ws.Name : "No project";
        ProjectText.Text = name;
        ToolTipService.SetToolTip(ProjectButton, Ws.IsOpen ? $"{name}\n{Ws.Path}" : "Open or create a project");
        AutomationProperties.SetName(ProjectButton, "Project: " + name);
        WindowTitle.Text = Ws.IsOpen ? $"{name} - iOS Dev Setup" : "iOS Dev Setup";
        AppWindow.Title = WindowTitle.Text;
        EditorMenuItem.Text = EditorLauncher.EditorName() is { } editor ? $"Open in {editor}" : "Open in editor";

        RecentMenu.Items.Clear();
        foreach (var path in Ws.Recent)
        {
            var item = new MenuFlyoutItem { Text = path, IsEnabled = Directory.Exists(path) };
            var target = path;
            item.Click += async (_, _) => await OpenProjectAsync(target);
            RecentMenu.Items.Add(item);
        }
        if (RecentMenu.Items.Count > 0)
        {
            RecentMenu.Items.Add(new MenuFlyoutSeparator());
            var clear = new MenuFlyoutItem { Text = "Clear recent" };
            clear.Click += (_, _) => Ws.ClearRecent();
            RecentMenu.Items.Add(clear);
        }
        UpdateSwitching();
    }

    /// <summary>No switching project while a command runs: it would act on the other project's app.</summary>
    private void UpdateSwitching()
    {
        var idle = !Build.IsRunning;
        ProjectButton.IsEnabled = idle;
        RecentMenu.IsEnabled = idle && RecentMenu.Items.Count > 0;
        CloseProjectItem.IsEnabled = idle && Ws.IsOpen;
    }

    private void UpdateBuildUi()
    {
        var running = Build.IsRunning;
        RunButton.IsEnabled = BuildButton.IsEnabled = !running;
        StopButton.IsEnabled = Build.CanStop;
        var stopTip = running ? $"Stop {Build.Command} ({_keys.AllShortcutsFor("stop")})"
            : Build.AppOpenedAt != null ? $"Close the app on the device ({_keys.AllShortcutsFor("stop")})" : "Stop";
        ToolTipService.SetToolTip(StopButton, stopTip);
        AutomationProperties.SetName(StopButton, running ? "Stop" : Build.AppOpenedAt != null ? "Close the app" : "Stop");
        if (running) _clock.Start(); else _clock.Stop();
        UpdateSwitching();
        UpdateAppStatus();
        UpdateActivity();
    }

    private DateTime _expiryCheckedAt;
    private string? _expiryFor;

    /// <summary>
    /// A free Apple ID signs for 7 days: the status bar counts down for the project's app (read from the
    /// device's provisioning profiles after Run, and when the device or project changes).
    /// </summary>
    private async Task UpdateExpiryAsync(bool force = false)
    {
        var s = State.Status;
        var bundle = s?.BundleId;
        if (s is not { DeviceReady: true, LauncherInstalled: true } || bundle == null || !Ws.IsProject)
        {
            StatusExpiry.Visibility = Visibility.Collapsed;
            return;
        }
        if (!force && _expiryFor == bundle && DateTime.Now - _expiryCheckedAt < TimeSpan.FromMinutes(30)) return;
        _expiryFor = bundle;
        _expiryCheckedAt = DateTime.Now;
        var profiles = await Actions.ListProfilesAsync();
        if (profiles == null) return;
        LearnTeams(profiles);
        if (Actions.ExpiryFor(profiles, bundle) is not { } expires)
        {
            StatusExpiry.Visibility = Visibility.Collapsed;
            return;
        }
        var left = expires.ToLocalTime() - DateTime.Now;
        StatusExpiryText.Text = left <= TimeSpan.Zero ? "App expired"
            : left.TotalDays >= 1 ? $"Expires in {(int)left.TotalDays} d"
            : $"Expires in {Math.Max(1, (int)left.TotalHours)} h";
        if (left < TimeSpan.FromDays(1))
            StatusExpiryIcon.Foreground = (Brush)Application.Current.Resources[left <= TimeSpan.Zero ? "SystemFillColorCriticalBrush" : "SystemFillColorCautionBrush"];
        else
            StatusExpiryIcon.ClearValue(IconElement.ForegroundProperty);  // the status bar's text color
        StatusExpiry.Visibility = Visibility.Visible;
        var tip = $"The app's signing ends {expires.ToLocalTime():ddd d MMM HH:mm}: then it stops opening. Run again to renew it.";
        ToolTipService.SetToolTip(StatusExpiry, tip);
        AutomationProperties.SetName(StatusExpiry, StatusExpiryText.Text + ". " + tip);
        StatusExpiry.Tag = "run";
    }

    /// <summary>Remembers which signing teams are free ones (7-day profiles), for the capability checks.</summary>
    private void LearnTeams(IEnumerable<DeviceProfile> profiles)
    {
        var changed = false;
        foreach (var team in profiles.Select(p => p.TeamId).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Capabilities.IsFreeTeam(profiles, team) is not { } free) continue;
            if (Settings.TeamIsFree.TryGetValue(team, out var known) && known == free) continue;
            Settings.TeamIsFree[team] = free;
            changed = true;
        }
        if (changed) Settings.Save();
    }

    private void UpdateAppStatus()
    {
        var parts = new List<string>();
        if (Build.AppOpenedAt is { } at) parts.Add($"{State.Status?.ProductName ?? "App"} opened at {at:HH:mm}");
        if (AppConsole.IsRunning) parts.Add("console");
        if (DeviceLog.IsRunning) parts.Add("log streaming");
        StatusApp.Visibility = parts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        StatusAppText.Text = string.Join(" · ", parts);
        AutomationProperties.SetName(StatusApp, StatusAppText.Text);
        ToolTipService.SetToolTip(StatusApp, "Show the device log");
    }

    private void UpdateActivity()
    {
        ActivityRing.IsActive = Build.IsRunning;
        if (Build.IsRunning)
        {
            ActivityIcon.Visibility = Visibility.Collapsed;
            var seconds = Build.StartedAt is { } start ? (int)(DateTime.Now - start).TotalSeconds : 0;
            var progress = Build.ProgressTotal is > 0 and var total ? $" {Build.ProgressDone}/{total}" : "";
            ActivityText.Text = $"{Build.Step ?? Build.Command}{progress}...  {seconds} s";
            ToolTipService.SetToolTip(ActivityButton, $"{Build.Command}: click to show the output");
            if (Build.ProgressTotal is > 0)
            {
                ActivityProgress.IsIndeterminate = false;
                ActivityProgress.Value = (double)Build.ProgressDone!.Value / Build.ProgressTotal.Value;
                WindowChrome.SetProgress(Hwnd, WindowChrome.Progress.Normal, ActivityProgress.Value);
            }
            else
            {
                ActivityProgress.IsIndeterminate = true;
                WindowChrome.SetProgress(Hwnd, WindowChrome.Progress.Indeterminate);
            }
            ActivityProgress.Visibility = Visibility.Visible;
            CheckStall();
            return;
        }
        ActivityProgress.Visibility = Visibility.Collapsed;
        if (Build.ResultTitle == null)
        {
            ActivityIcon.Visibility = Visibility.Collapsed;
            ActivityText.Text = "Ready";
            ToolTipService.SetToolTip(ActivityButton, null);
            AutomationProperties.SetName(ActivityButton, "Activity: ready");
            return;
        }
        (string glyph, string brush) = Build.ResultKind switch
        {
            ResultKind.Success => ("", "SystemFillColorSuccessBrush"),
            ResultKind.Error => ("", "SystemFillColorCriticalBrush"),
            ResultKind.Warning => ("", "SystemFillColorCautionBrush"),
            _ => ("", "TextFillColorSecondaryBrush"),
        };
        ActivityIcon.Glyph = glyph;
        ActivityIcon.Foreground = (Brush)Application.Current.Resources[brush];
        ActivityIcon.Visibility = Visibility.Visible;
        var ended = Build.StartedAt + Build.Duration;
        ActivityText.Text = ended is { } t ? $"{Build.ResultTitle}  |  {t:HH:mm}" : Build.ResultTitle;
        var timings = Build.Timings.Count > 0
            ? "\n" + string.Join(" · ", Build.Timings.Select(x => $"{x.Stage} {x.Time.TotalSeconds:0} s")) : "";
        ToolTipService.SetToolTip(ActivityButton, Build.ResultMessage + timings);
        AutomationProperties.SetName(ActivityButton, "Activity: " + Build.ResultTitle);
    }

    /// <summary>A command that prints nothing for a long time may be stuck: offer a way out.</summary>
    private void CheckStall()
    {
        if (_stallNoticeFor == Build.StartedAt) return;
        var quiet = DateTime.Now - Build.LastOutputAt;
        var limit = Build.Stage is RunStage.Install or RunStage.Open or RunStage.Device ? 45 : 120;
        if (quiet.TotalSeconds < limit) return;
        _stallNoticeFor = Build.StartedAt;
        var buttons = new List<Button> { CommandButton("Stop", "stop") };
        if (Build.Stage is RunStage.Install or RunStage.Open or RunStage.Device)
            buttons.Add(CommandButton("Restart connection", "restart-connection"));
        ShowNotice(InfoBarSeverity.Warning, "Taking longer than usual",
            $"\"{Build.Step}\" printed nothing for {quiet.TotalSeconds:0} s. If the device is locked, unlock it. " +
            "Otherwise stop, restart the connection to the device and run again.", Output.Build, [.. buttons]);
    }

    private void OnFinished()
    {
        _stallNoticeFor = null;
        if (NoticeBar.IsOpen && NoticeBar.Title == "Taking longer than usual") NoticeBar.IsOpen = false;
        var failed = Build.ResultKind is ResultKind.Error or ResultKind.Warning;
        if (failed && Build.ResultTitle != null)
        {
            var buttons = Build.ResultAction != null ? [CommandButton(Build.ResultActionLabel ?? "Fix", Build.ResultAction)] : Array.Empty<Button>();
            ShowNotice(Build.ResultKind == ResultKind.Error ? InfoBarSeverity.Error : InfoBarSeverity.Warning,
                Build.ResultTitle, Build.ResultMessage ?? "", Build.ResultAction == "show-output" ? null : Output.Build, buttons);
        }
        else if (NoticeBar.IsOpen && NoticeBar.Severity == InfoBarSeverity.Error) NoticeBar.IsOpen = false;

        // Like an IDE: after a failed build, show what failed.
        if (Build.Phase == BuildPhase.Failed && Build.Issues.Counts().Errors > 0) ShowDock("issues");

        // The user is probably in the editor: tell them there.
        var hwnd = Hwnd;
        if (Build.Phase != BuildPhase.Stopped && WindowChrome.IsInBackground(hwnd) && Settings.Notifications)
        {
            WindowChrome.Flash(hwnd);
            Notifier.Show(Build.ResultTitle ?? Build.Command ?? "Done", Build.ResultMessage ?? "");
            WindowChrome.SetProgress(hwnd, failed ? WindowChrome.Progress.Error : WindowChrome.Progress.None, 1);
        }
        else WindowChrome.SetProgress(hwnd, WindowChrome.Progress.None);

        // Screen readers: say how it ended.
        var peer = FrameworkElementAutomationPeer.FromElement(ActivityButton) ?? FrameworkElementAutomationPeer.CreatePeerForElement(ActivityButton);
        peer?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent,
            Build.ResultTitle ?? "Done", "command-result");
        _ = UpdateGitAsync();
    }

    /// <summary>
    /// The app ended while its console was attached: a crash when iOS wrote a report for it just now
    /// (copied from the device to check), otherwise it was closed (swiped away, or it exited). Returns the
    /// crash for a command-line follow (<see cref="FollowLimit.CrashDetail"/>), or null. Nothing to report when this
    /// window closed the app (close-app, stop, run before installing); a build running meanwhile changes nothing.
    /// </summary>
    private async Task<string?> ShowAppQuitAsync(string product, DateTime? openedAt)
    {
        if (!ConsoleSession.LooksForCrash(openedAt, Build.AppClosedAt)) return null;
        var since = DateTime.Now.AddSeconds(-10);
        var crash = await CrashesPanel.FindNewCrashAsync(product, since);
        if (crash == null)
        {
            ShowNotice(InfoBarSeverity.Informational, $"{product} closed", "It ended without a crash report (closed on the device, or it exited).", null);
            return null;
        }
        var where = crash.KeyFrame is { } frame ? " in " + frame.DisplayName : "";
        ShowNotice(InfoBarSeverity.Error, $"{product} crashed", $"{crash.ExceptionType ?? crash.Signal ?? "Crash"}{where}.", null,
            CommandButton("Show crash report", "show-crashes"));
        CrashesPanel.Select(crash);
        if (WindowChrome.IsInBackground(Hwnd) && Settings.Notifications)
        {
            WindowChrome.Flash(Hwnd);
            Notifier.Show($"{product} crashed", $"{crash.ExceptionType ?? crash.Signal ?? "Crash"}{where}");
        }
        return FollowLimit.CrashDetail(crash);
    }

    /// <summary>The Tests panel's Run all, Run failed or Run this test: tests what's on screen, like Product > Test.</summary>
    private async Task RerunTestsAsync(string? filter)
    {
        if (await SaveBeforeCommandAsync()) await RunTestsAsync(filter);
    }

    /// <summary>Product > Test, or the Tests panel's Run failed / Run this test (a swift test --filter).</summary>
    private async Task RunTestsAsync(string? filter)
    {
        if (!RequireProject() || !await RequireIdleAsync("run the tests")) return;
        ShowDock("tests");
        TestsPanel.Start(Ws.Path);
        await Build.TestAsync(TestsPanel.Feed, filter);
        TestsPanel.Finish(Build.Phase == BuildPhase.Succeeded);
    }

    private void UpdateIssueCounts()
    {
        var (errors, warnings) = (IssuesPanel.Errors, IssuesPanel.Warnings);
        ErrorsText.Text = errors.ToString();
        WarningsText.Text = warnings.ToString();
        var total = errors + warnings;
        IssuesTab.Text = total > 0 ? $"Issues ({total})" : "Issues";
        AutomationProperties.SetName(StatusIssues, $"Issues: {errors} error{(errors == 1 ? "" : "s")}, {warnings} warning{(warnings == 1 ? "" : "s")}");
        _issueIndex = -1;
    }

    private void UpdateTestsStatus()
    {
        var summary = TestsPanel.SummaryText;
        StatusTests.Visibility = summary == null ? Visibility.Collapsed : Visibility.Visible;
        StatusTestsText.Text = summary ?? "";
        // The shape tells the result too, not only the color: a check, a cross, or a clock while running.
        (StatusTestsIcon.Glyph, var brush) = TestsPanel.Passed switch
        {
            true => ("", "SystemFillColorSuccessBrush"),
            false => ("", "SystemFillColorCriticalBrush"),
            _ => ("", "TextFillColorSecondaryBrush"),
        };
        StatusTestsIcon.Foreground = (Brush)Application.Current.Resources[brush];
        TestsTab.Text = TestsPanel.FailedCount > 0 ? $"Tests ({TestsPanel.FailedCount} failed)" : "Tests";
        AutomationProperties.SetName(StatusTests, "Tests: " + summary);
    }

    private async Task UpdateGitAsync()
    {
        if (!Ws.IsOpen) { StatusBranch.Visibility = Visibility.Collapsed; return; }
        var path = Ws.Path;
        var branch = await GitInfo.ReadBranchAsync(path);
        if (path != Ws.Path) return;
        if (branch == null) { StatusBranch.Visibility = Visibility.Collapsed; return; }
        StatusBranch.Visibility = Visibility.Visible;
        StatusBranchText.Text = branch;
        var tip = $"Branch {branch}";
        ToolTipService.SetToolTip(StatusBranch, tip + " (click for a terminal)");
        AutomationProperties.SetName(StatusBranch, tip);
    }

    private void Activity_Click(object sender, RoutedEventArgs e)
    {
        if (!Build.IsRunning && Build.ResultKind == ResultKind.Error && IssuesPanel.Errors > 0) ShowDock("issues");
        else if (!Build.IsRunning && Build.CommandId == "test") ShowDock("tests");
        else ShowDock("output", Output.Build);
    }

    private void ConfigBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ConfigBox.SelectedItem is ComboBoxItem { Tag: string tag } && tag != Settings.Configuration)
        {
            Settings.Configuration = tag;
            Settings.Save();
            UpdateBuildUi();
        }
    }

    // ------------------------------------------------------------------ project menu
    private void ProjectMenu_Opening(object sender, object e)
    {
        ProjectMenu.Items.Clear();
        ProjectMenu.Items.Add(MenuItem("Open folder...", "open-folder", ""));
        ProjectMenu.Items.Add(MenuItem("New project...", "new-project", ""));
        if (Ws.Recent.Count > 0)
        {
            ProjectMenu.Items.Add(new MenuFlyoutSeparator());
            foreach (var path in Ws.Recent.Take(8))
            {
                var item = new MenuFlyoutItem
                {
                    Text = Path.GetFileName(path),
                    IsEnabled = Directory.Exists(path),
                    Icon = new FontIcon { Glyph = string.Equals(path, Ws.Path, StringComparison.OrdinalIgnoreCase) ? "" : "" },
                };
                ToolTipService.SetToolTip(item, path);
                var target = path;
                item.Click += async (_, _) => await OpenProjectAsync(target);
                ProjectMenu.Items.Add(item);
            }
        }
        if (Ws.IsOpen)
        {
            ProjectMenu.Items.Add(new MenuFlyoutSeparator());
            ProjectMenu.Items.Add(MenuItem("Project settings", "project-settings", ""));
            ProjectMenu.Items.Add(MenuItem("Close project", "close-project", ""));
        }
    }

    private MenuFlyoutItem MenuItem(string text, string command, string glyph)
    {
        var item = new MenuFlyoutItem { Text = text, Tag = command, Icon = new FontIcon { Glyph = glyph } };
        if (_keys.ShortcutFor(command) is { } shortcut) item.KeyboardAcceleratorTextOverride = shortcut;
        item.Click += Command_Click;
        return item;
    }

    /// <summary>Menu items show the shortcut of their command (from keybindings.json too).</summary>
    private void LabelMenus()
    {
        foreach (var bar in Menus.Items)
            foreach (var item in bar.Items.OfType<MenuFlyoutItem>())
                if (item.Tag is string id && id != "exit")
                    item.KeyboardAcceleratorTextOverride = _keys.ShortcutFor(id) ?? "";
        ToolTipService.SetToolTip(RunButton, $"Build, install on the device and open the app ({_keys.AllShortcutsFor("run")})");
        ToolTipService.SetToolTip(BuildButton, $"Build only ({_keys.AllShortcutsFor("build")})");
        ToolTipService.SetToolTip(PaletteButton, $"All commands ({_keys.AllShortcutsFor("palette")})");
    }

    /// <summary>Brings the window forward (a second start of the app, a toast).</summary>
    public void BringToFront() => WindowChrome.BringToFront(Hwnd);

    /// <summary>
    /// Makes <paramref name="folder"/> the open project, for the command line: null when it is open, or
    /// why it isn't. A running command keeps the current project, and so do unsaved tabs unless
    /// <paramref name="canAsk"/> (someone is at the window to answer the question about them).
    /// </summary>
    public async Task<string?> OpenFromCommandLineAsync(string folder, bool canAsk = false)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        bool IsOpen() => Ws.IsOpen && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Ws.Path)), folder, StringComparison.OrdinalIgnoreCase);
        if (IsOpen()) return null;
        if (!File.Exists(Path.Combine(folder, "Package.swift")) || !File.Exists(Path.Combine(folder, "xtool.yml")))
        {
            // Someone at the window (iOSDevSetup.exe <folder>): offer to make it one.
            if (canAsk && Actions.CanInitIn(folder)) ShowInitNotice(folder);
            return $"{folder} isn't an xtool project (no Package.swift and xtool.yml).";
        }
        if (Unreachable(folder) is { } unreachable) return unreachable;
        if (Build.IsRunning) return $"iOS Dev Setup is busy ({Build.Command}) with another project.";
        if (!canAsk && _code.HasUnsaved)
            return "The Code view has unsaved changes in the project open now: save or close them in iOS Dev Setup first.";
        await OpenProjectAsync(folder);
        return IsOpen() ? null : $"{folder} couldn't be opened.";
    }

    // The app is built in WSL: a project must be in a folder WSL reaches (a drive, or the distro's own share).
    private string? Unreachable(string folder) => Wsl.TryToWslPath(folder) != null ? null
        : $"{folder} can't be reached from {Settings.Distro} in WSL, where the app is built. Use a folder on a drive (C:\\...) or in {Settings.Distro}.";

    private async Task OpenProjectAsync(string folder)
    {
        if (Build.IsRunning)
        {
            ShowNotice(InfoBarSeverity.Informational, "A command is running", $"Stop {Build.Command} before opening another project.", null, CommandButton("Stop", "stop"));
            return;
        }
        if (!Directory.Exists(folder))
        {
            ShowNotice(InfoBarSeverity.Warning, "Folder not found", folder, null);
            return;
        }
        if (Unreachable(folder) is { } unreachable)
        {
            ShowNotice(InfoBarSeverity.Warning, "Can't build there", unreachable, null);
            return;
        }
        if (!await CloseTabsAsync()) return;
        NoticeBar.IsOpen = false;
        Build.Issues.Clear();
        TestsPanel.Clear();
        UpdateProblems();
        await Ws.OpenAsync(folder);
        _code.Restore(Settings.For(Ws.Path).OpenFiles);
        Navigate("project");
    }

    // ------------------------------------------------------------------ commands
    private List<CommandInfo> BuildCommandList() =>
    [
        new("run", "Run: build, install and open the app", ""),
        new("build", "Build", ""),
        new("test", "Test: run the Swift package tests in Ubuntu", ""),
        new("stop", "Stop (or close the app opened from here)", ""),
        new("ipa", "Export signed .ipa", ""),
        new("clean", "Clean build folder", ""),
        new("open-app", "Open the app on the device", ""),
        new("close-app", "Close the app on the device", ""),
        new("next-issue", "Next issue", ""),
        new("prev-issue", "Previous issue", ""),
        new("project-settings", "Project settings (version, icon, privacy, signing, packages)", ""),
        new("new-project", "New project", ""),
        new("open-folder", "Open folder", ""),
        new("new-file", "New file (in the folder selected in the explorer)", ""),
        new("new-folder", "New folder (in the folder selected in the explorer)", ""),
        new("rename-item", "Rename the file or folder selected in the explorer", ""),
        new("delete-item", "Delete the file or folder selected in the explorer", ""),
        new("close-project", "Close project", ""),
        new("editor", "Open the project in the editor", ""),
        new("vscode-setup", "Set up VS Code for this project (language server, tasks)", ""),
        new("reveal", "Reveal the project in File Explorer", ""),
        new("terminal", "Open a terminal in the project", ""),
        new("terminal-new-powershell", "Terminal: New PowerShell terminal", ""),
        new("terminal-new-bash", "Terminal: New bash terminal", ""),
        new("terminal-powershell", "Terminal: Open PowerShell window here", ""),
        new("terminal-bash", "Terminal: Open bash window here", ""),
        new("view:project", "View: Project", ""),
        new("view:screen", "View: Screen", ""),
        new("screen-window", "View: Screen in its own window", ""),
        new("view:device", "View: Device and apps", ""),
        new("view:environment", "View: Environment", ""),
        new("view:code", "View: Code", "\uE943"),
        new("save", "File: Save", "\uE74E"),
        new("save-all", "File: Save all", ""),
        new("go-to-file", "Go to file", ""),
        new("next-tab", "File: Next tab", ""),
        new("prev-tab", "File: Previous tab", ""),
        new("close-tab", "File: Close tab", ""),
        new("open-external", "File: Open in VS Code at the cursor", ""),
        new("focus-next-area", "View: Move to the next area (editor, explorer, panel)", ""),
        new("view:settings", "View: Settings", ""),
        new("toggle-explorer", "View: Show or hide the explorer", ""),
        new("toggle-device", "View: Show or hide the device", ""),
        new("toggle-terminal", "View: Terminal", ""),
        new("toggle-panel", "View: Show or hide the panel", ""),
        new("show-output", "View: Output", ""),
        new("show-issues", "View: Issues", ""),
        new("show-tests", "View: Tests", ""),
        new("show-log", "View: Device log", ""),
        new("show-console", "View: App console (print output)", ""),
        new("show-crashes", "View: Crashes", ""),
        new("show-monitor", "View: App monitor (CPU and memory)", ""),
        new("start-log", "Device log: start or stop", ""),
        new("screenshot", "Device: Take a screenshot", ""),
        new("crashes", "Device: Get crash reports", ""),
        new("restart-connection", "Device: Restart connection", ""),
        new("pair", "Device: Pair (Trust this computer)", ""),
        new("sign-in", "Apple ID: Sign in", ""),
        new("palette", "Show all commands", ""),
        new("shortcuts", "Help: Keyboard shortcuts", ""),
        new("edit-keybindings", "Help: Edit keyboard shortcuts", ""),
        new("data-folder", "Help: Open the data folder", ""),
        new("about", "Help: About iOS Dev Setup", ""),
    ];

    private async void Command_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string id) await RunCommandAsync(id);
    }

    // While a command from the command line runs: its notices are written there too.
    private Action<string>? _commandLine;

    /// <summary>Runs a command by id; the entry point for menus, buttons, shortcuts and the palette.</summary>
    public Task RunCommandAsync(string id) => RunCommandAsync(id, null);

    /// <summary>Runs a command for the command line: notices also go to <paramref name="report"/>, since no
    /// one may be looking at the window, and nothing waits for an answer in a dialog.</summary>
    /// <param name="launchOptions">run, open-app: launch options for this launch only (the command line's
    /// one-shot options), never saved; null: the project's saved Run options.</param>
    /// <param name="follow">run, open-app: a command-line --console (see <see cref="AppConsoleView.LaunchAsync"/>).</param>
    public Task RunFromCommandLineAsync(string id, Action<string> report, string? launchOptions = null, ConsoleFollower? follow = null) =>
        RunCommandAsync(id, report, launchOptions, follow);

    /// <summary>
    /// Runs a command-line request and returns its exit code (<see cref="CommandChannel.ExitCode"/>). The
    /// pipe server has already refused it when busy and opened its project when it builds; its output
    /// lines go to <paramref name="report"/>.
    /// </summary>
    /// <param name="clientGone">Cancelled when the command line went away: a console follow detaches quietly.</param>
    public async Task<int> RunAgentCommandAsync(AgentRequest request, Action<string> report, CancellationToken clientGone = default)
    {
        switch (request.Command)
        {
            case "build" or "test" or "stop" or "ipa" or "clean":
                return await RunBuildServiceCommandAsync(request.Command, report);
            case "run" or "launch":
            {
                // One-shot --arg, --env, --managed-config: checked (the file read) before anything starts.
                if (FollowLimit.RequestError(request) is { } badFollow) { report(badFollow); return 2; }
                var (launchOptions, bad) = LaunchOptions.FromRequest(request, request.Project ?? Ws.Path);
                if (bad != null) { report(bad); return 2; }
                // launch: Product > Open app (no build); it needs the app installed.
                var id = request.Command == "launch" ? "open-app" : "run";
                return FollowLimit.FromRequest(request) is { } limit
                    ? await FollowFromCommandLineAsync(id, limit, report, launchOptions, clientGone)
                    : await RunBuildServiceCommandAsync(id, report, launchOptions);
            }
            case "new" or "init":
                return await CreateFromCommandLineAsync(request, report);
            case "screenshot":
                return await ScreenshotFromCommandLineAsync(request, report);
            case "tap" or "swipe" or "type" or "press":
                return await TouchFromCommandLineAsync(request, report, clientGone);
            case "log":
                return await LogFromCommandLineAsync(request, report, clientGone);
            case "crashes":
                return await CrashesFromCommandLineAsync(request, report);
            default:
                report($"Unknown command: {request.Command}.");
                return 2;
        }
    }

    /// <summary>
    /// screenshot from the command line: saves the device's screen as a PNG (--out, else in the project's
    /// xtool\screenshots, else in the data folder's screenshots) and prints its path and size. It reads the
    /// project (the folder given if it is one, else the open one) and never opens or switches it.
    /// </summary>
    private async Task<int> ScreenshotFromCommandLineAsync(AgentRequest request, Action<string> report)
    {
        var requested = request.Value(ScreenGeometry.OutOption);
        if (requested != null && ScreenGeometry.OutError(requested) is { } bad) { report(bad); return 2; }

        if (State.Status == null || State.IsRefreshing) await State.RefreshAsync();
        if (DeviceHint.ToolsProblem(State.Status) is { } notReady) { report(notReady); return 5; }

        string file;
        if (requested != null) file = requested;
        else
        {
            var project = new[] { request.Project, Ws.IsOpen ? Ws.Path : null }
                .FirstOrDefault(folder => folder != null && File.Exists(Path.Combine(folder, "xtool.yml")));
            file = project != null
                ? ScreenGeometry.DefaultShotPath(Path.GetFullPath(project), DateTime.Now)
                : Path.Combine(AppSettings.DataDir, "screenshots", ScreenGeometry.ShotFileName(DateTime.Now));
            try { Directory.CreateDirectory(Path.GetDirectoryName(file)!); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { report($"Can't make the folder for {file}: {ex.Message}"); return 1; }
        }
        if (Wsl.TryToWslPath(file) == null) { report(Unreachable(Path.GetDirectoryName(file)!) ?? $"WSL can't reach {file}."); return 2; }

        try { File.Delete(file); }   // an old picture must not pass for the new one
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { report($"Can't replace {file}: {ex.Message}"); return 1; }
        var saved = await Actions.ScreenshotAsync(file, report);
        (int Width, int Height)? size = null;
        if (saved && File.Exists(file))
        {
            var header = new byte[24];
            try
            {
                using var stream = File.OpenRead(file);
                size = ScreenGeometry.PngSize(header.AsSpan(0, stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false)));
            }
            catch (IOException) { }
        }
        if (size is not { } shape)
        {
            report(saved ? "The screenshot isn't a PNG picture." : "The screenshot failed.");
            return 1;
        }
        if (State.Status?.DeviceUdid is { } udid) ScreenshotMemory.Remember(udid, shape.Width, shape.Height);
        report(ScreenGeometry.ResultLine(request.WslPaths ? Wsl.TryToWslPath(file) ?? file : file, shape.Width, shape.Height));
        return 0;
    }

    /// <summary>
    /// tap, swipe, type and press from the command line (<see cref="ScreenInput"/>): on the device's screen, at
    /// pixels of its last screenshot. Never busy; reads no project and never opens or switches one.
    /// </summary>
    private async Task<int> TouchFromCommandLineAsync(AgentRequest request, Action<string> report, CancellationToken clientGone)
    {
        if (TouchFormat.RequestError(request) is { } bad) { report(bad); return 2; }
        if (State.Status == null || State.IsRefreshing) await State.RefreshAsync();
        var p = request.Positional;
        int At(int i) => TouchFormat.Pixel(p[i])!.Value;
        return request.Command switch
        {
            "tap" => await ScreenInput.TapAsync(At(0), At(1), report, clientGone),
            "swipe" => await ScreenInput.SwipeAsync(At(0), At(1), At(2), At(3), TouchFormat.SwipeMs(request), report, clientGone),
            "type" => await ScreenInput.TypeAsync(p[0], report, clientGone),
            _ => await ScreenInput.PressAsync(p[0], report, clientGone),
        };
    }

    /// <summary>
    /// log from the command line: prints the buffered entries of the app (the product of the project given, else of
    /// the open one; never opens or switches it) or of every process, then follows new ones with --for/--until, or
    /// for <see cref="LogFormat.DefaultFollow"/> when it had to start the stream. It holds the stream while it
    /// follows, and releases it on every way out.
    /// </summary>
    private async Task<int> LogFromCommandLineAsync(AgentRequest request, Action<string> report, CancellationToken clientGone)
    {
        if (LogFormat.RequestError(request) is { } bad) { report(bad); return 2; }
        var all = request.Has(LogFormat.AllProcessesOption);
        string? app = null;
        if (!all)
        {
            var project = new[] { request.Project, Ws.IsOpen ? Ws.Path : null }
                .FirstOrDefault(folder => folder != null && File.Exists(Path.Combine(folder, "xtool.yml")));
            app = project != null ? ProjectFiles.ReadProductName(project) : null;
            if (app == null) { report(LogFormat.NoAppText); return 2; }
        }
        if (State.Status == null || State.IsRefreshing) await State.RefreshAsync();
        if (DeviceHint.DeviceProblem(State.Status) is { } noDevice) { report(noDevice); return 5; }

        var stream = DeviceLogStream.Shared;
        var filter = LogFormat.Filter(app, request.Value(LogFormat.LevelOption), request.Value(LogFormat.GrepOption), all);
        var count = 0;
        void Print(string entry)
        {
            Interlocked.Increment(ref count);
            foreach (var line in entry.Split('\n')) report(line);
        }

        // A stream reading another app (or one app, for --all-processes) counts as not running: this command holds
        // it for its own request and follows, as when none ran.
        if (LogFormat.Follow(request, LogFormat.Covers(stream.Running, stream.App, all ? null : app)) is not { } limit)
        {
            foreach (var entry in stream.Buffer.Snapshot(filter)) Print(LogFormat.Line(entry));
            report(LogFormat.Result(count));
            return 0;
        }

        // New entries go through the follower (it ends at --until's text, the time, or the client gone); those in
        // the buffer are printed first, and the tail drops them when the stream reports them too.
        const int QuietMs = 250;
        ConsoleFollower follower = null!;
        var tail = new LogTail(filter, entry => follower.OnLine(LogFormat.Line(entry)));
        // When the time is up, the entry held back for its continuation lines is printed first.
        follower = new ConsoleFollower(limit, Print, beforeTimeUp: tail.FlushAll);
        void OnEntry(LogEntry entry) => tail.OnEntry(entry, Environment.TickCount64);
        stream.Entry += OnEntry;
        IDisposable? hold = null;
        try
        {
            hold = stream.Hold(app);
            var buffered = stream.Buffer.Snapshot(null);
            foreach (var entry in buffered)
                if (filter.Matches(entry)) Print(LogFormat.Line(entry));
            tail.Start(buffered.Count > 0 ? buffered[^1].Id : 0);
            var wait = follower.WaitAsync(clientGone);
            while (!wait.IsCompleted)
            {
                await Task.WhenAny(wait, Task.Delay(QuietMs));
                tail.Flush(Environment.TickCount64, QuietMs);
            }
            await wait;
        }
        finally
        {
            stream.Entry -= OnEntry;
            follower.End(FollowEnd.Detached);   // no more lines from here
            hold?.Dispose();
        }
        report(LogFormat.Result(Volatile.Read(ref count)));
        return 0;
    }

    // When the last command-line run or launch of this session started (memory only): crashes' default look back.
    private DateTimeOffset? _lastCommandLineLaunch;

    /// <summary>
    /// crashes from the command line: copies the device's new reports of the app (the product of the project given,
    /// else of the open one; never opens or switches it) or of every app (--all-apps), and prints those since --since
    /// (default: the last command-line run or launch, else 24 h), oldest first, the app's frames looked up in the
    /// project's last build when it is there (<see cref="CrashFormat"/>).
    /// </summary>
    private async Task<int> CrashesFromCommandLineAsync(AgentRequest request, Action<string> report)
    {
        if (CrashFormat.RequestError(request) is { } bad) { report(bad); return 2; }
        var all = request.Has(CrashFormat.AllAppsOption);
        var project = new[] { request.Project, Ws.IsOpen ? Ws.Path : null }
            .FirstOrDefault(folder => folder != null && File.Exists(Path.Combine(folder, "xtool.yml")));
        var product = project != null ? ProjectFiles.ReadProductName(project) : null;
        if (product == null && !all) { report(CrashFormat.NoAppText); return 2; }
        var since = CrashFormat.Since(request, DateTimeOffset.Now, _lastCommandLineLaunch);

        if (State.Status == null || State.IsRefreshing) await State.RefreshAsync();
        if (DeviceHint.ToolsProblem(State.Status) is { } notReady) { report(notReady); return 5; }

        // The copy's output goes to the window's Device output, as the tab's; its last line says why it failed.
        string? lastLine = null;
        var deviceOutput = Output.To(Output.Device);
        if (!await CrashService.PullAsync(all ? null : product, line => { if (line.Trim().Length > 0) lastLine = line.Trim(); deviceOutput(line); }))
        {
            report("Couldn't copy the crash reports from the device" + (lastLine != null ? ": " + lastLine : "."));
            return 1;
        }
        CrashesPanel.RefreshSoon();

        // A report is written after its crash: an older file can't hold a newer report.
        var read = new List<(CrashReport, DateTimeOffset)>();
        foreach (var file in CrashService.ReportFiles(all ? null : product).Where(f => f.LastWriteTime >= since.LocalDateTime))
        {
            // The project's app's frames are marked by its name; another app's by its path on the device.
            var appName = product != null && CrashService.IsReportOf(file.Name, product) ? product : null;
            try { read.Add((CrashReportParser.ParseFile(file.FullName, appName), new DateTimeOffset(file.LastWriteTime))); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        var reports = CrashFormat.Pick(read, since);

        // The project's app's frames, looked up in its last build; another app's stay image + offset.
        string? note = null;
        var binary = CrashService.FindBinary(project, product);
        foreach (var crash in reports)
        {
            var frames = CrashFormat.Frames(crash).Where(f => f.Image == product && f.Line == null).ToList();
            if (frames.Count == 0) continue;
            if (binary == null)
            {
                note ??= $"The app's frames show as image + offset: no build of {product} in the project's xtool folder to look them up in.";
                continue;
            }
            try
            {
                var (ran, found, why) = await CrashService.SymbolicateAsync(binary, frames);
                if (ran && found == 0) note ??= "Some of the app's frames show as image + offset: " + (why ?? "lldb found no lines for them in the last build.");
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                note ??= "The app's frames show as image + offset: lldb didn't run (" + ex.Message + ").";
            }
        }

        // lldb's paths are WSL paths: the client prints /mnt/c/... as Windows paths unless --paths wsl, others are mapped here.
        string MapPath(string path) =>
            request.WslPaths ? path : PathMap.ToWindows(path, project, Settings.Distro) ?? path;
        foreach (var crash in reports)
            foreach (var line in CrashFormat.Lines(crash, MapPath)) report(line);
        if (note != null) report(note);
        report(CrashFormat.Result(reports.Count));
        return 0;
    }

    /// <summary>
    /// run/launch --console: launches with the console (taking it over), then prints the app's lines until it
    /// quits, the --until text or the time; the result line says which. Busy ends once the app is open, as
    /// without --console: other commands run meanwhile. Ending never stops the app.
    /// </summary>
    private async Task<int> FollowFromCommandLineAsync(string id, FollowLimit limit, Action<string> report,
        string? launchOptions, CancellationToken clientGone)
    {
        // The console's session for this launch reports to this follower only (ConsoleSession).
        var follower = new ConsoleFollower(limit, report);
        var opens = Build.AppOpens;
        AppConsole.TakeOver();
        try
        {
            var code = await RunBuildServiceCommandAsync(id, report, launchOptions, follower);
            // Not opened (failed, stopped, or installed only): the result line above says why.
            if (code != 0 || Build.AppOpens == opens) return code;
            var (end, detail) = await follower.WaitAsync(clientGone);
            report(FollowLimit.Ended(end, limit.Deadline, limit.Until, detail));
            return FollowLimit.ExitCode(end);
        }
        finally
        {
            follower.End(FollowEnd.Detached);   // no more lines from here
        }
    }

    // The device log stream held for the latest command-line run or launch, so what the app logs is in the buffer
    // for log. One at a time: the next launch's hold replaces it; Stop in the Device log tab drops it.
    private IDisposable? _launchLogHold;

    /// <summary>A command-line run or launch is about to start: hold the log stream for the project's app (its
    /// product name) before it builds or launches, so the app's first lines are caught, and release the previous
    /// launch's hold once the new one is taken (the stream doesn't stop in between). The hold stays whatever the
    /// launch's result, until the next command-line launch or Stop in the tab. False when it wasn't taken (no
    /// device ready, no product name): then it is taken once the app is open.</summary>
    private bool HoldLogForLaunch()
    {
        if (State.Status?.DeviceReady != true) return false;
        if (((Ws.IsOpen ? ProjectFiles.ReadProductName(Ws.Path) : null) ?? State.Status?.ProductName) is not { Length: > 0 } product)
            return false;
        var previous = _launchLogHold;
        _launchLogHold = DeviceLogStream.Shared.Hold(product);
        previous?.Dispose();
        DeviceLog.CommandLineChanged();
        return true;
    }

    /// <summary>Stop in the Device log tab (shown while the stream runs, even when only the command line holds it):
    /// the user's Stop wins over the command-line launch's hold (a following log command keeps its own).</summary>
    private void DropLaunchLogHold()
    {
        _launchLogHold?.Dispose();
        _launchLogHold = null;
        DeviceLog.CommandLineChanged();
    }

    /// <summary>A toolbar command from the command line: its output as it comes, then its result line.</summary>
    private async Task<int> RunBuildServiceCommandAsync(string command, Action<string> report, string? launchOptions = null,
        ConsoleFollower? follow = null)
    {
        string? last = null;
        void OnLine(string line)
        {
            last = line;
            report(line);
        }
        Build.Line += OnLine;
        try
        {
            var finishes = Build.Finishes;
            var opens = Build.AppOpens;
            var heldLog = command is "run" or "open-app" && HoldLogForLaunch();
            var started = DateTimeOffset.Now;
            // Notices (why it didn't run) come back as output lines; no dialog waits for an answer.
            await RunFromCommandLineAsync(command, OnLine, launchOptions, follow);
            if (!heldLog && Build.AppOpens != opens) HoldLogForLaunch();
            var ran = Build.Finishes != finishes;
            // crashes looks back to here by default: only a run or launch that started (not one refused).
            if (command is "run" or "open-app" && (ran || Build.AppOpens != opens)) _lastCommandLineLaunch = started;
            // stop fails only when closing the app fails (cancelling a command is a success).
            var exitRan = command == "stop" ? ran && Build.CommandId == "close-app" : ran;
            // The result, unless its notice just said it.
            if (ran && Build.ResultTitle is { } title && title + (Build.ResultMessage is { } m ? ": " + m : "") is var result && result != last)
                report(result);
            return CommandChannel.ExitCode(command, exitRan, Build.Phase == BuildPhase.Succeeded);
        }
        finally
        {
            Build.Line -= OnLine;
        }
    }

    /// <summary>
    /// new (in --in\&lt;name&gt;) and init (in the project folder itself) from the command line. The values are
    /// checked again here (the pipe takes any request). The result line is the project's path.
    /// </summary>
    private async Task<int> CreateFromCommandLineAsync(AgentRequest request, Action<string> report)
    {
        if (ProjectInit.RequestError(request) is { } bad) { report(bad); return 2; }
        var inPlace = request.Command == "init";
        var location = inPlace ? request.Project : request.Value(ProjectInit.InOption) ?? request.Project;
        if (location == null || !Path.IsPathFullyQualified(location) || !Directory.Exists(location))
        {
            report($"{location ?? "The folder"} doesn't exist.");
            return 2;
        }
        location = Path.TrimEndingDirectorySeparator(Path.GetFullPath(location));
        string name;
        if (inPlace)
        {
            var blocking = ProjectInit.BlockingEntries(Directory.EnumerateFileSystemEntries(location).Select(e => Path.GetFileName(e)));
            if (blocking.Count > 0) { report(ProjectInit.BlockingMessage(blocking)); return 2; }
            if ((request.Value(ProjectInit.NameOption) ?? ProjectInit.NameFromFolder(Path.GetFileName(location))) is not { } named)
            {
                report($"The folder's name gives no project name: add {ProjectInit.NameOption} <Name> (a letter, then letters, digits, _).");
                return 2;
            }
            name = named;
        }
        else
        {
            name = request.Positional[0];
            if (Path.Exists(Path.Combine(location, name))) { report($"{Path.Combine(location, name)} already exists."); return 2; }
        }
        if (Unreachable(location) is { } unreachable) { report(unreachable); return 2; }
        // init writes into a folder a repository filled: on this computer only, never through a .gitignore link.
        if (inPlace && ProjectCopy.FolderProblem(location) is { } refused) { report(refused); return 2; }

        if (State.Status == null || State.IsRefreshing) await State.RefreshAsync();
        var status = State.Status;
        if (ProjectInit.EnvironmentProblem(status?.WslAvailable == true, status?.DistroPresent == true, Settings.Distro, status?.Xtool) is { } missing)
        {
            report("Can't create the project: " + missing);
            return 5;
        }
        // The window may have started a command meanwhile (the pipe checked before the status refresh).
        if (CommandSpecs.BusyWith(CommandSpecs.All[request.Command], Build.IsRunning ? Build.Command ?? "a command" : null, _creating) is { } busy)
        {
            report($"iOS Dev Setup is busy ({busy}). Run {request.Command} when it ends.");
            return 4;
        }

        var log = Output.To(Output.General);
        ShowDock("output", Output.General);
        log("");
        log($"===== {(inPlace ? "Make an iOS project" : "New project")} {name}  {DateTime.Now:HH:mm:ss} =====");
        var created = await CreateProjectAsync(inPlace, location, name, request.Value(ProjectInit.BundleIdOption)!,
            request.Value(ProjectInit.TemplateOption) ?? "app", request.Has(ProjectInit.GitOption), line => { log(line); report(line); });
        if (created == null)
        {
            report("Couldn't create the project: the lines above say why.");
            return 1;
        }
        if (await OpenCreatedFromCommandLineAsync(created) is { } notOpened) report($"Created, but not opened in the window: {notOpened}");
        report(request.WslPaths ? Wsl.TryToWslPath(created) ?? created : created);
        return 0;
    }

    // The project just made, in the window. init's folder may be open already, as a plain folder.
    private async Task<string?> OpenCreatedFromCommandLineAsync(string folder)
    {
        if (!Ws.IsOpen || !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Ws.Path)), folder, StringComparison.OrdinalIgnoreCase))
            return await OpenFromCommandLineAsync(folder);
        await Ws.OpenAsync(folder);   // read it again, now a project
        return null;
    }

    private bool _creating;

    /// <summary>A project is being created (New project or new/init): one-at-a-time commands wait.</summary>
    public bool IsCreating => _creating;

    /// <summary>Makes the project: in <paramref name="location"/>\<paramref name="name"/>, or in
    /// <paramref name="location"/> itself when <paramref name="inPlace"/>. Its folder, or null.</summary>
    private async Task<string?> CreateProjectAsync(bool inPlace, string location, string name, string bundleId,
        string template, bool initGit, Action<string> log)
    {
        _creating = true;
        try
        {
            if (!inPlace) return await Actions.NewProjectAsync(location, name, bundleId, log, template, initGit);
            return await Actions.InitProjectAsync(location, name, bundleId, log, template, initGit) ? location : null;
        }
        finally
        {
            _creating = false;
        }
    }

    private async Task RunCommandAsync(string id, Action<string>? commandLine, string? launchOptions = null, ConsoleFollower? follow = null)
    {
        var previous = _commandLine;
        if (commandLine != null) _commandLine = commandLine;
        try
        {
            await RunCommandCoreAsync(id, fromCommandLine: commandLine != null, launchOptions, follow);
        }
        catch (Exception ex)
        {
            App.LogCrash(ex);
            ShowNotice(InfoBarSeverity.Error, "Something went wrong", ex.Message, null);
        }
        finally
        {
            if (commandLine != null) _commandLine = previous;
        }
    }

    /// <summary>What's built or tested is what's on screen: saves the editor's tabs first. False, with a
    /// notice, when one of them couldn't be saved.</summary>
    private async Task<bool> SaveBeforeCommandAsync()
    {
        _lastEditorProblem = null;
        _savingBeforeCommand = true;
        bool saved;
        try
        {
            saved = await _code.SaveAllAsync();
        }
        finally
        {
            _savingBeforeCommand = false;
        }
        if (!saved)
            ShowNotice(InfoBarSeverity.Warning, "Not saved", (_lastEditorProblem is { } problem ? problem + " " : "") +
                "Fix the save problem, then try again.", null);
        return saved;
    }

    private async Task RunCommandCoreAsync(string id, bool fromCommandLine, string? launchOptions = null, ConsoleFollower? follow = null)
    {
        if (id.StartsWith("view:", StringComparison.Ordinal)) { Navigate(id[5..]); return; }
        if (id is "run" or "build" or "ipa" or "test" && !await SaveBeforeCommandAsync()) return;
        switch (id)
        {
            case "run":
            case "build":
            case "ipa":
            case "test":
                await BuildCommandAsync(id, launchOptions, follow);
                break;
            // The console's app too, when one runs (opened by another command, or a command-line --console).
            case "stop": await Build.StopAsync(AppConsole.ProjectPath); break;
            case "clean":
                if (!RequireProject() || !await RequireIdleAsync("clean")) return;
                // Typed as a command, it is meant: the window may not even be in front to answer.
                if (!fromCommandLine && !await Ui.ConfirmAsync(Root.XamlRoot, "Clean build folder",
                        "Deletes the project's .build and xtool folders. The next build compiles everything again.", "Clean")) return;
                ShowDock("output", Output.Build);
                await Build.CleanAsync();
                break;
            case "open-app":
            case "close-app":
                if (!RequireProject() || !await RequireIdleAsync(id)) return;
                ShowDock("output", Output.Build);
                await (id == "open-app" ? Build.OpenAppAsync(launchOptions, follow) : Build.CloseAppAsync());
                break;
            case "next-issue": GoToIssue(+1); break;
            case "prev-issue": GoToIssue(-1); break;
            case "project-settings":
                if (!RequireProject()) return;
                Navigate("project");
                _project.ShowTab("general");
                break;

            case "new-project": await NewProjectAsync(); break;
            case "open-folder": await OpenFolderAsync(); break;
            case "close-project":
                if (!await RequireIdleAsync("close the project")) return;
                if (!await CloseTabsAsync()) return;
                Build.Issues.Clear();
                TestsPanel.Clear();
                UpdateProblems();
                await Ws.CloseAsync();
                Navigate("project");
                break;
            case "editor":
                if (!RequireProject()) return;
                if (!EditorLauncher.OpenFolder(Ws.Path))
                    ShowNotice(InfoBarSeverity.Warning, "Couldn't open the editor", "Choose the code editor in Settings.", null, CommandButton("Settings", "view:settings"));
                break;
            case "vscode-setup": await SetUpVsCodeAsync(); break;
            case "reveal":
                if (RequireProject()) Ui.Open(Ws.Path);
                break;
            case "new-file": if (RequireProject()) await Explorer.NewFileAsync(); break;
            case "new-folder": if (RequireProject()) await Explorer.NewFolderAsync(); break;
            case "rename-item": if (RequireProject()) await Explorer.RenameSelectedAsync(); break;
            case "delete-item": if (RequireProject()) await Explorer.DeleteSelectedAsync(); break;
            case "terminal":
                if (RequireProject()) Actions.OpenTerminalIn(Ws.Path);
                break;

            case "terminal-new-powershell": ShowNewTerminal(TerminalKind.PowerShell); break;
            case "terminal-new-bash": ShowNewTerminal(TerminalKind.Bash); break;
            case "toggle-terminal": ToggleTerminal(); break;
            case "terminal-powershell": OpenShellHere(TerminalKind.PowerShell); break;
            case "terminal-bash": OpenShellHere(TerminalKind.Bash); break;

            case "toggle-explorer": ToggleExplorer(); break;
            case "toggle-device": ToggleDevice(); break;
            case "toggle-panel": ToggleDock(); break;
            case "show-output": ShowDock("output"); break;
            case "show-issues": ShowDock("issues"); break;
            case "show-tests": ShowDock("tests"); break;
            case "show-log": ShowDock("log"); break;
            case "show-console": ShowDock("console"); break;
            case "show-crashes": ShowDock("crashes"); break;
            case "show-monitor": ShowDock("monitor"); break;
            case "start-log":
                ShowDock("log");
                DeviceLog.Toggle();
                break;
            case "palette": OpenPalette(); break;
            case "screen-window": PopOutScreen(); break;

            case "screenshot": Navigate("device"); await _device.TakeScreenshotAsync(); break;
            case "crashes": ShowDock("crashes"); await CrashesPanel.PullAsync(); break;
            case "restart-connection": ShowDock("output", Output.Device); await DeviceMenu.Restart(); break;
            case "pair": ShowDock("output", Output.Device); await DeviceMenu.Pair(); break;
            case "sign-in": await AccountMenu.SignInAsync(); break;

            case "shortcuts": await ShowShortcutsAsync(); break;
            case "edit-keybindings": EditKeybindings(); break;
            case "data-folder":
                Directory.CreateDirectory(AppSettings.DataDir);
                Ui.Open(AppSettings.DataDir);
                break;
            case "about": await ShowAboutAsync(); break;
            case "exit":
                // Close() doesn't raise AppWindow.Closing: ask here.
                if (!_code.HasUnsaved || await _code.ConfirmUnsavedAsync())
                {
                    _closeConfirmed = true;
                    Close();
                }
                break;

            case "save":
                if (_code.Current is { } current) await _code.SaveAsync(current);
                break;
            case "save-all": await _code.SaveAllAsync(); break;
            case "open-external":
                if (_view == "code") await _code.OpenExternalAsync();
                break;
            case "focus-next-area": FocusNextArea(); break;
            case "go-to-file":
                if (RequireProject()) OpenPalette(filesOnly: true);
                break;
            case "next-tab" or "prev-tab":
                if (_view == "code") _code.SelectNextTab(forward: id == "next-tab");
                break;
            case "close-tab":
                if (_view == "code" && _code.Current is { } open) await _code.CloseTabAsync(open);
                break;
        }
    }

    /// <summary>F6: the editor, the explorer, the panel, and around (those shown).</summary>
    private void FocusNextArea()
    {
        var areas = new List<(UIElement Area, Action Focus)>();
        if (_view == "code" && _code.Current != null) areas.Add((_code, _code.FocusEditor));
        if (Explorer.Visibility == Visibility.Visible) areas.Add((Explorer, () => Explorer.FocusTree()));
        if (Dock.Visibility == Visibility.Visible) areas.Add((Dock, FocusPanel));
        if (areas.Count == 0) return;
        var focused = Root.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null;
        var at = areas.FindIndex(a => IsWithin(focused, a.Area));
        areas[(at + 1) % areas.Count].Focus();
    }

    private void FocusPanel()
    {
        var visible = DockContent.Children.OfType<UIElement>().FirstOrDefault(c => c.Visibility == Visibility.Visible);
        if (visible != null && FocusManager.FindFirstFocusableElement(visible) is UIElement first && first.Focus(FocusState.Keyboard)) return;
        DockTabs.Focus(FocusState.Keyboard);
    }

    private static bool IsWithin(DependencyObject? element, DependencyObject area)
    {
        for (var e = element; e != null; e = VisualTreeHelper.GetParent(e))
            if (ReferenceEquals(e, area)) return true;
        return false;
    }

    /// <summary>The build's issues and the tests' failures, as squiggles in the editor.</summary>
    private void UpdateProblems() => _code.SetProblems(Build.Issues.Snapshot(), TestsPanel.Failures());

    /// <summary>Remembers the project's open tabs for its next opening.</summary>
    private void SaveTabs()
    {
        if (!_keepTabState || !Ws.IsOpen) return;
        Settings.For(Ws.Path).OpenFiles = _code.TabState().ToList();
        Settings.Save();
    }

    /// <summary>Closes the editor's tabs before another project opens (asking about changes), keeping
    /// them in the project's settings. False when cancelled.</summary>
    private async Task<bool> CloseTabsAsync()
    {
        SaveTabs();
        _keepTabState = false;
        try
        {
            return await _code.CloseAllAsync();
        }
        finally
        {
            _keepTabState = true;
        }
    }

#if DEBUG
    /// <summary>Runs script in the editor page: checks only (CommandServer's editor-eval, IOSDEVSETUP_EDITOR_TEST=1).</summary>
    public Task<string> EvalInEditorAsync(string script) => _code.EvalAsync(script);

    /// <summary>Which area has the keyboard focus, and the element (checks only).</summary>
    public string DescribeFocus()
    {
        var focused = Root.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null;
        var area = IsWithin(focused, _code) ? "editor" : IsWithin(focused, Explorer) ? "explorer" : IsWithin(focused, Dock) ? "panel" : "other";
        var name = focused is FrameworkElement fe ? fe.GetType().Name + (fe.Name.Length > 0 ? "#" + fe.Name : "") : focused?.GetType().Name ?? "none";
        return area + " " + name;
    }
#endif

    private bool RequireProject()
    {
        if (Ws.IsOpen) return true;
        ShowNotice(InfoBarSeverity.Informational, "No project open", "Open a project folder or create one first.", null,
            CommandButton("Open folder", "open-folder"), CommandButton("New project", "new-project"));
        return false;
    }

    /// <summary>Opens PowerShell or bash (WSL) in the project folder: in Windows Terminal when it is installed.</summary>
    private void OpenShellHere(TerminalKind kind)
    {
        var folder = Settings.ProjectPath;
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            ShowNotice(InfoBarSeverity.Informational, "Open a project first.", "", null);
            return;
        }
        var launch = TerminalLaunch.Build(kind, folder, Settings.Distro, ShellPaths.Current(folder));
        try
        {
            // An absolute program path, never a bare name: a project folder holding its own wsl.exe must not win.
            using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(launch.FileName, launch.Arguments)
            {
                UseShellExecute = false,    // a console program started from here opens its own console window
                WorkingDirectory = launch.WorkingDirectory,
            });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            ShowNotice(InfoBarSeverity.Warning, "Could not open the terminal", ex.Message, null);
        }
    }

    /// <summary>When a command is running: asks whether to stop it first (like Xcode's "replace the running build?").</summary>
    private async Task<bool> RequireIdleAsync(string what)
    {
        if (!Build.IsRunning) return true;
        if (!await Ui.ConfirmAsync(Root.XamlRoot, $"{Build.Command} is running",
                $"Stop it and {what} instead?", "Stop and continue")) return false;
        Build.Stop();
        for (var i = 0; i < 100 && Build.IsRunning; i++) await Task.Delay(100);
        return !Build.IsRunning;
    }

    private async Task BuildCommandAsync(string id, string? launchOptions = null, ConsoleFollower? follow = null)
    {
        if (!Ws.IsOpen) { RequireProject(); return; }
        var verb = id switch { "run" => "run again", "ipa" => "export", "test" => "test", _ => "build again" };
        if (!await RequireIdleAsync(verb)) return;
        // Just started, or checking: wait for the status rather than refuse (the command line starts the app and builds at once).
        if (!Build.CanBuild && (State.Status == null || State.IsRefreshing)) await State.RefreshAsync();
        if (!Build.CanBuild)
        {
            var blockers = Build.Blockers();
            ShowNotice(InfoBarSeverity.Warning, "Can't build yet",
                blockers.Count > 0 ? "Missing: " + string.Join("; ", blockers) + "." : "Wait for the status check to finish.", null,
                blockers.Count > 0 && State.Status?.SdkInstalled == false ? [CommandButton("Environment", "view:environment")] : []);
            return;
        }
        NoticeBar.IsOpen = false;
        switch (id)
        {
            case "run":
                ShowDock("output", Output.Build);
                await Build.RunAsync(launchOptions, follow);
                break;
            case "build":
                ShowDock("output", Output.Build);
                await Build.BuildAsync();
                break;
            case "ipa":
                ShowDock("output", Output.Build);
                if (await Build.ExportIpaAsync() && Directory.Exists(Path.Combine(Ws.Path, "xtool")))
                    Ui.Open(Path.Combine(Ws.Path, "xtool"));
                break;
            case "test":
                await RunTestsAsync(null);
                break;
        }
    }

    /// <summary>F8 / Shift+F8: the next or previous issue, selected in the list and opened in the editor.</summary>
    private void GoToIssue(int step)
    {
        var issues = IssuesPanel.Ordered().Where(i => i.File != null).ToList();
        if (issues.Count == 0) { ShowDock("issues"); return; }
        _issueIndex = (_issueIndex + step + issues.Count) % issues.Count;
        if (_issueIndex < 0) _issueIndex = issues.Count - 1;
        var issue = issues[_issueIndex];
        ShowDock("issues");
        IssuesPanel.Select(issue);
        if (!EditorLauncher.OpenFile(issue.File!, issue.Line, issue.Column))
            ShowNotice(InfoBarSeverity.Warning, $"Couldn't open {issue.FileName}", "Choose the code editor in Settings.", null);
    }

    private async Task OpenFolderAsync()
    {
        if (await Ui.PickFolderAsync() is not { } folder) return;
        // Empty or a fresh clone: open it and offer to make it a project.
        if (Actions.CanInitIn(folder))
        {
            await OpenProjectAsync(folder);
            if (Ws.IsOpen && !Ws.IsProject && string.Equals(Ws.Path, Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), StringComparison.OrdinalIgnoreCase))
                ShowInitNotice(folder);
            return;
        }
        if (!File.Exists(Path.Combine(folder, "Package.swift")) && !await Ui.ConfirmAsync(Root.XamlRoot, "Not an xtool project",
                $"{folder} has no Package.swift. An xtool project has Package.swift and xtool.yml. Open it anyway?", "Open"))
            return;
        await OpenProjectAsync(folder);
    }

    /// <param name="inThisFolder">Start with "In this folder" chosen (the notice's Make it an iOS project).</param>
    private async Task NewProjectAsync(bool inThisFolder = false)
    {
        if (State.Status?.Xtool == null)
        {
            ShowNotice(InfoBarSeverity.Warning, "Build tools needed", "Install the build tools from the Environment checklist first.", null,
                CommandButton("Environment", "view:environment"));
            return;
        }
        if (_creating)
        {
            ShowNotice(InfoBarSeverity.Informational, "A project is being created", "Wait for it to finish.", Output.General);
            return;
        }
        if (!await RequireIdleAsync("create a project")) return;
        var here = Ws.IsOpen && !Ws.IsProject && Actions.CanInitIn(Ws.Path) ? Ws.Path : null;
        if (await Dialogs.NewProjectDialog.AskAsync(Root.XamlRoot, here, inThisFolder) is not { } answer) return;
        // The command line may have started one while the dialog was open.
        if (_creating || Build.IsRunning)
        {
            ShowNotice(InfoBarSeverity.Informational, "Busy", $"{(_creating ? "A project is being created" : Build.Command + " is running")}: create yours when it ends.", Output.General);
            return;
        }
        ShowDock("output", Output.General);
        var log = Output.To(Output.General);
        log("");
        log($"===== {(answer.InThisFolder ? "Make an iOS project" : "New project")} {answer.ProjectName}  {DateTime.Now:HH:mm:ss} =====");
        var folder = await CreateProjectAsync(answer.InThisFolder, answer.Location, answer.ProjectName, answer.BundleId,
            answer.TemplateId, answer.InitGit, log);
        if (folder == null)
        {
            ShowNotice(InfoBarSeverity.Error, "Couldn't create the project", "See the output below.", Output.General);
            return;
        }
        await OpenProjectAsync(folder);
        if (answer.SetUpVsCode) VsCodeSetup.Write(folder, AppExe, Wsl.TryToWslPath(AppExe), log);
        ShowNotice(InfoBarSeverity.Success, $"{answer.ProjectName} created",
            $"Edit Sources in your editor, then press {_keys.ShortcutFor("run") ?? "F5"} to build and run it on the device.", null,
            CommandButton(EditorLauncher.EditorName() is { } editor ? $"Open in {editor}" : "Open folder", "editor"),
            CommandButton("Run", "run"));
    }

    /// <summary>The folder isn't a project but can become one: Make it an iOS project... opens it (if it
    /// isn't open yet) and New project with "In this folder" chosen.</summary>
    private void ShowInitNotice(string folder)
    {
        var make = new Button { Content = "Make it an iOS project..." };
        make.Click += async (_, _) =>
        {
            NoticeBar.IsOpen = false;
            try
            {
                if (!Ws.IsOpen || !string.Equals(Ws.Path, Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), StringComparison.OrdinalIgnoreCase))
                    await OpenProjectAsync(folder);
                await NewProjectAsync(inThisFolder: true);
            }
            catch (Exception ex)
            {
                App.LogCrash(ex);
                ShowNotice(InfoBarSeverity.Error, "Something went wrong", ex.Message, null);
            }
        };
        ShowNotice(InfoBarSeverity.Informational, "Not an xtool project",
            $"{Path.GetFileName(folder)} is empty or a fresh clone: it can become an iOS project in place, its files kept.", null, make);
    }

    private async Task SetUpVsCodeAsync()
    {
        if (!RequireProject()) return;
        var log = Output.To(Output.General);
        ShowDock("output", Output.General);
        var written = VsCodeSetup.Write(Ws.Path, AppExe, Wsl.TryToWslPath(AppExe), log);
        var remote = await EditorLauncher.HasWslExtensionAsync();
        ShowNotice(InfoBarSeverity.Success, "VS Code is set up for this project",
            $"{written}. Ctrl+Shift+B in VS Code builds with iOS Dev Setup; errors show in VS Code's Problems." +
            (remote ? "" : " For Swift completion and live errors, install VS Code's WSL extension and choose WSL in Settings."),
            null, CommandButton("Open in VS Code", "editor"));
    }

    private async Task ShowShortcutsAsync()
    {
        var names = _commands.ToDictionary(c => c.Id, c => c.Title);
        var lines = _keys.Bindings
            .GroupBy(b => b.Command)
            .Select(g => (Keys: string.Join(", ", g.Select(b => b.Key.ToString())), Title: names.GetValueOrDefault(g.Key, g.Key)))
            .Select(x => $"{x.Keys,-22} {x.Title}");
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = "Keyboard shortcuts",
            Content = new ScrollViewer
            {
                MaxHeight = 480,
                Content = new TextBlock
                {
                    Text = string.Join("\n", lines) + "\n\nIn the explorer and the Issues list: Enter or double-click opens the file." +
                           "\nAlt opens the menus (Alt+F File, Alt+P Product, Alt+D Device, Alt+V View, Alt+H Help)." +
                           "\nHelp > Edit keyboard shortcuts changes them.",
                    FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                    IsTextSelectionEnabled = true,
                    TextWrapping = TextWrapping.Wrap,
                },
            },
            PrimaryButtonText = "Edit shortcuts",
            CloseButtonText = "Close",
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) EditKeybindings();
    }

    private async Task ShowAboutAsync()
    {
        var s = State.Status;
        var version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "?";
        var text =
            $"iOS Dev Setup {version}\n" +
            $"Windows {Environment.OSVersion.Version}, .NET {Environment.Version}\n" +
            $"WSL distribution: {Settings.Distro}{(s?.WslUser is { } u ? $" (user {u})" : "")}\n" +
            $"Swift: {s?.Swift ?? "not installed"}\n" +
            $"xtool: {s?.Xtool ?? "not installed"}\n" +
            $"iOS SDK: {s?.Sdk ?? "unknown"}\n" +
            $"pymobiledevice3: {(s?.LauncherInstalled == true ? "installed" : "not installed")}\n" +
            $"Apple Mobile Device Service: {(s?.AppleServiceRunning == true ? "running" : s?.AppleServiceInstalled == true ? "stopped" : "not installed")}\n" +
            $"Device: {(s?.DeviceReady == true ? $"{s.DeviceModel} with iOS {s.DeviceOs}" : "none")}\n" +
            $"Data folder: {AppSettings.DataDir}";
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = "About iOS Dev Setup",
            Content = new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = "An IDE for iOS apps on Windows, without the text editor: write code in VS Code, build with xtool in Ubuntu (WSL), run on your iPhone or iPad.", TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = text, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap },
                },
            },
            PrimaryButtonText = "Copy diagnostics",
            CloseButtonText = "Close",
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            var package = new Windows.ApplicationModel.DataTransfer.DataPackage();
            // Diagnostics for a bug report: versions and states only, no paths or names.
            package.SetText(string.Join("\n", text.Split('\n').Where(l => !l.StartsWith("Data folder", StringComparison.Ordinal))
                .Select(l => l.StartsWith("WSL distribution", StringComparison.Ordinal) ? $"WSL distribution: {Settings.Distro}" : l)));
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(package);
        }
    }

    // ------------------------------------------------------------------ screen in its own window
    private UIElement ScreenElsewhere()
    {
        var back = new Button { Content = "Bring the screen back here", HorizontalAlignment = HorizontalAlignment.Center };
        back.Click += (_, _) => _screenWindow?.Close();
        return new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "The screen is in its own window.", HorizontalAlignment = HorizontalAlignment.Center, Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"] },
                back,
            },
        };
    }

    private Action? _popOutThemeChanged;

    /// <summary>The pop-out follows the app theme like the main window (<see cref="ApplyTheme"/>).</summary>
    private static void ApplyPopOutTheme(Window window)
    {
        if (window.Content is FrameworkElement el)
            el.RequestedTheme = Settings.Theme switch { "light" => ElementTheme.Light, "dark" => ElementTheme.Dark, _ => ElementTheme.Default };
        window.AppWindow.TitleBar.PreferredTheme = Settings.Theme switch
        {
            "light" => TitleBarTheme.Light,
            "dark" => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };
    }

    /// <summary>Moves the Screen view into a window of its own (always on top), to watch the app while reading the log.</summary>
    private void PopOutScreen()
    {
        if (_screenWindow != null) { _screenWindow.Activate(); return; }
        _screen.SetShown(false);    // the WebView2 goes through about:blank before it changes window
        if (ReferenceEquals(PageHost.Content, _screen)) PageHost.Content = null;
        var window = new Window { Title = "Screen - iOS Dev Setup", SystemBackdrop = new MicaBackdrop() };
        // The IDE's title bar: Mica, the icon and "Screen", caption buttons in the app theme.
        var titleBar = new Grid { Height = 40, Padding = new Thickness(12, 0, 0, 0), ColumnSpacing = 8 };
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleBar.Children.Add(new FontIcon
        {
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 16,
            Foreground = (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"],
            Glyph = "",
        });
        var titleText = new TextBlock { Text = "Screen", VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(titleText, 1);
        titleBar.Children.Add(titleText);
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(titleBar);
        Grid.SetRow(_screen, 1);
        root.Children.Add(_screen);
        window.Content = root;
        window.ExtendsContentIntoTitleBar = true;
        window.SetTitleBar(titleBar);
        ApplyPopOutTheme(window);
        _popOutThemeChanged = () => ApplyPopOutTheme(window);
        var scale = WindowChrome.GetDpiForWindow(Hwnd) / 96.0;
        window.AppWindow.Resize(new SizeInt32((int)(520 * scale), (int)(860 * scale)));
        if (window.AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsAlwaysOnTop = true;
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(icon)) window.AppWindow.SetIcon(icon);
        window.Closed += (_, _) =>
        {
            _screen.SetShown(false);
            root.Children.Remove(_screen);
            window.Content = null;
            _popOutThemeChanged = null;
            _screen.PoppedOut = false;
            _screenWindow = null;
            _screen.RemoteCanPopOut = true;
            if (_view == "screen") PageHost.Content = _screen;
            _screen.SetShown(_view == "screen");
        };
        _screenWindow = window;
        _screen.PoppedOut = true;
        _screen.RemoteCanPopOut = false;
        Settings.DeviceVisible = false;     // the device isn't shown twice; closing the window doesn't bring the pane back
        Settings.Save();
        ApplyDevice();
        window.Activate();
        if (_view == "screen") PageHost.Content = ScreenElsewhere();
        _screen.SetShown(true);
    }

    // ------------------------------------------------------------------ shortcuts
    private static string KeybindingsPath => Path.Combine(AppSettings.DataDir, "keybindings.json");

    private void LoadKeybindings()
    {
        string? json = null;
        try
        {
            if (File.Exists(KeybindingsPath))
            {
                json = File.ReadAllText(KeybindingsPath);
                _keysWritten = File.GetLastWriteTimeUtc(KeybindingsPath);
            }
        }
        catch { }
        _keys = Keybindings.Create(json);
        _code.Keys = _keys.ForEditor();
        DevicePane.Keys = _keys.ForScreen();
        _screen.RemoteKeys = _keys.ForScreen();
        TerminalPanel.Keys = _keys.ForTerminal();
        _code.OpenExternalShortcut = _keys.ShortcutFor("open-external");
        if (_keys.Problems.Count > 0)
            ShowNotice(InfoBarSeverity.Warning, "Some keyboard shortcuts were skipped", string.Join(" ", _keys.Problems.Take(3)), null);
    }

    private void ReloadKeybindingsIfChanged()
    {
        try
        {
            if (!File.Exists(KeybindingsPath) || File.GetLastWriteTimeUtc(KeybindingsPath) == _keysWritten) return;
        }
        catch { return; }
        LoadKeybindings();
        SetUpShortcuts();
        LabelMenus();
    }

    private void EditKeybindings()
    {
        Directory.CreateDirectory(AppSettings.DataDir);
        if (!File.Exists(KeybindingsPath)) File.WriteAllText(KeybindingsPath, Keybindings.Template());
        // Outside any project, the built-in editor would show it read-only: it opens in the external editor.
        if (!EditorLauncher.OpenExternal(KeybindingsPath)) Ui.Open(KeybindingsPath);
    }

    private void SetUpShortcuts()
    {
        Root.KeyboardAccelerators.Clear();
        foreach (var (key, command) in _keys.Bindings)
        {
            var accelerator = new KeyboardAccelerator { Key = (VirtualKey)key.Key, Modifiers = (VirtualKeyModifiers)(int)key.Mods };
            var id = command;
            accelerator.Invoked += (sender, args) =>
            {
                args.Handled = true;
                if (DialogOpen()) return;
                _ = RunCommandAsync(id);
            };
            Root.KeyboardAccelerators.Add(accelerator);
        }
        // Accelerators would otherwise show tooltips on the root grid.
        Root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
    }

    private bool DialogOpen() =>
        Root.XamlRoot != null && VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Any(p => p.Child is ContentDialog);

    // ------------------------------------------------------------------ command palette
    // Go to file (Ctrl+P): the same box, over the project's files only, listed before anything is typed.
    // The mode is taken when the box opens: the toolbar button always opens the whole palette.
    private bool _paletteFilesOnly, _filesOnlyRequested;

    private void OpenPalette(bool filesOnly = false)
    {
        _filesOnlyRequested = filesOnly;
        // Already open (Go to file chosen in it, or Ctrl+P there): switch it in place.
        if (PaletteFlyout.IsOpen) PaletteFlyout_Opened(PaletteFlyout, EventArgs.Empty);
        else PaletteFlyout.ShowAt(PaletteButton);
    }

    // A search box over a list that is always shown (like VS Code's): type to filter, Up/Down to
    // choose, Enter or a click to run. Commands, recent projects and the project's files.
    private List<PaletteEntry> _paletteItems = [];
    private List<string>? _projectFiles;

    private void PaletteFlyout_Opened(object sender, object e)
    {
        _paletteFilesOnly = _filesOnlyRequested;
        _filesOnlyRequested = false;
        PaletteBox.Text = "";
        PaletteBox.PlaceholderText = _paletteFilesOnly ? "Type a file name (a folder too: core/count)" : "Type a command, a recent project or a file name";
        _projectFiles = null;
        FilterPalette();
        PaletteBox.Focus(FocusState.Programmatic);
    }

    private IEnumerable<PaletteEntry> PaletteCandidates(bool withFiles)
    {
        foreach (var c in _commands)
            yield return new PaletteEntry { Title = c.Title, Shortcut = _keys.ShortcutFor(c.Id) ?? "", Glyph = c.Glyph, Kind = "command", Key = c.Id };
        foreach (var path in Ws.Recent.Where(p => !string.Equals(p, Ws.Path, StringComparison.OrdinalIgnoreCase)))
            yield return new PaletteEntry { Title = "Open recent: " + Path.GetFileName(path), Detail = path, Glyph = "", Kind = "project", Key = path };
        if (!withFiles || !Ws.IsOpen) yield break;
        _projectFiles ??= ListProjectFiles(Ws.Path);
        foreach (var file in _projectFiles)
            yield return new PaletteEntry { Title = Path.GetFileName(file), Detail = Path.GetRelativePath(Ws.Path, file), Glyph = "", Kind = "file", Key = file };
    }

    private static List<string> ListProjectFiles(string root)
    {
        var files = new List<string>();
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".build", "xtool", ".git", ".swiftpm", ".vscode", "node_modules" };
        var pending = new Stack<string>([root]);
        while (pending.Count > 0 && files.Count < 5000)
        {
            var dir = pending.Pop();
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir))
                    if (!skip.Contains(Path.GetFileName(sub)) && !ExplorerFilter.IsHidden(Path.GetFileName(sub), atRoot: dir == root)) pending.Push(sub);
                files.AddRange(Directory.EnumerateFiles(dir));
            }
            catch { }
        }
        return files;
    }

    private void FilterPalette()
    {
        var query = PaletteBox.Text.Trim();
        if (_paletteFilesOnly && Ws.IsOpen)
        {
            _projectFiles ??= ListProjectFiles(Ws.Path);
            _paletteItems = FileSearch.Rank(query, _projectFiles, Ws.Path)
                .Select(file => new PaletteEntry { Title = Path.GetFileName(file), Detail = Path.GetRelativePath(Ws.Path, file), Glyph = "", Kind = "file", Key = file })
                .ToList();
            PaletteList.ItemsSource = _paletteItems;
            if (_paletteItems.Count > 0) PaletteList.SelectedIndex = 0;
            return;
        }
        var recent = Settings.RecentCommands;
        var items = new List<PaletteEntry>();
        foreach (var entry in PaletteCandidates(withFiles: query.Length >= 2))
        {
            var score = query.Length == 0 ? 1 : FuzzyMatch.Score(query, entry.Title);
            if (score == 0 && entry.Kind == "file" && query.Contains('/') ) score = FuzzyMatch.Score(query, entry.Detail);
            if (score == 0) continue;
            var position = entry.Kind == "command" ? recent.IndexOf(entry.Key) : -1;
            entry.Score = score + (position >= 0 ? 500 - position * 40 : 0) + (entry.Kind == "file" ? -50 : 0);
            items.Add(entry);
        }
        _paletteItems = query.Length == 0
            ? items.OrderByDescending(e => e.Score).ThenBy(e => e.Kind == "command" ? 0 : 1).ToList()
            : items.OrderByDescending(e => e.Score).Take(80).ToList();
        PaletteList.ItemsSource = _paletteItems;
        if (_paletteItems.Count > 0) PaletteList.SelectedIndex = 0;
    }

    private void PaletteBox_TextChanged(object sender, TextChangedEventArgs e) => FilterPalette();

    private void PaletteBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var count = _paletteItems.Count;
        if (count == 0) return;
        switch (e.Key)
        {
            case VirtualKey.Down: PaletteList.SelectedIndex = (PaletteList.SelectedIndex + 1) % count; break;
            case VirtualKey.Up: PaletteList.SelectedIndex = (PaletteList.SelectedIndex - 1 + count) % count; break;
            case VirtualKey.Enter: RunPaletteItem(Math.Max(0, PaletteList.SelectedIndex)); break;
            default: return;
        }
        if (PaletteList.SelectedItem != null) PaletteList.ScrollIntoView(PaletteList.SelectedItem);
        e.Handled = true;
    }

    private void PaletteList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PaletteEntry entry) RunPaletteItem(_paletteItems.IndexOf(entry));
    }

    private void RunPaletteItem(int index)
    {
        if (index < 0 || index >= _paletteItems.Count) return;
        var entry = _paletteItems[index];
        if (entry is { Kind: "command", Key: "go-to-file" } && Ws.IsOpen)
        {
            OpenPalette(filesOnly: true);
            return;
        }
        PaletteFlyout.Hide();
        switch (entry.Kind)
        {
            case "project": _ = OpenProjectAsync(entry.Key); break;
            case "file":
                if (!EditorLauncher.OpenFile(entry.Key))
                    ShowNotice(InfoBarSeverity.Warning, $"Couldn't open {entry.Title}", "Choose the code editor in Settings.", null);
                break;
            default:
                Settings.RecentCommands.Remove(entry.Key);
                Settings.RecentCommands.Insert(0, entry.Key);
                if (Settings.RecentCommands.Count > 8) Settings.RecentCommands.RemoveRange(8, Settings.RecentCommands.Count - 8);
                Settings.Save();
                _ = RunCommandAsync(entry.Key);
                break;
        }
    }
}

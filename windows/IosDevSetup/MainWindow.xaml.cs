using System.Runtime.InteropServices;
using IosDevSetup.Controls;
using IosDevSetup.Models;
using IosDevSetup.Pages;
using IosDevSetup.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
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
/// Environment, Settings), the project explorer, a bottom panel (Output, Issues, Device log) and a
/// status bar. Every command has an id and runs through <see cref="RunCommandAsync"/>, whether it
/// comes from a menu, a button, a shortcut or the command palette.
/// </summary>
public sealed partial class MainWindow : Window
{
    // Views are created once so running work and output survive switching.
    private readonly ProjectPage _project = new();
    private readonly SetupPage _setup = new();
    private readonly DevicePage _device = new();
    private readonly ScreenPage _screen = new();
    private readonly SettingsPage _settings = new();

    private readonly Dictionary<string, ConsoleView> _consoles = [];
    private readonly DispatcherQueueTimer _clock;
    private readonly List<CommandInfo> _commands;
    private bool _firstStatus = true;
    private bool _appsListed;
    private int _nextIssue;

    private static AppState State => AppState.Current;
    private static AppSettings Settings => State.Settings;
    private static BuildService Build => BuildService.Current;
    private static Workspace Ws => Workspace.Current;

    private sealed record CommandInfo(string Id, string Title, string? Shortcut = null);

    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        SystemBackdrop = new MicaBackdrop();

        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);
        var scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        AppWindow.Resize(new SizeInt32((int)(1360 * scale), (int)(880 * scale)));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(980 * scale);
            presenter.PreferredMinimumHeight = (int)(640 * scale);
        }
        CenterOnScreen();

        _commands = BuildCommandList();
        SetUpOutput();
        SetUpLayout();
        SetUpShortcuts();

        // Pages and controls talk to the window through these.
        _project.Execute = id => _ = RunCommandAsync(id);
        _project.OpenRecent = OpenProjectAsync;
        DeviceMenu.Navigate = Navigate;
        DeviceMenu.Failed += (title, message) => ShowNotice(InfoBarSeverity.Error, title, message, Output.Device);
        DeviceMenu.Summary += (text, tone) =>
        {
            StatusDeviceText.Text = text;
            StatusDeviceDot.Fill = DeviceMenu.ToneBrush(tone);
        };
        AccountMenu.Navigate = Navigate;
        AccountMenu.Failed += (title, message) => ShowNotice(InfoBarSeverity.Error, title, message, Output.General);
        Explorer.OpenRequested += (_, _) => _ = RunCommandAsync("open-folder");
        Explorer.NewRequested += (_, _) => _ = RunCommandAsync("new-project");
        Explorer.Notice += (_, text) => ShowNotice(InfoBarSeverity.Warning, text, "Choose the code editor in Settings.", null);
        IssuesPanel.Notice += (_, text) => ShowNotice(InfoBarSeverity.Warning, text, "", null);
        IssuesPanel.CountsChanged += (_, _) => UpdateIssueCounts();
        DeviceLog.RunningChanged += (_, _) => LogTab.Text = DeviceLog.IsRunning ? "Device log ●" : "Device log";

        Build.Log = Output.To(Output.Build);
        Build.SignIn = _ => AccountMenu.SignInAsync();
        Build.Attach(DispatcherQueue);
        Build.Changed += (_, _) => UpdateBuildUi();
        Build.AppOpened += (_, _) =>
        {
            if (!Settings.LogOnRun) return;
            ShowDock("log");
            DeviceLog.FollowApp();
        };

        Ws.Init();
        Ws.Changed += (_, _) => UpdateProjectUi();
        State.StatusChanged += (_, _) => OnStatus();
        State.RefreshingChanged += (_, _) =>
        {
            CheckingRing.IsActive = State.IsRefreshing;
            CheckingText.Text = State.IsRefreshing ? "Checking..." : "";
        };

        _clock = DispatcherQueue.CreateTimer();
        _clock.Interval = TimeSpan.FromSeconds(1);
        _clock.Tick += (_, _) => UpdateActivity();

        ConfigBox.SelectedIndex = Settings.Configuration == "release" ? 1 : 0;
        Nav.SelectedItem = ProjectItem;
        UpdateProjectUi();
        UpdateBuildUi();

        Closed += (_, _) =>
        {
            Build.Stop();
            DeviceLog.Stop();
            _screen.StopViewing();
            UsbmuxBridge.Stop();
        };
        State.Start(DispatcherQueue);
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private void CenterOnScreen()
    {
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var size = AppWindow.Size;
        AppWindow.Move(new PointInt32(area.X + Math.Max(0, (area.Width - size.Width) / 2), area.Y + Math.Max(0, (area.Height - size.Height) / 2)));
    }

    // ------------------------------------------------------------------ layout
    private void SetUpLayout()
    {
        ApplyExplorer();
        ApplyDock();

        ExplorerSplitter.Dragged += delta =>
            ExplorerColumn.Width = new GridLength(Math.Clamp(ExplorerColumn.ActualWidth + delta, 160, Math.Max(200, Body.ActualWidth - 360)));
        ExplorerSplitter.DragCompleted += () => { Settings.ExplorerWidth = ExplorerColumn.ActualWidth; Settings.Save(); };
        DockSplitter.Dragged += delta =>
            DockRow.Height = new GridLength(Math.Clamp(DockRow.ActualHeight - delta, 100, Math.Max(140, Main.ActualHeight - 160)));
        DockSplitter.DragCompleted += () => { Settings.DockHeight = DockRow.ActualHeight; Settings.Save(); };

        // The menu bar sits in the title bar: let clicks through to it.
        Menus.SizeChanged += (_, _) => UpdateTitleBarRegions();
        AppTitleBar.SizeChanged += (_, _) => UpdateTitleBarRegions();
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

    private void ApplyExplorer()
    {
        var show = Settings.ExplorerVisible;
        Explorer.Visibility = ExplorerSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ExplorerColumn.Width = show ? new GridLength(Math.Clamp(Settings.ExplorerWidth, 160, 700)) : new GridLength(0);
        ExplorerMenuItem.IsChecked = show;
    }

    private void ApplyDock()
    {
        var show = Settings.DockVisible;
        Dock.Visibility = DockSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        DockRow.Height = show ? new GridLength(Math.Clamp(Settings.DockHeight, 100, 900)) : new GridLength(0);
        PanelMenuItem.IsChecked = show;
    }

    private void ToggleExplorer()
    {
        Settings.ExplorerVisible = !Settings.ExplorerVisible;
        Settings.Save();
        ApplyExplorer();
    }

    private void ToggleDock()
    {
        Settings.DockVisible = !Settings.DockVisible;
        Settings.Save();
        ApplyDock();
    }

    /// <summary>Shows the panel on a tab: "output", "issues", "log".</summary>
    private void ShowDock(string tab, string? channel = null)
    {
        if (!Settings.DockVisible) { Settings.DockVisible = true; Settings.Save(); ApplyDock(); }
        DockTabs.SelectedItem = tab switch { "issues" => IssuesTab, "log" => LogTab, _ => OutputTab };
        if (channel != null && _consoles.ContainsKey(channel)) ChannelBox.SelectedItem = channel;
    }

    private void DockTabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (OutputHost == null || ChannelBox == null || IssuesPanel == null || DeviceLog == null) return;  // while loading
        var tab = sender.SelectedItem?.Tag as string ?? "output";
        OutputHost.Visibility = ChannelBox.Visibility = tab == "output" ? Visibility.Visible : Visibility.Collapsed;
        IssuesPanel.Visibility = tab == "issues" ? Visibility.Visible : Visibility.Collapsed;
        DeviceLog.Visibility = tab == "log" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ClearDock_Click(object sender, RoutedEventArgs e)
    {
        switch (DockTabs.SelectedItem?.Tag as string)
        {
            case "issues": Build.Issues.Clear(); break;
            case "log": DeviceLog.Clear(); break;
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
            var console = new ConsoleView { ShowClearButton = false };  // the panel has Clear
            _consoles[channel] = console;
            Output.Attach(channel, console.Append);
            ChannelBox.Items.Add(channel);
        }
        ChannelBox.SelectedItem = Output.Build;
        Output.Reveal = channel => DispatcherQueue.TryEnqueue(() => ShowDock("output", channel));
    }

    private void ChannelBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ChannelBox.SelectedItem is string channel && _consoles.TryGetValue(channel, out var console))
            OutputHost.Content = console;
    }

    /// <summary>A message above the view, with a link to the output channel that explains it.</summary>
    private void ShowNotice(InfoBarSeverity severity, string title, string message, string? channel, Button? action = null)
    {
        NoticeBar.Severity = severity;
        NoticeBar.Title = title;
        NoticeBar.Message = message;
        if (action == null && channel != null)
        {
            action = new Button { Content = "Show output" };
            action.Click += (_, _) => { NoticeBar.IsOpen = false; ShowDock("output", channel); };
        }
        NoticeBar.ActionButton = action;
        NoticeBar.IsOpen = true;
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
        var tag = args.IsSettingsSelected ? "settings" : (args.SelectedItem as NavigationViewItem)?.Tag as string;
        PageHost.Content = tag switch
        {
            "settings" => _settings,
            "screen" => _screen,
            "device" => _device,
            "environment" => _setup,
            _ => _project,
        };
        if (tag == "device" && !_appsListed && State.Status is { DeviceReady: true, LauncherInstalled: true })
        {
            _appsListed = true;
            _ = _device.RefreshAppsAsync();
        }
    }

    // ------------------------------------------------------------------ state → UI
    private void OnStatus()
    {
        var todo = _setup.Steps.Count(s => s.State == StepState.Todo);
        SetupBadge.Value = todo;
        SetupBadge.Visibility = todo > 0 ? Visibility.Visible : Visibility.Collapsed;
        StatusEnvironment.Visibility = todo > 0 ? Visibility.Visible : Visibility.Collapsed;
        EnvironmentText.Text = todo == 1 ? "1 setup step to do" : $"{todo} setup steps to do";

        var s = State.Status;
        StatusAccountText.Text = s?.SignedIn == true ? s.AuthField("Apple ID") ?? "Signed in" : s?.Xtool == null ? "No build tools" : "Signed out";
        ToolTipService.SetToolTip(StatusAccount, s?.SignedIn == true ? "Apple ID used to sign apps" : "Sign in with your Apple ID");

        // First run, or tools missing: start on the checklist.
        if (_firstStatus && s != null)
        {
            _firstStatus = false;
            if (todo > 0 && !Ws.IsProject) Navigate("environment");
        }
        UpdateProjectUi();
        UpdateBuildUi();
    }

    private void UpdateProjectUi()
    {
        var name = Ws.IsOpen ? Ws.Name : "No project";
        ProjectText.Text = name;
        ToolTipService.SetToolTip(ProjectButton, Ws.IsOpen ? Ws.Path : "Open or create a project");
        WindowTitle.Text = Ws.IsOpen ? $"{name} - iOS Dev Setup" : "iOS Dev Setup";
        AppWindow.Title = WindowTitle.Text;
        CloseProjectItem.IsEnabled = Ws.IsOpen;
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
        RecentMenu.IsEnabled = RecentMenu.Items.Count > 0;
    }

    private void UpdateBuildUi()
    {
        RunButton.IsEnabled = BuildButton.IsEnabled = !Build.IsRunning;
        StopButton.IsEnabled = Build.IsRunning;
        StatusConfig.Text = Settings.Configuration == "release" ? "Release" : "Debug";
        StatusApp.Text = Build.AppOpenedAt is { } at ? $"App opened at {at:HH:mm}" : "";
        if (Build.IsRunning) _clock.Start(); else _clock.Stop();
        UpdateActivity();
    }

    private void UpdateActivity()
    {
        ActivityRing.IsActive = Build.IsRunning;
        if (Build.IsRunning)
        {
            ActivityIcon.Visibility = Visibility.Collapsed;
            var seconds = Build.StartedAt is { } start ? (int)(DateTime.Now - start).TotalSeconds : 0;
            ActivityText.Text = $"{Build.Step ?? Build.Command}...  {seconds} s";
            ToolTipService.SetToolTip(ActivityButton, $"{Build.Command}: show the output");
            return;
        }
        if (Build.ResultTitle == null)
        {
            ActivityIcon.Visibility = Visibility.Collapsed;
            ActivityText.Text = Ws.IsOpen ? $"{Ws.Name} | Ready" : "Ready";
            ToolTipService.SetToolTip(ActivityButton, null);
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
        ActivityText.Text = Build.ResultTitle;
        ToolTipService.SetToolTip(ActivityButton, Build.ResultMessage);
    }

    private void UpdateIssueCounts()
    {
        ErrorsText.Text = IssuesPanel.Errors.ToString();
        WarningsText.Text = IssuesPanel.Warnings.ToString();
        var total = IssuesPanel.Errors + IssuesPanel.Warnings;
        IssuesTab.Text = total > 0 ? $"Issues ({total})" : "Issues";
        _nextIssue = 0;
    }

    private void Activity_Click(object sender, RoutedEventArgs e)
    {
        if (!Build.IsRunning && Build.ResultKind == ResultKind.Error && IssuesPanel.Errors > 0) ShowDock("issues");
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
        ProjectMenu.Items.Add(MenuItem("Open folder...", "open-folder", "", "Ctrl+O"));
        ProjectMenu.Items.Add(MenuItem("New project...", "new-project", "", "Ctrl+Shift+N"));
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
            ProjectMenu.Items.Add(MenuItem(EditorMenuItem.Text, "editor", "", "Ctrl+Shift+O"));
            ProjectMenu.Items.Add(MenuItem("Reveal in File Explorer", "reveal", ""));
            ProjectMenu.Items.Add(MenuItem("Open Ubuntu terminal here", "terminal", ""));
            ProjectMenu.Items.Add(MenuItem("Close project", "close-project", ""));
        }
    }

    private MenuFlyoutItem MenuItem(string text, string command, string glyph, string? shortcut = null)
    {
        var item = new MenuFlyoutItem { Text = text, Tag = command, Icon = new FontIcon { Glyph = glyph } };
        if (shortcut != null) item.KeyboardAcceleratorTextOverride = shortcut;
        item.Click += Command_Click;
        return item;
    }

    private async Task OpenProjectAsync(string folder)
    {
        if (!Directory.Exists(folder))
        {
            ShowNotice(InfoBarSeverity.Warning, "Folder not found", folder, null);
            return;
        }
        NoticeBar.IsOpen = false;
        Build.Issues.Clear();
        await Ws.OpenAsync(folder);
        Navigate("project");
    }

    // ------------------------------------------------------------------ commands
    private List<CommandInfo> BuildCommandList() =>
    [
        new("run", "Run: build, install and open the app", "F5"),
        new("build", "Build", "Ctrl+B"),
        new("stop", "Stop", "Shift+F5"),
        new("ipa", "Export signed .ipa"),
        new("clean", "Clean build folder", "Ctrl+Shift+K"),
        new("open-app", "Open the app on the device"),
        new("close-app", "Close the app on the device"),
        new("next-issue", "Go to next issue", "F8"),
        new("new-project", "New project", "Ctrl+Shift+N"),
        new("open-folder", "Open folder", "Ctrl+O"),
        new("close-project", "Close project"),
        new("editor", "Open the project in the editor", "Ctrl+Shift+O"),
        new("reveal", "Reveal the project in File Explorer"),
        new("terminal", "Open an Ubuntu terminal in the project"),
        new("view:project", "View: Project"),
        new("view:screen", "View: Screen"),
        new("view:device", "View: Device details and apps"),
        new("view:environment", "View: Environment (setup checklist)"),
        new("view:settings", "View: Settings", "Ctrl+,"),
        new("toggle-explorer", "View: Show or hide the explorer", "Ctrl+Shift+E"),
        new("toggle-panel", "View: Show or hide the panel", "Ctrl+J"),
        new("show-output", "View: Output", "Ctrl+Shift+U"),
        new("show-issues", "View: Issues", "Ctrl+Shift+M"),
        new("show-log", "View: Device log", "Ctrl+Shift+Y"),
        new("start-log", "Device log: start or stop"),
        new("screenshot", "Device: Take a screenshot"),
        new("crashes", "Device: Get crash reports"),
        new("restart-connection", "Device: Restart connection"),
        new("pair", "Device: Pair (Trust this computer)"),
        new("sign-in", "Apple ID: Sign in"),
        new("shortcuts", "Help: Keyboard shortcuts"),
        new("data-folder", "Help: Open the data folder"),
    ];

    private async void Command_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string id) await RunCommandAsync(id);
    }

    private async Task RunCommandAsync(string id)
    {
        try
        {
            await RunCommandCoreAsync(id);
        }
        catch (Exception ex)
        {
            App.LogCrash(ex);
            ShowNotice(InfoBarSeverity.Error, "Something went wrong", ex.Message, null);
        }
    }

    private async Task RunCommandCoreAsync(string id)
    {
        if (id.StartsWith("view:", StringComparison.Ordinal)) { Navigate(id[5..]); return; }
        switch (id)
        {
            case "run":
            case "build":
            case "ipa":
                await BuildCommandAsync(id);
                break;
            case "stop": Build.Stop(); break;
            case "clean":
                if (!RequireProject()) return;
                if (!await Ui.ConfirmAsync(Root.XamlRoot, "Clean build folder",
                        "Deletes the project's .build and xtool folders. The next build compiles everything again.", "Clean")) return;
                ShowDock("output", Output.Build);
                await Build.CleanAsync();
                break;
            case "open-app":
            case "close-app":
                if (!RequireProject()) return;
                ShowDock("output", Output.Build);
                await (id == "open-app" ? Build.OpenAppAsync() : Build.CloseAppAsync());
                break;
            case "next-issue": GoToNextIssue(); break;

            case "new-project": await NewProjectAsync(); break;
            case "open-folder": await OpenFolderAsync(); break;
            case "close-project":
                Build.Issues.Clear();
                await Ws.CloseAsync();
                Navigate("project");
                break;
            case "editor":
                if (!RequireProject()) return;
                if (!EditorLauncher.OpenFolder(Ws.Path))
                    ShowNotice(InfoBarSeverity.Warning, "Couldn't open the editor", "Choose the code editor in Settings.", null);
                break;
            case "reveal":
                if (RequireProject()) Ui.Open(Ws.Path);
                break;
            case "terminal":
                if (RequireProject()) Actions.OpenTerminalIn(Ws.Path);
                break;

            case "toggle-explorer": ToggleExplorer(); break;
            case "toggle-panel": ToggleDock(); break;
            case "show-output": ShowDock("output"); break;
            case "show-issues": ShowDock("issues"); break;
            case "show-log": ShowDock("log"); break;
            case "start-log":
                ShowDock("log");
                if (DeviceLog.IsRunning) DeviceLog.Stop(); else _ = DeviceLog.StartAsync();
                break;
            case "palette": OpenPalette(); break;

            case "screenshot": Navigate("device"); await _device.TakeScreenshotAsync(); break;
            case "crashes": Navigate("device"); await _device.GetCrashReportsAsync(); break;
            case "restart-connection": ShowDock("output", Output.Device); await DeviceMenu.Restart(); break;
            case "pair": ShowDock("output", Output.Device); await DeviceMenu.Pair(); break;
            case "sign-in": await AccountMenu.SignInAsync(); break;

            case "shortcuts": await ShowShortcutsAsync(); break;
            case "data-folder":
                Directory.CreateDirectory(AppSettings.DataDir);
                Ui.Open(AppSettings.DataDir);
                break;
            case "exit": Close(); break;
        }
    }

    private bool RequireProject()
    {
        if (Ws.IsOpen) return true;
        ShowNotice(InfoBarSeverity.Informational, "No project open", "Open a project folder or create one first (File menu).", null);
        return false;
    }

    private async Task BuildCommandAsync(string id)
    {
        if (Build.IsRunning) return;
        if (!Ws.IsOpen) { RequireProject(); return; }
        if (!Build.CanBuild)
        {
            var missing = Build.Missing();
            ShowNotice(InfoBarSeverity.Warning, "Can't build yet",
                missing.Count > 0 ? "Missing: " + string.Join("; ", missing) + "." : "Wait for the status check to finish.", null);
            return;
        }
        NoticeBar.IsOpen = false;
        ShowDock("output", Output.Build);
        switch (id)
        {
            case "run": await Build.RunAsync(); break;
            case "build": await Build.BuildAsync(); break;
            case "ipa":
                if (await Build.ExportIpaAsync() && Directory.Exists(Path.Combine(Ws.Path, "xtool")))
                    Ui.Open(Path.Combine(Ws.Path, "xtool"));
                break;
        }
        // Like an IDE: after a failed build, show what failed.
        if (Build.Phase == BuildPhase.Failed && Build.Issues.Counts().Errors > 0) ShowDock("issues");
    }

    private void GoToNextIssue()
    {
        var issues = Build.Issues.Snapshot().Where(i => i.File != null)
            .OrderBy(i => i.IsError ? 0 : 1).ToList();
        if (issues.Count == 0) { ShowDock("issues"); return; }
        var issue = issues[_nextIssue % issues.Count];
        _nextIssue++;
        if (!EditorLauncher.OpenFile(issue.File!, issue.Line, issue.Column))
            ShowNotice(InfoBarSeverity.Warning, $"Couldn't open {issue.FileName}", "Choose the code editor in Settings.", null);
    }

    private async Task OpenFolderAsync()
    {
        if (await Ui.PickFolderAsync() is not { } folder) return;
        if (!File.Exists(Path.Combine(folder, "Package.swift")) && !await Ui.ConfirmAsync(Root.XamlRoot, "Not an xtool project",
                $"{folder} has no Package.swift. An xtool project has Package.swift and xtool.yml. Open it anyway?", "Open"))
            return;
        await OpenProjectAsync(folder);
    }

    private async Task NewProjectAsync()
    {
        if (State.Status?.Xtool == null)
        {
            ShowNotice(InfoBarSeverity.Warning, "Build tools needed", "Install the build tools from the Environment checklist first.", null);
            Navigate("environment");
            return;
        }
        if (await Dialogs.NewProjectDialog.AskAsync(Root.XamlRoot) is not { } answer) return;
        ShowDock("output", Output.General);
        var log = Output.To(Output.General);
        log("");
        log($"===== New project {answer.ProjectName}  {DateTime.Now:HH:mm:ss} =====");
        var folder = await Actions.NewProjectAsync(answer.Location, answer.ProjectName, answer.BundleId, log);
        if (folder == null)
        {
            ShowNotice(InfoBarSeverity.Error, "Couldn't create the project", "See the output below.", Output.General);
            return;
        }
        await OpenProjectAsync(folder);
        var open = new Button { Content = EditorLauncher.EditorName() is { } editor ? $"Open in {editor}" : "Open folder" };
        open.Click += (_, _) => { NoticeBar.IsOpen = false; EditorLauncher.OpenFolder(folder); };
        ShowNotice(InfoBarSeverity.Success, $"{answer.ProjectName} created",
            "Edit Sources in your editor, then press F5 to build and run it on the device.", null, open);
    }

    private async Task ShowShortcutsAsync()
    {
        var text = string.Join("\n", _commands.Where(c => c.Shortcut != null).Select(c => $"{c.Shortcut,-14} {c.Title}"));
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = "Keyboard shortcuts",
            Content = new TextBlock
            {
                Text = text + "\n\nIn the explorer and the Issues list: Enter or double-click opens the file.",
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                IsTextSelectionEnabled = true,
                TextWrapping = TextWrapping.Wrap,
            },
            CloseButtonText = "Close",
        };
        await dialog.ShowAsync();
    }

    // ------------------------------------------------------------------ shortcuts
    private void SetUpShortcuts()
    {
        void Add(VirtualKey key, VirtualKeyModifiers modifiers, string command)
        {
            var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
            accelerator.Invoked += (sender, args) =>
            {
                args.Handled = true;
                if (DialogOpen()) return;
                _ = RunCommandAsync(command);
            };
            Root.KeyboardAccelerators.Add(accelerator);
        }
        const VirtualKeyModifiers Ctrl = VirtualKeyModifiers.Control;
        const VirtualKeyModifiers CtrlShift = VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift;

        Add(VirtualKey.F5, VirtualKeyModifiers.None, "run");
        Add(VirtualKey.F5, VirtualKeyModifiers.Shift, "stop");
        Add(VirtualKey.B, Ctrl, "build");
        Add(VirtualKey.K, CtrlShift, "clean");
        Add(VirtualKey.F8, VirtualKeyModifiers.None, "next-issue");
        Add(VirtualKey.N, CtrlShift, "new-project");
        Add(VirtualKey.O, Ctrl, "open-folder");
        Add(VirtualKey.O, CtrlShift, "editor");
        Add(VirtualKey.P, CtrlShift, "palette");
        Add(VirtualKey.F1, VirtualKeyModifiers.None, "palette");
        Add(VirtualKey.E, CtrlShift, "toggle-explorer");
        Add(VirtualKey.J, Ctrl, "toggle-panel");
        Add(VirtualKey.U, CtrlShift, "show-output");
        Add(VirtualKey.M, CtrlShift, "show-issues");
        Add(VirtualKey.Y, CtrlShift, "show-log");
        Add((VirtualKey)188, Ctrl, "view:settings");  // Ctrl+, (VK_OEM_COMMA)
        // Accelerators would otherwise show tooltips on the root grid.
        Root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
    }

    private bool DialogOpen() =>
        Root.XamlRoot != null && VisualTreeHelper.GetOpenPopupsForXamlRoot(Root.XamlRoot).Any(p => p.Child is ContentDialog);

    // ------------------------------------------------------------------ command palette
    private void OpenPalette() => PaletteFlyout.ShowAt(PaletteButton);

    // A search box over a list that is always shown (like VS Code's): type to filter, Up/Down to
    // choose, Enter or a click to run.
    private List<CommandInfo> _paletteItems = [];

    private void PaletteFlyout_Opened(object sender, object e)
    {
        PaletteBox.Text = "";
        FilterPalette();
        PaletteBox.Focus(FocusState.Programmatic);
    }

    private static string Label(CommandInfo c) => c.Shortcut != null ? $"{c.Title}    ({c.Shortcut})" : c.Title;

    private void FilterPalette()
    {
        var words = PaletteBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _paletteItems = _commands
            .Where(c => words.All(w => c.Title.Contains(w, StringComparison.OrdinalIgnoreCase) || c.Id.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        PaletteList.ItemsSource = _paletteItems.Select(Label).ToList();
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
        if (PaletteList.ItemsSource is List<string> labels && e.ClickedItem is string label)
            RunPaletteItem(labels.IndexOf(label));
    }

    private void RunPaletteItem(int index)
    {
        if (index < 0 || index >= _paletteItems.Count) return;
        var id = _paletteItems[index].Id;
        PaletteFlyout.Hide();
        _ = RunCommandAsync(id);
    }
}

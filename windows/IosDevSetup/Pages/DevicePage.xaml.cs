using System.Collections.ObjectModel;
using IosDevSetup.Models;
using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IosDevSetup.Pages;

public sealed partial class DevicePage : Page
{
    /// <summary>Runs a window command ("run", "view:device"...): one home per command.</summary>
    public Action<string>? Execute { get; set; }

    private static AppState State => AppState.Current;
    private bool _busy;
    private bool _appsBusy;

    private static Action<string> Log => Output.To(Output.Device);

    /// <summary>Apps the user installed on the device (not Apple's).</summary>
    public ObservableCollection<DeviceApp> Apps { get; } = [];

    public DevicePage()
    {
        InitializeComponent();
        State.StatusChanged += (_, _) =>
        {
            Update();
            // The project's bundle ID is read with the status: re-mark its app when it changes.
            var bundle = Workspace.Current.IsProject ? State.Status?.BundleId : null;
            if (bundle != _markedFor && _allApps.Count > 0) ShowApps();
        };
        State.RefreshingChanged += (_, _) => RefreshRing.IsActive = State.IsRefreshing;
        Update();
    }

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    private void Update()
    {
        var s = State.Status;
        if (s == null) return;

        (InfoBarSeverity severity, string title, string message) = s switch
        {
            { AppleServiceInstalled: false } => (InfoBarSeverity.Warning, "Apple Mobile Device Support is missing",
                "Install Apple Devices from the Environment checklist: its service talks to the device."),
            { Link: DeviceLink.Attached } => (InfoBarSeverity.Warning, "Still passed through to WSL",
                "The old usbipd route stalls installs. Click Move to Windows in the toolbar."),
            { WrongDriver: true } => (InfoBarSeverity.Warning, "Leftover generic driver",
                "It hides the device from Apple's service. Click Restore Apple driver."),
            { AppleServiceRunning: false } => (InfoBarSeverity.Warning, "Apple's service is stopped", "Click Start Apple service."),
            { BridgeRunning: false } or { MuxAvailable: false } => (InfoBarSeverity.Warning, "Ubuntu isn't linked to Apple's service",
                "Click Restart connection. " + s.BridgeMessage),
            { DeviceUdid: null } => (InfoBarSeverity.Informational, "Plug in your device", "Connect it with a cable and unlock it."),
            { DeviceReady: true } => (InfoBarSeverity.Success, "Ready", "Build and run with F5 or the Run button in the toolbar."),
            _ => (InfoBarSeverity.Warning, "Not trusted yet", "Unlock the device, click Pair and tap Trust on it. " + s.DeviceError),
        };
        Hint.Severity = severity;
        Hint.Title = title;
        Hint.Message = message;

        PairButton.IsEnabled = !_busy && s.DeviceUdid != null;
        // Highlighted only when pairing is the thing to do.
        PairButton.Style = s.DeviceUdid != null && !s.DeviceReady
            ? (Style)Application.Current.Resources["AccentButtonStyle"]
            : (Style)Application.Current.Resources["DefaultButtonStyle"];
        RestartButton.IsEnabled = !_busy && s.DistroPresent && s.AppleServiceInstalled;
        ServiceButton.IsEnabled = !_busy && s.AppleServiceInstalled && !s.AppleServiceRunning;
        RestoreButton.IsEnabled = !_busy && s.WrongDriver;
        var tools = !_busy && s.DeviceReady && s.LauncherInstalled;
        ScreenshotButton.IsEnabled = CrashesButton.IsEnabled = tools;
        UpdateAppButtons();

        DetailsGrid.Children.Clear();
        DetailsGrid.RowDefinitions.Clear();
        AddDetail("Device", s.DeviceReady ? $"{s.DeviceName} · {s.DeviceModel} · iOS {s.DeviceOs}" : "-");
        AddDetail("UDID", ScreenshotMode.Text(s.DeviceUdid ?? "-"));
        AddDetail("Developer Mode", s.DeveloperMode switch
        {
            true => "on",
            false => "off: Settings > Privacy & Security > Developer Mode (needed to open your apps)",
            _ => "-",
        });
        AddDetail("Apple service", !s.AppleServiceInstalled ? "not installed"
            : s.AppleServiceRunning ? "running (Apple Mobile Device Service)" : "stopped");
        AddDetail("Link from Ubuntu", s.BridgeRunning && s.MuxAvailable ? "running (bridge to Apple's service)"
            : "not running" + (s.BridgeMessage is { } m ? ": " + m : ""));
        AddDetail("Windows driver", s.WindowsDriver == null ? "-"
            : s.WrongDriver ? $"WinUSB ({s.WindowsInf}): leftover, hides the device from Apple's service"
            : $"{s.WindowsDriver} ({s.WindowsInf}): Apple's");
        AddDetail("USB passthrough", s.Link == DeviceLink.Attached ? "attached to WSL (old route: move it back)" : "not used");
    }

    private void AddDetail(string label, string value)
    {
        var row = DetailsGrid.RowDefinitions.Count;
        DetailsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var l = new TextBlock { Text = label, Foreground = Res("TextFillColorSecondaryBrush") };
        var v = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        Grid.SetRow(l, row);
        Grid.SetRow(v, row);
        Grid.SetColumn(v, 1);
        DetailsGrid.Children.Add(l);
        DetailsGrid.Children.Add(v);
    }

    private async Task Run(Func<EnvStatus, Action<string>, Task> work)
    {
        if (State.Status is not { } s || _busy) return;
        _busy = true;
        Update();
        Output.Reveal?.Invoke(Output.Device);
        try { await work(s, Log); }
        catch (Exception ex) { Log("Error: " + ex.Message); }
        finally
        {
            _busy = false;
            await State.RefreshNowAsync();
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await State.RefreshNowAsync();

    private async void Pair_Click(object sender, RoutedEventArgs e) =>
        await Run(async (_, log) => await Actions.PairAsync(log));

    private async void Restart_Click(object sender, RoutedEventArgs e) =>
        await Run(async (_, log) =>
        {
            Actions.RestartBridge(log);
            await UsbmuxBridge.WaitReadyAsync(TimeSpan.FromSeconds(8));
        });

    private async void Service_Click(object sender, RoutedEventArgs e) =>
        await Run(async (_, log) => await Actions.StartAppleServiceAsync(log));

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (!await Ui.ConfirmAsync(XamlRoot, "Restore Apple driver",
                "This removes the generic WinUSB driver from the device so Windows reinstalls Apple's driver " +
                "and Apple's service can see it.",
                "Restore")) return;
        await Run(async (s, log) => await Actions.RestoreAppleDriverAsync(s, log));
    }

    // ------------------------------------------------------------------ tools
    private async void Screenshot_Click(object sender, RoutedEventArgs e) => await TakeScreenshotAsync();

    // Crash reports have one home: the Crashes panel (pull, read, find the line).
    private void Crashes_Click(object sender, RoutedEventArgs e) => Execute?.Invoke("crashes");

    /// <summary>Saves a PNG of the device screen in Pictures\iOS Dev Setup and shows it in File Explorer.</summary>
    public async Task TakeScreenshotAsync()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "iOS Dev Setup");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, $"Device {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png");
        await Run(async (_, log) =>
        {
            if (await Actions.ScreenshotAsync(file, log) && File.Exists(file))
            {
                log("Saved " + file);
                Controls.ProjectExplorer.Reveal(file);
            }
        });
    }

    // ------------------------------------------------------------------ apps
    private DeviceApp? Selected => AppsList.SelectedItem as DeviceApp;

    private void UpdateAppButtons()
    {
        var ready = !_appsBusy && State.Status is { DeviceReady: true, LauncherInstalled: true };
        AppsRefreshButton.IsEnabled = ready;
        AppOpenButton.IsEnabled = AppCloseButton.IsEnabled = AppUninstallButton.IsEnabled = ready && Selected != null;
        AppsRing.IsActive = _appsBusy;
    }

    private void AppsList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateAppButtons();

    private async Task RunApps(Func<Action<string>, Task> work)
    {
        if (_appsBusy) return;
        _appsBusy = true;
        UpdateAppButtons();
        try { await work(Log); }
        catch (Exception ex) { Log("Error: " + ex.Message); }
        finally
        {
            _appsBusy = false;
            UpdateAppButtons();
        }
    }

    /// <summary>Lists the apps (the first time the view is shown, and on Refresh).</summary>
    public Task RefreshAppsAsync() => RunApps(async log =>
    {
        AppsText.Text = "Reading the app list...";
        var apps = await Actions.ListAppsAsync(log);
        if (apps != null)
        {
            _allApps = apps;
            _listedAt = DateTime.Now;
        }
        ShowApps(failed: apps == null);
    });

    private List<DeviceApp> _allApps = [];
    private string? _markedFor;
    private DateTime _listedAt;

    /// <summary>
    /// Fills the list: by default only apps signed here (free account: XTL-...) and the project's app,
    /// the project's app first and marked. "Show all" lists every app the user installed.
    /// </summary>
    private void ShowApps(bool failed = false)
    {
        var bundle = Workspace.Current.IsProject ? State.Status?.BundleId : null;
        _markedFor = bundle;
        var marked = _allApps.Select(a => new DeviceApp(a.BundleId, a.Name, a.Version) { IsCurrent = a.Matches(bundle) }).ToList();
        var mine = marked.Where(a => a.IsCurrent || a.IsXtool).ToList();
        var showAll = AppsShowAll.IsChecked == true || mine.Count == 0;
        var shown = (showAll ? marked : mine).OrderByDescending(a => a.IsCurrent).ToList();
        var selected = Selected?.BundleId;
        Apps.Clear();
        foreach (var app in shown) Apps.Add(app);
        AppsList.SelectedItem = Apps.FirstOrDefault(a => a.BundleId == selected);
        if (failed)
        {
            AppsText.Text = "Couldn't read the list: see the Output panel (Device).";
            return;
        }
        if (_listedAt == default) return;
        var hidden = marked.Count - shown.Count;
        AppsText.Text = $"{shown.Count} app{(shown.Count == 1 ? "" : "s")}"
            + (hidden > 0 ? $" signed here ({hidden} other{(hidden == 1 ? "" : "s")} hidden)" : "")
            + $" · listed at {_listedAt:HH:mm}";
    }

    private void AppsShowAll_Click(object sender, RoutedEventArgs e) => ShowApps();

    private async void AppsRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAppsAsync();

    private async void AppOpen_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } app) return;
        await RunApps(async log =>
        {
            var problem = await Actions.LaunchBundleAsync(app.BundleId, log);
            log(problem == null ? $"{app.Name} is open." : $"Couldn't open {app.Name}: {problem}.");
        });
    }

    private async void AppClose_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } app) return;
        await RunApps(async log =>
        {
            var problem = await Actions.StopBundleAsync(app.BundleId, log);
            log(problem == null ? $"{app.Name} is closed." : $"Couldn't close {app.Name}: {problem}.");
        });
    }

    private async void AppUninstall_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } app) return;
        if (!await Ui.ConfirmAsync(XamlRoot, $"Uninstall {app.Name}?",
                $"{app.Name} ({app.BundleId}) and its data are removed from the device. This can't be undone.",
                "Uninstall")) return;
        var removed = false;
        await RunApps(async log => removed = await Actions.UninstallAsync(app.BundleId, log));
        if (removed) await RefreshAppsAsync();
    }

}

using IosDevSetup.Models;
using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IosDevSetup.Pages;

public sealed partial class DevicePage : Page
{
    private static AppState State => AppState.Current;
    private bool _busy;

    /// <summary>This page's output console, for device actions started from the status header.</summary>
    public Action<string> Log => OutputConsole.Writer;

    public DevicePage()
    {
        InitializeComponent();
        State.StatusChanged += (_, _) => Update();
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
                "Install Apple Devices from the Setup page: its service talks to the device."),
            { Link: DeviceLink.Attached } => (InfoBarSeverity.Warning, "Still passed through to WSL",
                "The old usbipd route stalls installs. Click Move to Windows in the bar above."),
            { WrongDriver: true } => (InfoBarSeverity.Warning, "Leftover generic driver",
                "It hides the device from Apple's service. Click Restore Apple driver."),
            { AppleServiceRunning: false } => (InfoBarSeverity.Warning, "Apple's service is stopped", "Click Start Apple service."),
            { BridgeRunning: false } or { MuxAvailable: false } => (InfoBarSeverity.Warning, "Ubuntu isn't linked to Apple's service",
                "Click Restart connection. " + s.BridgeMessage),
            { DeviceUdid: null } => (InfoBarSeverity.Informational, "Plug in your device", "Connect it with a cable and unlock it."),
            { DeviceReady: true } => (InfoBarSeverity.Success, "Ready", "Build and run from the Build & Run page."),
            _ => (InfoBarSeverity.Warning, "Not trusted yet", "Unlock the device, click Pair and tap Trust on it. " + s.DeviceError),
        };
        Hint.Severity = severity;
        Hint.Title = title;
        Hint.Message = message;

        PairButton.IsEnabled = !_busy && s.DeviceUdid != null;
        RestartButton.IsEnabled = !_busy && s.DistroPresent && s.AppleServiceInstalled;
        ServiceButton.IsEnabled = !_busy && s.AppleServiceInstalled && !s.AppleServiceRunning;
        RestoreButton.IsEnabled = !_busy && s.WrongDriver;

        DetailsGrid.Children.Clear();
        DetailsGrid.RowDefinitions.Clear();
        AddDetail("Device", s.DeviceReady ? $"{s.DeviceName} · {s.DeviceModel} · iOS {s.DeviceOs}" : "-");
        AddDetail("UDID", s.DeviceUdid ?? "-");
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
        try { await work(s, OutputConsole.Writer); }
        catch (Exception ex) { OutputConsole.Append("Error: " + ex.Message); }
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
}

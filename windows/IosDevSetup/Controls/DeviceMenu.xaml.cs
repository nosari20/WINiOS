using IosDevSetup.Models;
using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IosDevSetup.Controls;

/// <summary>
/// The toolbar's run destination: the device, its connection state, the one action that fixes it
/// (Pair, Start service...) and a menu of device actions. Output goes to the Device channel.
/// </summary>
public sealed partial class DeviceMenu : UserControl
{
    public enum Tone { Neutral, Good, Caution }
    private enum DeviceStep { None, Setup, Release, Driver, StartService, Restart, Pair }

    private DeviceStep _step;
    private bool _busy;
    private string? _lastDeviceName;

    /// <summary>Opens a view: "environment", "device".</summary>
    public Action<string>? Navigate { get; set; }

    /// <summary>A narrow window: the icon only (the name is in the tooltip).</summary>
    public bool Compact
    {
        get => DeviceTitle.Visibility == Visibility.Collapsed;
        set => DeviceTitle.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>An action failed: title, message (shown by the window, with a link to the output).</summary>
    public event Action<string, string>? Failed;

    /// <summary>Raised after each update, for the status bar: text and tone.</summary>
    public event Action<string, Tone>? Summary;

    private static AppState State => AppState.Current;
    private static Action<string> Log => Output.To(Output.Device);

    public DeviceMenu()
    {
        InitializeComponent();
        State.StatusChanged += (_, _) => Update();
        Update();
    }

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    public static Brush ToneBrush(Tone tone) => Res(tone switch
    {
        Tone.Good => "SystemFillColorSuccessBrush",
        Tone.Caution => "SystemFillColorCautionBrush",
        _ => "SystemFillColorNeutralBrush",
    });

    private void Update()
    {
        if (_busy) return;
        var s = State.Status;
        if (s?.DeviceReady == true) _lastDeviceName = s.DeviceName;
        var known = _lastDeviceName ?? "iPad or iPhone";

        (string title, string state, string detail, Tone tone, DeviceStep step, string? action) = s switch
        {
            null => ("Device", "Checking", "Looking for your iPad or iPhone...", Tone.Neutral, DeviceStep.None, null),
            { AppleServiceInstalled: false } => ("Device", "Setup needed",
                "Apple Mobile Device Support is missing: install it from the Environment checklist.", Tone.Caution, DeviceStep.Setup, "Open Environment"),
            { Link: DeviceLink.Attached } => (known, "In WSL",
                "Still on the old USB passthrough, which stalls installs. Move it back to Windows.", Tone.Caution, DeviceStep.Release, "Move to Windows"),
            { WrongDriver: true } => (known, "Wrong driver",
                "A leftover generic driver hides it from Apple's service. Restoring asks for administrator rights.", Tone.Caution, DeviceStep.Driver, "Restore driver"),
            { AppleServiceRunning: false } => ("Device", "Service stopped",
                "Apple Mobile Device Service isn't running. Starting it asks for administrator rights.", Tone.Caution, DeviceStep.StartService, "Start service"),
            { BridgeRunning: false } or { MuxAvailable: false } => ("Device", "Not linked",
                "Ubuntu can't reach Apple's service. " + (s.BridgeMessage ?? ""), Tone.Caution, DeviceStep.Restart, "Restart"),
            { DeviceUdid: null } => ("No device", "",
                "Plug in your iPad or iPhone with a cable and unlock it.", Tone.Neutral, DeviceStep.None, null),
            { DeviceReady: false } => (known, "Not trusted",
                "Unlock the device, click Pair, then tap Trust on it.", Tone.Caution, DeviceStep.Pair, "Pair"),
            { DeveloperMode: false } => (s.DeviceName!, "Dev Mode off",
                $"{s.DeviceModel} · iOS {s.DeviceOs}. Turn on Developer Mode to open your apps: Settings > Privacy & Security > " +
                "Developer Mode, then restart. The option appears once an app from this PC has been installed.",
                Tone.Caution, DeviceStep.None, null),
            _ => (s.DeviceName!, "", $"{s.DeviceModel} · iOS {s.DeviceOs} · connected", Tone.Good, DeviceStep.None, null),
        };

        DeviceTitle.Text = title;
        DeviceState.Text = state;
        DeviceState.Visibility = state.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Dot.Fill = ToneBrush(tone);
        MenuTitle.Text = state.Length > 0 ? $"{title}: {state}" : title;
        MenuDetail.Text = detail;
        ToolTipService.SetToolTip(DeviceButton, detail);
        _step = step;
        DeviceAction.Content = action;
        DeviceAction.Visibility = action == null ? Visibility.Collapsed : Visibility.Visible;
        DeviceAction.IsEnabled = true;
        DeviceButton.IsEnabled = true;
        MenuRestart.IsEnabled = s is { DistroPresent: true, AppleServiceInstalled: true };
        MenuPair.IsEnabled = s?.DeviceUdid != null;
        Summary?.Invoke(state.Length > 0 ? $"{title} · {state}" : s?.DeviceReady == true ? $"{title} · iOS {s.DeviceOs}" : title, tone);
    }

    private async Task Run(string busyText, string failTitle, Func<Action<string>, Task<bool>> work)
    {
        if (_busy) return;
        _busy = true;
        Menu.Hide();
        DeviceBusy.IsActive = true;
        DeviceAction.IsEnabled = false;
        DeviceButton.IsEnabled = false;
        DeviceState.Text = busyText;
        DeviceState.Visibility = Visibility.Visible;
        Dot.Fill = ToneBrush(Tone.Neutral);

        var lines = new List<string>();
        void Write(string line)
        {
            lines.Add(line);
            Log(line);
        }

        bool ok;
        try { ok = await work(Write); }
        catch (Exception ex) { Write("Error: " + ex.Message); ok = false; }

        DeviceBusy.IsActive = false;
        _busy = false;
        if (!ok)
        {
            var last = lines.LastOrDefault(l => !string.IsNullOrWhiteSpace(l) && !l.StartsWith('>')) ?? lines.LastOrDefault() ?? "";
            Failed?.Invoke(failTitle, last.StartsWith("Error: ", StringComparison.Ordinal) ? XtoolLogin.Explain(last) : last);
        }
        await State.RefreshNowAsync();
        Update();
    }

    private async void DeviceAction_Click(object sender, RoutedEventArgs e)
    {
        if (_step == DeviceStep.Setup) { Navigate?.Invoke("environment"); return; }
        if (State.Status is not { } s) return;
        switch (_step)
        {
            case DeviceStep.Release:
                await Run("Moving...", "Couldn't move the device", log => Actions.ReleaseFromWslAsync(s, log));
                break;
            case DeviceStep.Driver:
                if (!await Ui.ConfirmAsync(XamlRoot, "Restore Apple driver",
                        "This removes the generic WinUSB driver from the device so Windows reinstalls Apple's driver " +
                        "and Apple's service can see it.", "Restore")) return;
                await Run("Restoring...", "Couldn't restore the driver", log => Actions.RestoreAppleDriverAsync(s, log));
                break;
            case DeviceStep.StartService:
                await Run("Starting...", "Couldn't start Apple's service", log => Actions.StartAppleServiceAsync(log));
                break;
            case DeviceStep.Restart: await Restart(); break;
            case DeviceStep.Pair: await Pair(); break;
        }
    }

    public Task Restart() => Run("Restarting...", "Couldn't restart the connection", async log =>
    {
        Actions.RestartBridge(log);
        await UsbmuxBridge.WaitReadyAsync(TimeSpan.FromSeconds(8));
        return UsbmuxBridge.Running;
    });

    public Task Pair() => Run("Pairing...", "Couldn't pair the device", log => Actions.PairAsync(log));

    private async void Restart_Click(object sender, RoutedEventArgs e) => await Restart();

    private async void Pair_Click(object sender, RoutedEventArgs e) => await Pair();

    private void Details_Click(object sender, RoutedEventArgs e)
    {
        Menu.Hide();
        Navigate?.Invoke("device");
    }
}

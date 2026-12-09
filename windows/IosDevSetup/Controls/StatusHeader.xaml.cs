using IosDevSetup.Models;
using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IosDevSetup.Controls;

/// <summary>
/// Always-visible bar with the device connection and the Apple ID sign-in, each with its main action.
/// </summary>
public sealed partial class StatusHeader : UserControl
{
    private enum Tone { Neutral, Accent, Good, Caution }
    private enum DeviceStep { None, Setup, Release, Driver, StartService, Restart, Pair }
    private enum AccountStep { None, Setup, SignIn }

    private DeviceStep _deviceStep;
    private AccountStep _accountStep;
    private bool _deviceBusy, _accountBusy;
    private string? _lastDeviceName;

    /// <summary>Where device actions write their output (the Device page console).</summary>
    public Action<string>? DeviceLog { get; set; }

    /// <summary>Where account actions write their output (the Settings page console).</summary>
    public Action<string>? AccountLog { get; set; }

    /// <summary>Opens a page: "setup", "device", "settings".</summary>
    public Action<string>? Navigate { get; set; }

    private static AppState State => AppState.Current;

    public StatusHeader()
    {
        InitializeComponent();
        State.StatusChanged += (_, _) => Update();
        Update();
    }

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    private static void Paint(Border pill, TextBlock text, FontIcon icon, Tone tone)
    {
        (string back, string fore) = tone switch
        {
            Tone.Good => ("SystemFillColorSuccessBackgroundBrush", "SystemFillColorSuccessBrush"),
            Tone.Caution => ("SystemFillColorCautionBackgroundBrush", "SystemFillColorCautionBrush"),
            Tone.Accent => ("SystemFillColorAttentionBackgroundBrush", "AccentTextFillColorPrimaryBrush"),
            _ => ("SystemFillColorNeutralBackgroundBrush", "TextFillColorSecondaryBrush"),
        };
        pill.Background = Res(back);
        text.Foreground = Res(fore);
        icon.Foreground = Res(fore);
    }

    private void Update()
    {
        var s = State.Status;
        if (!_deviceBusy) UpdateDevice(s);
        if (!_accountBusy) UpdateAccount(s);
    }

    // ------------------------------------------------------------------ device
    private void UpdateDevice(EnvStatus? s)
    {
        if (s?.DeviceReady == true) _lastDeviceName = s.DeviceName;
        var known = _lastDeviceName ?? "iPad or iPhone";

        (string title, string state, string detail, Tone tone, DeviceStep step, string? action) = s switch
        {
            null => ("Device", "Checking", "Looking for your iPad or iPhone...", Tone.Neutral, DeviceStep.None, null),
            { AppleServiceInstalled: false } => ("Device", "Setup needed",
                "Apple Mobile Device Support is missing: install it from the Setup checklist.", Tone.Caution, DeviceStep.Setup, "Open Setup"),
            { Link: DeviceLink.Attached } => (known, "In WSL",
                "Still on the old USB passthrough, which stalls installs. Move it back to Windows.", Tone.Caution, DeviceStep.Release, "Move to Windows"),
            { WrongDriver: true } => (known, "Wrong driver",
                "A leftover generic driver hides it from Apple's service. Restoring asks for administrator rights.", Tone.Caution, DeviceStep.Driver, "Restore driver"),
            { AppleServiceRunning: false } => ("Device", "Service stopped",
                "Apple Mobile Device Service isn't running. Starting it asks for administrator rights.", Tone.Caution, DeviceStep.StartService, "Start service"),
            { BridgeRunning: false } or { MuxAvailable: false } => ("Device", "Not linked",
                "Ubuntu can't reach Apple's service. " + (s.BridgeMessage ?? ""), Tone.Caution, DeviceStep.Restart, "Restart"),
            { DeviceUdid: null } => ("No device", "Not connected",
                "Plug in your iPad or iPhone with a cable and unlock it.", Tone.Neutral, DeviceStep.None, null),
            { DeviceReady: false } => (known, "Not trusted",
                "Unlock the device, click Pair, then tap Trust on it.", Tone.Caution, DeviceStep.Pair, "Pair"),
            { DeveloperMode: false } => (s.DeviceName!, "Dev Mode off",
                $"{s.DeviceModel} · iOS {s.DeviceOs} · turn on Developer Mode to open your apps",
                Tone.Caution, DeviceStep.None, null),
            _ => (s.DeviceName!, "Connected", $"{s.DeviceModel} · iOS {s.DeviceOs}", Tone.Good, DeviceStep.None, null),
        };

        DeviceTitle.Text = title;
        DeviceState.Text = state;
        DeviceDetail.Text = detail;
        Paint(DevicePill, DeviceState, DeviceIcon, tone);
        ToolTipService.SetToolTip(DevicePill, s?.DeveloperMode == false
            ? "On the device: Settings > Privacy & Security > Developer Mode, then restart it. " +
              "The option appears once an app from this PC has been installed."
            : null);
        _deviceStep = step;
        DeviceAction.Content = action;
        DeviceAction.Visibility = action == null ? Visibility.Collapsed : Visibility.Visible;
        DeviceAction.IsEnabled = true;
        DeviceMore.IsEnabled = true;

        MenuRestart.IsEnabled = s is { DistroPresent: true, AppleServiceInstalled: true };
        MenuPair.IsEnabled = s?.DeviceUdid != null;
    }

    private async Task RunDevice(string busyText, string failTitle, Func<Action<string>, Task<bool>> work)
    {
        if (_deviceBusy) return;
        _deviceBusy = true;
        ErrorBar.IsOpen = false;
        DeviceBusy.IsActive = true;
        DeviceAction.IsEnabled = false;
        DeviceMore.IsEnabled = false;
        DeviceState.Text = busyText;
        Paint(DevicePill, DeviceState, DeviceIcon, Tone.Neutral);

        var lines = new List<string>();
        void Log(string line)
        {
            lines.Add(line);
            DeviceLog?.Invoke(line);
        }

        bool ok;
        try { ok = await work(Log); }
        catch (Exception ex) { Log("Error: " + ex.Message); ok = false; }

        DeviceBusy.IsActive = false;
        _deviceBusy = false;
        if (!ok) ShowError(failTitle, lines, "device");
        await State.RefreshNowAsync();
        Update();
    }

    private async void DeviceAction_Click(object sender, RoutedEventArgs e)
    {
        if (_deviceStep == DeviceStep.Setup) { Navigate?.Invoke("setup"); return; }
        if (State.Status is not { } s) return;
        switch (_deviceStep)
        {
            case DeviceStep.Release:
                await RunDevice("Moving...", "Couldn't move the device", log => Actions.ReleaseFromWslAsync(s, log));
                break;
            case DeviceStep.Driver:
                if (!await Ui.ConfirmAsync(XamlRoot, "Restore Apple driver",
                        "This removes the generic WinUSB driver from the device so Windows reinstalls Apple's driver " +
                        "and Apple's service can see it.", "Restore")) return;
                await RunDevice("Restoring...", "Couldn't restore the driver", log => Actions.RestoreAppleDriverAsync(s, log));
                break;
            case DeviceStep.StartService:
                await RunDevice("Starting...", "Couldn't start Apple's service", log => Actions.StartAppleServiceAsync(log));
                break;
            case DeviceStep.Restart: await Restart(); break;
            case DeviceStep.Pair: await Pair(); break;
        }
    }

    private Task Restart() => RunDevice("Restarting...", "Couldn't restart the connection", async log =>
    {
        Actions.RestartBridge(log);
        await UsbmuxBridge.WaitReadyAsync(TimeSpan.FromSeconds(8));
        return UsbmuxBridge.Running;
    });

    private Task Pair() =>
        RunDevice("Pairing...", "Couldn't pair the device", log => Actions.PairAsync(log));

    private async void Restart_Click(object sender, RoutedEventArgs e) => await Restart();

    private async void Pair_Click(object sender, RoutedEventArgs e) => await Pair();

    private void DeviceDetails_Click(object sender, RoutedEventArgs e) => Navigate?.Invoke("device");

    // ------------------------------------------------------------------ Apple ID
    private void UpdateAccount(EnvStatus? s)
    {
        (string title, string state, string detail, Tone tone, AccountStep step, string? action) = s switch
        {
            null => ("Apple ID", "Checking", "", Tone.Neutral, AccountStep.None, null),
            { Xtool: null } => ("Apple ID", "Unavailable",
                "Needs the build tools: see the Setup checklist.", Tone.Neutral, AccountStep.Setup, "Open Setup"),
            { SignedIn: true } => (s.AuthField("Apple ID") ?? "Apple ID", "Signed in", AccountDetailText(s),
                Tone.Good, AccountStep.None, null),
            _ => ("Apple ID", "Signed out",
                "Sign in to install apps on your device. A free Apple ID works.", Tone.Caution, AccountStep.SignIn, "Sign in"),
        };

        AccountTitle.Text = title;
        AccountState.Text = state;
        AccountDetail.Text = detail;
        Paint(AccountPill, AccountState, AccountIcon, tone);
        _accountStep = step;
        AccountAction.Content = action;
        AccountAction.Visibility = action == null ? Visibility.Collapsed : Visibility.Visible;
        AccountAction.IsEnabled = true;
        AccountMore.IsEnabled = s?.Xtool != null;
        MenuSignIn.Text = s?.SignedIn == true ? "Sign in with another Apple ID" : "Sign in";
        MenuSignOut.IsEnabled = s?.SignedIn == true;
    }

    private static string AccountDetailText(EnvStatus s)
    {
        var parts = new List<string>();
        if (s.AuthField("Team ID") is { } team) parts.Add("Team " + team);
        if (s.AuthField("Token expiry") is { } expiry) parts.Add("until " + expiry.Split(',')[0]);
        return parts.Count > 0 ? string.Join(" · ", parts) : "Signed in.";
    }

    private async Task RunAccount(string busyText, Func<Task> work)
    {
        if (_accountBusy) return;
        _accountBusy = true;
        AccountBusy.IsActive = true;
        AccountAction.IsEnabled = false;
        AccountMore.IsEnabled = false;
        AccountState.Text = busyText;
        Paint(AccountPill, AccountState, AccountIcon, Tone.Neutral);
        try { await work(); }
        catch (Exception ex) { ShowError("Apple ID", [ex.Message], "settings"); }
        finally
        {
            AccountBusy.IsActive = false;
            _accountBusy = false;
            Update();
        }
    }

    private async void AccountAction_Click(object sender, RoutedEventArgs e)
    {
        switch (_accountStep)
        {
            case AccountStep.Setup: Navigate?.Invoke("setup"); break;
            case AccountStep.SignIn: await SignIn(); break;
        }
    }

    private Task SignIn() => RunAccount("Signing in...", async () =>
        await Dialogs.SignInDialog.RunAsync(XamlRoot, AccountLog));

    private async void SignIn_Click(object sender, RoutedEventArgs e) => await SignIn();

    private async void SignOut_Click(object sender, RoutedEventArgs e)
    {
        if (!await Ui.ConfirmAsync(XamlRoot, "Sign out",
                "xtool forgets this Apple ID's session. Apps already on your device keep working until their profile expires.",
                "Sign out")) return;
        await RunAccount("Signing out...", async () =>
        {
            await Actions.SignOutAsync(AccountLog ?? (_ => { }));
            await State.RefreshNowAsync();
        });
    }

    // ------------------------------------------------------------------ errors
    private void ShowError(string title, IReadOnlyList<string> lines, string detailsPage)
    {
        var last = lines.LastOrDefault(l => !string.IsNullOrWhiteSpace(l) && !l.StartsWith('>'))
                   ?? lines.LastOrDefault() ?? "";
        ErrorBar.Title = title;
        ErrorBar.Message = last.StartsWith("Error: ", StringComparison.Ordinal) ? XtoolLogin.Explain(last) : last;
        var details = new Button { Content = "Show details" };
        details.Click += (_, _) => { ErrorBar.IsOpen = false; Navigate?.Invoke(detailsPage); };
        ErrorBar.ActionButton = details;
        ErrorBar.IsOpen = true;
    }
}

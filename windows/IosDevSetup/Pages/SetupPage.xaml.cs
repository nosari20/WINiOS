using System.Collections.ObjectModel;
using IosDevSetup.Models;
using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace IosDevSetup.Pages;

public sealed partial class SetupPage : Page
{
    /// <summary>This page's channel in the Output panel.</summary>
    private static readonly Action<string> OutLog = Output.To(Output.Environment);

    /// <summary>Runs a window command ("run", "view:device"...): one home per command.</summary>
    public Action<string>? Execute { get; set; }

    public ObservableCollection<SetupStep> Steps { get; } =
    [
        new(StepKey.Wsl, "WSL with Ubuntu",
            "Linux inside Windows. The iOS build tools run there."),
        new(StepKey.Toolchain, "Build tools in Ubuntu",
            "Swift 6.4, xtool (builds, signs and installs apps), libimobiledevice and Python (talk to the device), " +
            "pymobiledevice3 (opens apps on the device)."),
        new(StepKey.AppleService, "Apple Mobile Device Support",
            "Apple's Windows service for iPhone and iPad, from the Apple Devices app. Ubuntu reaches the device through it."),
        new(StepKey.Xip, "Xcode download (.xip)",
            "Needed once: the iOS SDK is extracted from it. Sign in with your Apple ID on Apple's site to download."),
        new(StepKey.Sdk, "iOS SDK installed",
            "Extracted from the Xcode .xip by xtool. Takes several minutes."),
        new(StepKey.SignIn, "Apple ID",
            "xtool signs your apps with it. A free Apple ID works: apps then last 7 days and 3 can be installed at once."),
        new(StepKey.Device, "iPhone or iPad trusts this computer",
            "Connect it with a cable, unlock it and tap Trust when it asks."),
        new(StepKey.DeveloperMode, "Developer Mode on the device",
            "iOS 16 and later open apps you build yourself only with it: Settings > Privacy & Security > Developer Mode " +
            "(the device restarts). The setting shows up there once an app from this PC is installed."),
        new(StepKey.FirstApp, "Your first app on the device",
            "Create a sample app and press Run. The first time, iOS asks you to trust your Apple ID: " +
            "Settings > General > VPN & Device Management, then tap your Apple ID and Trust."),
    ];


    private static AppState State => AppState.Current;

    public SetupPage()
    {
        InitializeComponent();
        State.StatusChanged += (_, _) => Update();
        State.RefreshingChanged += (_, _) => RefreshRing.IsActive = State.IsRefreshing;
        RefreshRing.IsActive = State.IsRefreshing;
        Update();
    }

    private SetupStep Step(StepKey key) => Steps.First(s => s.Key == key);

    private void Set(StepKey key, StepState state, string detail, string? action = null, string? secondary = null)
    {
        var step = Step(key);
        step.State = state;
        step.Detail = detail;
        step.ActionText = action;
        step.SecondaryText = secondary;
    }

    private void Update()
    {
        var s = State.Status;
        if (s == null) return;
        var distro = State.Settings.Distro;

        // WSL
        if (s.DistroPresent) Set(StepKey.Wsl, StepState.Ok, $"{distro} is installed.");
        else if (s.WslAvailable) Set(StepKey.Wsl, StepState.Todo, $"WSL works but {distro} isn't installed.", "Install Ubuntu");
        else Set(StepKey.Wsl, StepState.Todo, "WSL is not installed.", "Install WSL");

        // Toolchain
        if (!s.DistroPresent) Set(StepKey.Toolchain, StepState.Waiting, "Needs Ubuntu first.");
        else if (s.ToolchainReady) Set(StepKey.Toolchain, StepState.Ok, $"{s.Swift} · {s.Xtool} · libimobiledevice · pymobiledevice3", null, "Update");
        else
        {
            var missing = new List<string>();
            if (s.Swift == null) missing.Add("Swift");
            if (s.Xtool == null) missing.Add("xtool");
            if (!s.IdeviceToolsInstalled) missing.Add("libimobiledevice");
            if (!s.PythonInstalled) missing.Add("python3");
            if (!s.LauncherInstalled) missing.Add("pymobiledevice3");
            Set(StepKey.Toolchain, StepState.Todo, "Missing: " + string.Join(", ", missing) + ".", "Install");
        }

        // Apple Mobile Device Service
        if (!s.AppleServiceInstalled) Set(StepKey.AppleService, StepState.Todo, "Not installed. Install the Apple Devices app (Microsoft Store).", "Get Apple Devices");
        else if (s.AppleServiceRunning) Set(StepKey.AppleService, StepState.Ok, "Installed and running.");
        else Set(StepKey.AppleService, StepState.Todo, "Installed, but the service is stopped.", "Start service");

        // Xcode.xip
        if (s.XipPath != null) Set(StepKey.Xip, StepState.Ok, $"{Path.GetFileName(s.XipPath)} ({Ui.FormatSize(s.XipBytes)})", null, "Choose another");
        else if (s.XipDownloading) Set(StepKey.Xip, StepState.Waiting, "Download in progress...", null, "Choose file");
        else if (s.SdkInstalled) Set(StepKey.Xip, StepState.Ok, "Not needed any more: the SDK is installed.", null, "Choose file");
        else Set(StepKey.Xip, StepState.Todo, "Not found in Downloads. Get Xcode 27 or later (it matches Swift 6.4).", "Download", "Choose file");

        // SDK
        if (s.Xtool == null) Set(StepKey.Sdk, StepState.Waiting, "Needs the build tools.");
        else if (s.SdkInstalled) Set(StepKey.Sdk, StepState.Ok, s.Sdk!);
        else if (s.XipPath == null) Set(StepKey.Sdk, StepState.Waiting, "Needs the Xcode .xip.");
        else Set(StepKey.Sdk, StepState.Todo, "Not installed.", "Install SDK");

        // Apple ID
        if (s.Xtool == null) Set(StepKey.SignIn, StepState.Waiting, "Needs the build tools.");
        else if (s.SignedIn) Set(StepKey.SignIn, StepState.Ok, s.Auth ?? "Signed in.");
        else Set(StepKey.SignIn, StepState.Todo, "Not signed in.", "Sign in");

        // Device: unplugged is normal, so it isn't a step "to do".
        if (s.DeviceReady) Set(StepKey.Device, StepState.Ok, $"{s.DeviceModel ?? "Device"} · iOS {s.DeviceOs}");
        else if (s.DeviceUdid != null) Set(StepKey.Device, StepState.Todo, "Connected but not trusted yet: unlock it, click Pair and tap Trust.", "Pair", "Device page");
        else Set(StepKey.Device, StepState.Waiting, "No device connected. Plug it in with a cable and unlock it.", null, "Device page");

        // Developer Mode
        if (!s.DeviceReady) Set(StepKey.DeveloperMode, StepState.Waiting, "Needs the device.");
        else if (s.DeveloperMode == true) Set(StepKey.DeveloperMode, StepState.Ok, "On.");
        else if (s.DeveloperMode == false) Set(StepKey.DeveloperMode, StepState.Todo,
            "Off. Turn it on in Settings > Privacy & Security > Developer Mode; the device restarts and asks to confirm. " +
            "No such setting yet? It shows up once an app from this PC is installed: press Run once (it installs the app without opening it).");
        else Set(StepKey.DeveloperMode, StepState.Waiting, "Not known yet: Run tells you if it's off.");

        // First app
        var settings = State.Settings;
        if (settings.HasRunApp) Set(StepKey.FirstApp, StepState.Ok, "Done: an app was opened on the device from here.", null, "New project");
        else if (Workspace.Current.IsProject) Set(StepKey.FirstApp, StepState.Waiting, $"Press Run (F5) to install {Workspace.Current.Name} and open it.", "Run", "New project");
        else Set(StepKey.FirstApp, StepState.Todo, "Create a sample app: it's ready to run, with a tested core library.", "Create sample app");


        var done = Steps.Count(x => x.State == StepState.Ok);
        var todo = Steps.Count(x => x.State is StepState.Todo);
        Progress.Maximum = Steps.Count;
        Progress.Value = done;
        SummaryText.Text = todo == 0 && Steps.All(x => x.State is StepState.Ok or StepState.Info)
            ? "All prerequisites are installed."
            : $"{done} of {Steps.Count} done";
        CheckedText.Text = "Checked " + s.CheckedAt.ToString("HH:mm:ss");
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await State.RefreshNowAsync();

    private void ShowOutput()
    {
        Output.Reveal?.Invoke(Output.Environment);
    }

    // The installs go into Ubuntu's disk: say so before a long install when its drive is nearly full.
    private async Task<bool> RoomForAsync(string what, long needed)
    {
        if (InstallSpace.DriveOf(Wsl.DiskFolder(State.Settings.Distro)) is not { } drive) return true;
        long free;
        try { free = new DriveInfo(drive).AvailableFreeSpace; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return true; }
        if (InstallSpace.Problem(what, needed, free, drive) is not { } problem) return true;
        OutLog(problem);
        return await Ui.ConfirmAsync(XamlRoot, "Low disk space", problem + " Free some space first, or install anyway.", "Install anyway");
    }

    private async Task RunStep(StepKey key, Func<Action<string>, Task> work)
    {
        var step = Step(key);
        step.IsBusy = true;
        ShowOutput();
        try { await work(OutLog); }
        catch (Exception ex) { OutLog("Error: " + ex.Message); }
        finally
        {
            step.IsBusy = false;
            await State.RefreshNowAsync();
        }
    }

    private async void StepAction_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not StepKey key || State.Status is not { } s) return;
        switch (key)
        {
            case StepKey.Wsl:
                Actions.InstallWsl(OutLog);
                ShowOutput();
                break;
            case StepKey.Toolchain:
                if (await RoomForAsync("The build tools", InstallSpace.ToolchainBytes))
                    await RunStep(key, log => Actions.InstallToolchainAsync(log));
                break;
            case StepKey.AppleService when !s.AppleServiceInstalled:
                Actions.GetAppleDevices(OutLog);
                ShowOutput();
                break;
            case StepKey.AppleService:
                await RunStep(key, log => Actions.StartAppleServiceAsync(log));
                break;
            case StepKey.Xip:
                OutLog("Opening Apple's download page. Download the newest Xcode .xip into Downloads.");
                ShowOutput();
                Ui.Open(Actions.XcodeDownloadUrl);
                break;
            case StepKey.Sdk:
                if (s.XipPath != null && await RoomForAsync("The iOS SDK", InstallSpace.SdkBytes))
                    await RunStep(key, log => Actions.InstallSdkAsync(s.XipPath, log));
                break;
            case StepKey.SignIn:
                Execute?.Invoke("sign-in");
                break;
            case StepKey.Device:
                Execute?.Invoke("pair");
                break;
            case StepKey.FirstApp:
                Execute?.Invoke(Workspace.Current.IsProject ? "run" : "new-project");
                break;
        }
    }

    private async void StepSecondary_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not StepKey key) return;
        switch (key)
        {
            case StepKey.Toolchain:
                await RunStep(key, log => Actions.InstallToolchainAsync(log));
                break;
            case StepKey.Device:
                Execute?.Invoke("view:device");
                break;
            case StepKey.FirstApp:
                Execute?.Invoke("new-project");
                break;
            case StepKey.Xip:
                if (await Ui.PickFileAsync(".xip") is { } path)
                {
                    State.Settings.XipPath = path;
                    State.Settings.Save();
                    await State.RefreshNowAsync();
                }
                break;
        }
    }


}

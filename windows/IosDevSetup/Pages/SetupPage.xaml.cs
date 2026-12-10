using System.Collections.ObjectModel;
using IosDevSetup.Models;
using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace IosDevSetup.Pages;

public sealed partial class SetupPage : Page
{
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
        OutputExpander.IsExpanded = true;
    }

    private async Task RunStep(StepKey key, Func<Action<string>, Task> work)
    {
        var step = Step(key);
        step.IsBusy = true;
        ShowOutput();
        try { await work(OutputConsole.Writer); }
        catch (Exception ex) { OutputConsole.Append("Error: " + ex.Message); }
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
                Actions.InstallWsl(OutputConsole.Writer);
                ShowOutput();
                break;
            case StepKey.Toolchain:
                await RunStep(key, log => Actions.InstallToolchainAsync(log));
                break;
            case StepKey.AppleService when !s.AppleServiceInstalled:
                Actions.GetAppleDevices(OutputConsole.Writer);
                ShowOutput();
                break;
            case StepKey.AppleService:
                await RunStep(key, log => Actions.StartAppleServiceAsync(log));
                break;
            case StepKey.Xip:
                OutputConsole.Append("Opening Apple's download page. Download the newest Xcode .xip into Downloads.");
                ShowOutput();
                Ui.Open(Actions.XcodeDownloadUrl);
                break;
            case StepKey.Sdk:
                if (s.XipPath != null) await RunStep(key, log => Actions.InstallSdkAsync(s.XipPath, log));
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

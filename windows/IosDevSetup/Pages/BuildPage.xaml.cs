using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace IosDevSetup.Pages;

public sealed partial class BuildPage : Page
{
    private static AppState State => AppState.Current;
    private static AppSettings Settings => State.Settings;
    private CancellationTokenSource? _cts;

    public BuildPage()
    {
        InitializeComponent();
        ProjectBox.Text = Settings.ProjectPath;
        ConfigBox.SelectedIndex = Settings.Configuration == "release" ? 1 : 0;
        State.StatusChanged += (_, _) => Update();
        Update();
    }

    private bool Running => _cts != null;

    private void Update()
    {
        var s = State.Status;
        if (s == null) return;
        if (BundleBox.FocusState == FocusState.Unfocused && !SaveBundleButton.IsEnabled)
            BundleBox.Text = s.BundleId ?? "";
        ProjectInfo.Text = !s.ProjectValid ? "No Package.swift in this folder."
            : $"Product: {s.ProductName ?? "?"}";

        var canBuild = s.ProjectValid && s.SdkInstalled && !Running;
        RunButton.IsEnabled = canBuild;
        BuildButton.IsEnabled = canBuild;
        IpaButton.IsEnabled = canBuild;
        StopButton.IsEnabled = Running;
        BusyRing.IsActive = Running;

        if (Running) return;
        var missing = new List<string>();
        if (!s.ProjectValid) missing.Add("an xtool project");
        if (!s.SdkInstalled) missing.Add("the iOS SDK");
        if (!s.SignedIn) missing.Add("Apple ID sign-in (asked when you run)");
        if (!s.DeviceReady) missing.Add("a connected, trusted device (to install; see the bar above)");
        if (s.DeveloperMode == false) missing.Add("Developer Mode on the device (Settings > Privacy & Security), to open the app");
        if (s.BundleId?.StartsWith("com.example.", StringComparison.OrdinalIgnoreCase) == true) missing.Add("your own bundle ID (above)");
        if (missing.Count > 0 && !ResultBar.IsOpen)
            ShowResult(InfoBarSeverity.Warning, "Not ready yet", "Missing: " + string.Join("; ", missing) + ".", sticky: false);
        else if (missing.Count == 0 && ResultBar.Tag as string == "auto")
            ResultBar.IsOpen = false;
    }

    private void ShowResult(InfoBarSeverity severity, string title, string message, bool sticky = true)
    {
        ResultBar.Severity = severity;
        ResultBar.Title = title;
        ResultBar.Message = message;
        ResultBar.Tag = sticky ? "result" : "auto";
        ResultBar.IsOpen = true;
    }

    // ------------------------------------------------------------------ project fields
    private async void ProjectBox_LostFocus(object sender, RoutedEventArgs e)
    {
        var path = ProjectBox.Text.Trim();
        if (path == Settings.ProjectPath) return;
        Settings.ProjectPath = path;
        Settings.Save();
        SaveBundleButton.IsEnabled = false;
        await State.RefreshNowAsync();
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (await Ui.PickFolderAsync() is not { } folder) return;
        ProjectBox.Text = folder;
        Settings.ProjectPath = folder;
        Settings.Save();
        SaveBundleButton.IsEnabled = false;
        await State.RefreshNowAsync();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (Directory.Exists(Settings.ProjectPath)) Ui.Open(Settings.ProjectPath);
    }

    private void BundleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var value = BundleBox.Text.Trim();
        SaveBundleButton.IsEnabled = value != (State.Status?.BundleId ?? "") && ProjectFiles.IsValidBundleId(value)
                                     && Directory.Exists(Settings.ProjectPath);
    }

    private async void SaveBundle_Click(object sender, RoutedEventArgs e)
    {
        var value = BundleBox.Text.Trim();
        try
        {
            ProjectFiles.WriteBundleId(Settings.ProjectPath, value);
            OutputConsole.Append($"Bundle ID set to {value} in xtool.yml.");
            ShowResult(InfoBarSeverity.Success, "Saved", $"Bundle ID: {value}");
        }
        catch (Exception ex)
        {
            ShowResult(InfoBarSeverity.Error, "Couldn't save xtool.yml", ex.Message);
        }
        SaveBundleButton.IsEnabled = false;
        await State.RefreshNowAsync();
    }

    private void ConfigBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ConfigBox.SelectedItem is ComboBoxItem { Tag: string tag } && tag != Settings.Configuration)
        {
            Settings.Configuration = tag;
            Settings.Save();
        }
    }

    // ------------------------------------------------------------------ commands
    /// <param name="launch">Open the app on the device once it is installed.</param>
    private async Task RunXtool(string title, string arguments, bool needsDevice, bool needsSignIn,
        string successMessage, bool launch = false, bool isRetry = false)
    {
        if (Running) return;
        if (needsSignIn && State.Status?.SignedIn != true && !isRetry)
        {
            OutputConsole.Append($"{title} needs an Apple ID sign-in.");
            if (!await Dialogs.SignInDialog.RunAsync(XamlRoot, OutputConsole.Writer))
            {
                ShowResult(InfoBarSeverity.Warning, "Not signed in", $"{title} needs an Apple ID sign-in to sign the app.");
                return;
            }
        }

        _cts = new CancellationTokenSource();
        ResultBar.IsOpen = false;
        Update();
        OutputConsole.Append("");
        OutputConsole.Append($"===== {title}  {DateTime.Now:HH:mm:ss} =====");
        var authProblem = false;
        string? errorLine = null;
        try
        {
            if (needsDevice && !await Actions.EnsureDeviceAsync(OutputConsole.Writer))
            {
                ShowResult(InfoBarSeverity.Error, "Device not ready", "See the output below and the device bar above.");
                return;
            }
            var started = DateTime.Now;
            // An app opened from here blocks its own reinstall: close it first, like Xcode does.
            if (launch) await Actions.StopAppAsync(Settings.ProjectPath, OutputConsole.Writer, _cts.Token);
            var code = await Actions.RunXtoolAsync(arguments, line =>
            {
                // "Please log in with `xtool auth`..." / "You were logged out. Please log in again with `xtool auth`."
                if (line.Contains("`xtool auth`", StringComparison.Ordinal)) authProblem = true;
                if (errorLine == null && line.StartsWith("Error: ", StringComparison.Ordinal)) errorLine = line;
                OutputConsole.Append(line);
            }, _cts.Token);
            var took = DateTime.Now - started;
            if (_cts.IsCancellationRequested)
                ShowResult(InfoBarSeverity.Informational, "Stopped", $"{title} was stopped.");
            else if (code == 0)
            {
                if (launch)
                {
                    var problem = await Actions.LaunchAppAsync(Settings.ProjectPath, OutputConsole.Writer, _cts.Token);
                    successMessage = problem == null
                        ? "The app is open on the device."
                        : $"The app is installed, but it couldn't be opened from here: {problem}. Tap its icon on the device.";
                }
                ShowResult(InfoBarSeverity.Success, $"{title}: done in {took.TotalSeconds:0} s", successMessage);
            }
            else if (authProblem)
                ShowResult(InfoBarSeverity.Error, "Apple ID sign-in needed", "xtool has no valid sign-in. Sign in, then run again.");
            else
                ShowResult(InfoBarSeverity.Error, $"{title} failed (exit code {code})",
                    errorLine != null ? XtoolLogin.Explain(errorLine) + " Full text in the output below." : "See the output below.");
        }
        catch (Exception ex)
        {
            ShowResult(InfoBarSeverity.Error, title + " failed", ex.Message);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            Update();
            _ = State.RefreshAsync();
        }

        // Sign-in missing or expired: sign in from here and run once more.
        if (authProblem && !isRetry && await Dialogs.SignInDialog.RunAsync(XamlRoot, OutputConsole.Writer))
            await RunXtool(title, arguments, needsDevice, needsSignIn, successMessage, launch, isRetry: true);
    }

    private string Config => Settings.Configuration == "release" ? "release" : "debug";

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        // Opening the app from here needs Developer Mode; without it, explain instead of trying.
        var developerModeOff = State.Status?.DeveloperMode == false;
        await RunXtool("Build and run", $"dev run -c {Config} --usb", needsDevice: true, needsSignIn: true,
            developerModeOff
                ? "The app is installed. To open it, turn on Developer Mode on the device (Settings > Privacy & Security), " +
                  "then trust your Apple ID in Settings > General > VPN & Device Management."
                : "The app is installed.",
            launch: !developerModeOff);
    }

    private async void Build_Click(object sender, RoutedEventArgs e)
    {
        await RunXtool("Build", $"dev build -c {Config}", needsDevice: false, needsSignIn: false,
            "Built. The app is in the project's xtool folder.");
    }

    private async void Ipa_Click(object sender, RoutedEventArgs e)
    {
        await RunXtool("Export .ipa", $"dev build -c {Config} --sign --ipa", needsDevice: false, needsSignIn: true,
            "Signed .ipa written to the project's xtool folder.");
        var folder = Path.Combine(Settings.ProjectPath, "xtool");
        if (ResultBar.Severity == InfoBarSeverity.Success && Directory.Exists(folder)) Ui.Open(folder);
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => _cts?.Cancel();
}

using System.Reflection;
using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace IosDevSetup.Pages;

public sealed partial class SettingsPage : Page
{
    /// <summary>Runs a window command ("run", "view:device"...): one home per command.</summary>
    public Action<string>? Execute { get; set; }

    private static AppState State => AppState.Current;
    private static AppSettings Settings => State.Settings;

    private static Action<string> Log => Output.To(Output.General);

    public SettingsPage()
    {
        InitializeComponent();
        DistroBox.Text = Settings.Distro;
        DataText.Text = AppSettings.DataDir;
        EditorArgsBox.Text = Settings.EditorArgs;
        LogOnRunSwitch.IsOn = Settings.LogOnRun;
        UpdateEditor();
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        AboutText.Text = $"iOS Dev Setup {version?.ToString(3)}. An IDE for iOS apps on Windows, without the text editor " +
                         "(your code editor does that): it builds, signs and installs with xtool in WSL, reaching the device " +
                         "through Apple Mobile Device Service on Windows. Not affiliated with Apple.";
        State.StatusChanged += (_, _) => Update();
        Update();
    }

    private void Update()
    {
        var s = State.Status;
        if (s == null) return;
        XipText.Text = s.XipPath != null
            ? $"{s.XipPath} ({Ui.FormatSize(s.XipBytes)})" + (string.IsNullOrEmpty(Settings.XipPath) ? " - found in Downloads" : " - chosen")
            : "None found. The newest Xcode*.xip in Downloads is used unless you choose one.";
        ToolsText.Text = s.ToolchainReady
            ? $"{s.Swift} · {s.Xtool} · libimobiledevice · pymobiledevice3 · SDK: {s.Sdk ?? "-"}"
            : "Not fully installed.";
    }

    private async void SaveDistro_Click(object sender, RoutedEventArgs e)
    {
        var value = DistroBox.Text.Trim();
        if (value.Length == 0) return;
        Settings.Distro = value;
        Settings.Save();
        Log($"WSL distribution set to {value}.");
        await State.RefreshNowAsync();
    }

    private async void ChooseXip_Click(object sender, RoutedEventArgs e)
    {
        if (await Ui.PickFileAsync(".xip") is not { } path) return;
        Settings.XipPath = path;
        Settings.Save();
        await State.RefreshNowAsync();
    }

    private async void ClearXip_Click(object sender, RoutedEventArgs e)
    {
        Settings.XipPath = null;
        Settings.Save();
        await State.RefreshNowAsync();
    }

    private void DownloadXcode_Click(object sender, RoutedEventArgs e) => Ui.Open(Actions.XcodeDownloadUrl);

    private async void UpdateTools_Click(object sender, RoutedEventArgs e)
    {
        UpdateToolsButton.IsEnabled = false;
        Output.Reveal?.Invoke(Output.General);
        try { await Actions.InstallToolchainAsync(Log); }
        finally
        {
            UpdateToolsButton.IsEnabled = true;
            await State.RefreshNowAsync();
        }
    }

    private void Terminal_Click(object sender, RoutedEventArgs e) => Actions.OpenTerminalIn(Settings.ProjectPath);

    private void OpenData_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppSettings.DataDir);
        Ui.Open(AppSettings.DataDir);
    }

    // ------------------------------------------------------------------ editor
    private void UpdateEditor()
    {
        var exe = EditorLauncher.FindEditor();
        EditorText.Text = !string.IsNullOrWhiteSpace(Settings.EditorPath)
            ? exe != null ? $"Files open in {Settings.EditorPath}." : $"{Settings.EditorPath} isn't there any more: files open in Notepad."
            : exe != null ? $"Files open in {EditorLauncher.EditorName()} ({exe}), at the line of an issue."
            : "Visual Studio Code wasn't found: files open in Notepad. Install VS Code or choose another program.";
    }

    private async void ChooseEditor_Click(object sender, RoutedEventArgs e)
    {
        if (await Ui.PickFileAsync(".exe") is not { } path) return;
        Settings.EditorPath = path;
        // VS Code's --goto means nothing to other programs: start them with just the file.
        if (Settings.EditorArgs == EditorLauncher.VsCodeArgs) Settings.EditorArgs = "";
        Settings.Save();
        EditorArgsBox.Text = Settings.EditorArgs;
        UpdateEditor();
    }

    private void ResetEditor_Click(object sender, RoutedEventArgs e)
    {
        Settings.EditorPath = "";
        Settings.EditorArgs = "";
        Settings.Save();
        EditorArgsBox.Text = "";
        UpdateEditor();
    }

    private void SaveEditorArgs_Click(object sender, RoutedEventArgs e)
    {
        Settings.EditorArgs = EditorArgsBox.Text.Trim();
        Settings.Save();
        Log(Settings.EditorArgs.Length == 0 ? "Editor arguments reset to the default." : $"Editor arguments: {Settings.EditorArgs}");
    }

    private void LogOnRun_Toggled(object sender, RoutedEventArgs e)
    {
        if (Settings.LogOnRun == LogOnRunSwitch.IsOn) return;
        Settings.LogOnRun = LogOnRunSwitch.IsOn;
        Settings.Save();
    }
}

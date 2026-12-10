using System.Reflection;
using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace IosDevSetup.Pages;

public sealed partial class SettingsPage : Page
{
    private static AppState State => AppState.Current;
    private static AppSettings Settings => State.Settings;

    /// <summary>This page's output console, for actions started elsewhere (the status header).</summary>
    public Action<string> Log => OutputConsole.Writer;

    public SettingsPage()
    {
        InitializeComponent();
        DistroBox.Text = Settings.Distro;
        DataText.Text = AppSettings.DataDir;
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        AboutText.Text = $"iOS Dev Setup {version?.ToString(3)}. Builds and installs iOS apps from Windows with xtool in WSL, " +
                         "reaching the device through Apple Mobile Device Service on Windows. Not affiliated with Apple.";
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
        OutputConsole.Append($"WSL distribution set to {value}.");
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
        try { await Actions.InstallToolchainAsync(OutputConsole.Writer); }
        finally
        {
            UpdateToolsButton.IsEnabled = true;
            await State.RefreshNowAsync();
        }
    }

    private void Terminal_Click(object sender, RoutedEventArgs e)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(Wsl.Exe) { UseShellExecute = false, CreateNoWindow = false };
        psi.ArgumentList.Add("-d");
        psi.ArgumentList.Add(Settings.Distro);
        if (Directory.Exists(Settings.ProjectPath))
        {
            psi.ArgumentList.Add("--cd");
            psi.ArgumentList.Add(Settings.ProjectPath);
        }
        System.Diagnostics.Process.Start(psi);
    }

    private void OpenData_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppSettings.DataDir);
        Ui.Open(AppSettings.DataDir);
    }
}

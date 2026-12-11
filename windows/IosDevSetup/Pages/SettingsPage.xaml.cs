using System.Reflection;
using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace IosDevSetup.Pages;

public sealed partial class SettingsPage : Page
{
    /// <summary>Runs a window command ("run", "view:device"...): one home per command.</summary>
    public Action<string>? Execute { get; set; }

    /// <summary>True when the built-in editor couldn't start (no WebView2 runtime).</summary>
    public Func<bool>? EditorRuntimeMissing { get; set; }

    private static AppState State => AppState.Current;
    private static AppSettings Settings => State.Settings;

    private static Action<string> Log => Output.To(Output.General);

    public SettingsPage()
    {
        InitializeComponent();
        DistroBox.Text = Settings.Distro;
        DataText.Text = ScreenshotMode.Text(AppSettings.DataDir);
        EditorArgsBox.Text = Settings.EditorArgs;
        LoadOptions();
        Loaded += (_, _) => LoadOptions();  // the Console panel also turns ConsoleOnRun on and off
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
        ToolsText.Text = s.ToolchainReady
            ? $"{s.Swift} · {s.Xtool} · libimobiledevice · pymobiledevice3 · {s.Sdk ?? "no iOS SDK"}. Install and update them in Environment."
            : "Not fully installed: Environment lists what's missing and installs it.";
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



    private void Environment_Click(object sender, RoutedEventArgs e) => Execute?.Invoke("view:environment");


    private void Terminal_Click(object sender, RoutedEventArgs e) => Actions.OpenTerminalIn(Settings.ProjectPath);

    private void OpenData_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppSettings.DataDir);
        Ui.Open(AppSettings.DataDir);
    }

    // ------------------------------------------------------------------ options
    private bool _loading;

    /// <summary>Raised when the theme or density changes: the window applies them.</summary>
    public event EventHandler? AppearanceChanged;

    private void LoadOptions()
    {
        _loading = true;
        LogOnRunSwitch.IsOn = Settings.LogOnRun;
        ConsoleOnRunSwitch.IsOn = Settings.ConsoleOnRun;
        BuildOnSaveSwitch.IsOn = Settings.BuildOnSave;
        NotificationsSwitch.IsOn = Settings.Notifications;
        AllowCliTouchSwitch.IsOn = Settings.AllowCliTouch;
        CompactSwitch.IsOn = Settings.Compact;
        EditorFontSizeBox.Value = Services.EditorProtocol.ClampFontSize(Settings.EditorFontSize);
        Select(ThemeBox, Settings.Theme);
        Select(VsCodeModeBox, Settings.VsCodeMode);
        UpdateVsCodeMode();
        Select(OpenFilesInBox, Settings.OpenFilesIn);
        UpdateOpenFilesIn();
        _loading = false;
    }

    private void OpenFilesIn_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (SelectedTag(OpenFilesInBox) is { } where) Save(s => s.OpenFilesIn = where);
        UpdateOpenFilesIn();
    }

    private void UpdateOpenFilesIn()
    {
        OpenFilesInText.Text = EditorRuntimeMissing?.Invoke() == true
            ? "The built-in editor needs the WebView2 runtime. Files open in your editor instead."
            : SelectedTag(OpenFilesInBox) == "builtin"
                ? "Files from the explorer, issues, tests and crashes open in the Code view. Files it can't show (over 2 MB, binary) open in the editor above."
                : "Files open in the editor above.";
    }

    private static void Select(ComboBox box, string tag) =>
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == tag) ?? box.Items[0];

    private static string? SelectedTag(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string;

    private void Save(Action<AppSettings> change)
    {
        if (_loading) return;
        change(Settings);
        Settings.Save();
    }

    private void ConsoleOnRun_Toggled(object sender, RoutedEventArgs e) => Save(s => s.ConsoleOnRun = ConsoleOnRunSwitch.IsOn);
    private void BuildOnSave_Toggled(object sender, RoutedEventArgs e) => Save(s => s.BuildOnSave = BuildOnSaveSwitch.IsOn);
    private void Notifications_Toggled(object sender, RoutedEventArgs e) => Save(s => s.Notifications = NotificationsSwitch.IsOn);
    private void AllowCliTouch_Toggled(object sender, RoutedEventArgs e) => Save(s => s.AllowCliTouch = AllowCliTouchSwitch.IsOn);

    private void Compact_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        Save(s => s.Compact = CompactSwitch.IsOn);
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    private void EditorFontSize_Changed(NumberBox sender, NumberBoxValueChangedEventArgs e)
    {
        if (_loading) return;
        if (double.IsNaN(e.NewValue))
        {
            sender.Value = Services.EditorProtocol.ClampFontSize(Settings.EditorFontSize);  // emptied: back to the size in use
            return;
        }
        Save(s => s.EditorFontSize = Services.EditorProtocol.ClampFontSize((int)Math.Round(e.NewValue)));
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Theme_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || SelectedTag(ThemeBox) is not { } theme) return;
        Save(s => s.Theme = theme);
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    private void VsCodeMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (SelectedTag(VsCodeModeBox) is { } mode) Save(s => s.VsCodeMode = mode);
        UpdateVsCodeMode();
    }

    private async void UpdateVsCodeMode()
    {
        var hasExtension = await EditorLauncher.HasWslExtensionAsync();
        VsCodeModeText.Text = SelectedTag(VsCodeModeBox) switch
        {
            "wsl" => "VS Code opens projects in WSL (Remote - WSL): the Swift extension builds and completes code with the Linux toolchain.",
            "windows" => "VS Code opens projects as Windows folders. Code completion needs a Swift toolchain on Windows.",
            _ => hasExtension
                ? "The WSL extension is installed: VS Code opens projects in WSL, where the Swift extension finds the toolchain."
                : "VS Code opens projects as Windows folders. Install the WSL extension (ms-vscode-remote.remote-wsl) to get code completion from the toolchain in WSL.",
        } + " Only when VS Code is the editor.";
    }

    // ------------------------------------------------------------------ editor
    private void UpdateEditor()
    {
        var exe = EditorLauncher.FindEditor();
        EditorText.Text = !string.IsNullOrWhiteSpace(Settings.EditorPath)
            ? exe != null ? $"Files open in {Settings.EditorPath}." : $"{Settings.EditorPath} isn't there any more: files open in Notepad."
            : exe != null ? $"Files open in {EditorLauncher.EditorName()} ({exe}), at the line of an issue."
            : "Visual Studio Code wasn't found: files open in Notepad. Install VS Code or choose another program.";
        EditorText.Text = ScreenshotMode.Text(EditorText.Text);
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

using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace IosDevSetup.Pages;

/// <summary>The open project: start page when none is open, otherwise its overview, settings and
/// commands. Commands run through the window (<see cref="Execute"/>), like the toolbar's.</summary>
public sealed partial class ProjectPage : Page
{
    private static AppState State => AppState.Current;
    private static BuildService Build => BuildService.Current;
    private static Workspace Ws => Workspace.Current;

    /// <summary>Runs a window command by id ("run", "build", "ipa", "clean", "open-app", "close-app",
    /// "open-folder", "new-project", "editor", "reveal", "terminal").</summary>
    public Action<string>? Execute { get; set; }

    /// <summary>Opens a recent project.</summary>
    public Func<string, Task>? OpenRecent { get; set; }

    public ProjectPage()
    {
        InitializeComponent();
        State.StatusChanged += (_, _) => Update();
        Ws.Changed += (_, _) => { SaveBundleButton.IsEnabled = false; Update(); };
        Build.Changed += (_, _) => Update();
        Update();
    }

    private void Update()
    {
        var open = Ws.IsOpen;
        WelcomeView.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        ProjectView.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (!open) { UpdateWelcome(); return; }

        var s = State.Status;
        NameText.Text = Ws.Name;
        PathText.Text = Ws.Path;
        EditorText.Text = EditorLauncher.EditorName() is { } editor ? $"Open in {editor}" : "Open folder";

        if (BundleBox.FocusState == FocusState.Unfocused && !SaveBundleButton.IsEnabled)
            BundleBox.Text = s?.BundleId ?? ProjectFiles.ReadBundleId(Ws.Path) ?? "";
        ProductText.Text = !Ws.IsProject ? "No Package.swift in this folder: it isn't an xtool project."
            : s?.ProductName ?? "?";
        AppleIdText.Text = s?.SignedIn == true ? s.AuthField("Apple ID") ?? "Signed in" : "Not signed in: Run asks for it.";
        TeamText.Text = s?.AuthField("Team ID") ?? "-";

        var canBuild = Build.CanBuild;
        RunButton.IsEnabled = BuildButton.IsEnabled = IpaButton.IsEnabled = canBuild;
        CleanButton.IsEnabled = !Build.IsRunning && Ws.IsProject;
        var deviceOk = !Build.IsRunning && s is { DeviceReady: true, ProjectValid: true };
        OpenAppButton.IsEnabled = CloseAppButton.IsEnabled = deviceOk;
        AppStateText.Text = Build.AppOpenedAt is { } at ? $"Opened from here at {at:HH:mm}."
            : s?.DeviceReady == true ? "Open or close the installed app without building." : "No device connected.";

        // Last result, then what's missing.
        if (Build.IsRunning)
        {
            ResultBar.Severity = InfoBarSeverity.Informational;
            ResultBar.Title = Build.Command ?? "Working";
            ResultBar.Message = (Build.Step ?? "") + "... (Shift+F5 stops)";
            ResultBar.IsClosable = false;
            ResultBar.IsOpen = true;
        }
        else if (Build.ResultTitle != null)
        {
            ResultBar.Severity = Build.ResultKind switch
            {
                ResultKind.Success => InfoBarSeverity.Success,
                ResultKind.Warning => InfoBarSeverity.Warning,
                ResultKind.Error => InfoBarSeverity.Error,
                _ => InfoBarSeverity.Informational,
            };
            ResultBar.Title = Build.ResultTitle;
            ResultBar.Message = Build.ResultMessage;
            ResultBar.IsClosable = true;
            if (ResultBar.Tag as string != Build.ResultTitle + Build.StartedAt) ResultBar.IsOpen = true;
            ResultBar.Tag = Build.ResultTitle + Build.StartedAt;
        }
        else ResultBar.IsOpen = false;

        var missing = Build.Missing();
        ReadyBar.Message = "Missing: " + string.Join("; ", missing) + ".";
        ReadyBar.IsOpen = missing.Count > 0 && !Build.IsRunning;
    }

    private static AppSettings Settings => State.Settings;

    private void UpdateWelcome()
    {
        var missingFolder = Settings.ProjectPath.Length > 0;
        WelcomeHint.IsOpen = missingFolder;
        if (missingFolder)
        {
            WelcomeHint.Severity = InfoBarSeverity.Warning;
            WelcomeHint.Title = "Project folder not found";
            WelcomeHint.Message = Settings.ProjectPath;
        }

        RecentList.Children.Clear();
        foreach (var path in Ws.Recent)
        {
            var exists = Directory.Exists(path);
            var name = new TextBlock { Text = Path.GetFileName(path), Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] };
            var where = new TextBlock
            {
                Text = path,
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var button = new Button
            {
                Content = new StackPanel { Children = { name, where } },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 6, 10, 6),
                IsEnabled = exists,
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, "Open " + path);
            var target = path;
            button.Click += async (_, _) => { if (OpenRecent != null) await OpenRecent(target); };
            var forget = new MenuFlyoutItem { Text = "Remove from list" };
            forget.Click += (_, _) => Ws.ForgetRecent(target);
            button.ContextFlyout = new MenuFlyout { Items = { forget } };
            RecentList.Children.Add(button);
        }
        RecentSection.Visibility = RecentList.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------------ bundle ID
    private void BundleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var value = BundleBox.Text.Trim();
        SaveBundleButton.IsEnabled = value != (State.Status?.BundleId ?? "") && ProjectFiles.IsValidBundleId(value) && Ws.IsOpen;
    }

    private async void SaveBundle_Click(object sender, RoutedEventArgs e)
    {
        var value = BundleBox.Text.Trim();
        try
        {
            ProjectFiles.WriteBundleId(Ws.Path, value);
            Output.To(Output.Build)($"Bundle ID set to {value} in xtool.yml.");
        }
        catch (Exception ex)
        {
            await Ui.MessageAsync(XamlRoot, "Couldn't save xtool.yml", ex.Message);
        }
        SaveBundleButton.IsEnabled = false;
        await State.RefreshNowAsync();
    }

    // ------------------------------------------------------------------ commands
    private void Run_Click(object sender, RoutedEventArgs e) => Execute?.Invoke("run");
    private void Build_Click(object sender, RoutedEventArgs e) => Execute?.Invoke("build");
    private void Ipa_Click(object sender, RoutedEventArgs e) => Execute?.Invoke("ipa");
    private void Clean_Click(object sender, RoutedEventArgs e) => Execute?.Invoke("clean");
    private void OpenApp_Click(object sender, RoutedEventArgs e) => Execute?.Invoke("open-app");
    private void CloseApp_Click(object sender, RoutedEventArgs e) => Execute?.Invoke("close-app");
    private void New_Click(object sender, RoutedEventArgs e) => Execute?.Invoke("new-project");
    private void Open_Click(object sender, RoutedEventArgs e) => Execute?.Invoke("open-folder");
    private void Editor_Click(object sender, RoutedEventArgs e) => Execute?.Invoke("editor");
    private void Reveal_Click(object sender, RoutedEventArgs e) => Execute?.Invoke("reveal");
    private void Terminal_Click(object sender, RoutedEventArgs e) => Execute?.Invoke("terminal");
}

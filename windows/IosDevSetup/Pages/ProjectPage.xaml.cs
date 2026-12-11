using IosDevSetup.Models;
using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IosDevSetup.Pages;

/// <summary>
/// The open project: start page when none is open, otherwise its overview and settings in tabs
/// (xtool.yml, Info.plist, entitlements, Package.swift, run options). Commands run through the window
/// (<see cref="Execute"/>): Run and Build live in the toolbar, not here.
/// </summary>
public sealed partial class ProjectPage : Page
{
    private static AppState State => AppState.Current;
    private static BuildService Build => BuildService.Current;
    private static Workspace Ws => Workspace.Current;
    private static AppSettings Settings => State.Settings;

    private ProjectConfig? _config;
    private bool _loading;
    private bool _dirty;
    private readonly Dictionary<string, TextBox> _usageBoxes = [];
    private readonly Dictionary<string, CheckBox> _orientationBoxes = [];
    private readonly Dictionary<string, Control> _entitlementControls = [];

    /// <summary>Runs a window command by id ("open-folder", "new-project", "editor", "reveal", "terminal"...).</summary>
    public Action<string>? Execute { get; set; }

    /// <summary>Opens a recent project.</summary>
    public Func<string, Task>? OpenRecent { get; set; }

    public ProjectPage()
    {
        InitializeComponent();
        State.StatusChanged += (_, _) => Update();
        Ws.Changed += (_, _) => { _config = null; _dirty = false; Update(); };
        Build.Changed += (_, _) => Update();
        foreach (var usage in InfoPlistKeys.UsageDescriptions) AddUsageBox.Items.Add(new ComboBoxItem { Content = usage.Name, Tag = usage.Key });
        Update();
    }

    /// <summary>Shows a tab: overview, general, info, signing, packages, run.</summary>
    public void ShowTab(string tag)
    {
        foreach (var item in Tabs.Items)
            if (item.Tag as string == tag) Tabs.SelectedItem = item;
    }

    private string CurrentTab => Tabs.SelectedItem?.Tag as string ?? "overview";

    private void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        var tab = CurrentTab;
        OverviewPanel.Visibility = tab == "overview" ? Visibility.Visible : Visibility.Collapsed;
        GeneralPanel.Visibility = tab == "general" ? Visibility.Visible : Visibility.Collapsed;
        InfoPanel.Visibility = tab == "info" ? Visibility.Visible : Visibility.Collapsed;
        SigningPanel.Visibility = tab == "signing" ? Visibility.Visible : Visibility.Collapsed;
        PackagesPanel.Visibility = tab == "packages" ? Visibility.Visible : Visibility.Collapsed;
        RunPanel.Visibility = tab == "run" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Update()
    {
        var open = Ws.IsOpen;
        WelcomeView.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        ProjectView.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (!open) { UpdateWelcome(); return; }

        NameText.Text = Ws.Name;
        PathText.Text = ScreenshotMode.Text(Ws.Path);
        EditorText.Text = EditorLauncher.EditorName() is { } editor ? $"Open in {editor}" : "Open folder";
        if (_config == null && Ws.IsProject) LoadConfig();
        UpdateOverview();
        if (!_dirty) UpdateAccount();
    }

    // ------------------------------------------------------------------ overview
    private void UpdateOverview()
    {
        var s = State.Status;
        var needs = Ws.IsProject ? Build.Blockers().Concat(Build.RunNeeds()).ToList()
            : ["Package.swift and xtool.yml: this folder isn't an xtool project (File > New project makes one)"];
        ReadyBar.Message = string.Join("; ", needs) + ".";
        ReadyBar.IsOpen = needs.Count > 0 && !Build.IsRunning;

        var bundle = _config?.Xtool.BundleId ?? s?.BundleId;
        BundleBar.IsOpen = BuildService.IsPlaceholderBundleId(bundle);
        ProductText.Text = s?.ProductName ?? _config?.Manifest?.Libraries.FirstOrDefault() ?? "?";
        BundleText.Text = bundle ?? "-";
        var info = _config?.Info;
        VersionText.Text = info == null ? $"{InfoPlistKeys.XtoolDefaultShortVersion} ({InfoPlistKeys.XtoolDefaultBuildVersion}), xtool's default"
            : $"{InfoPlistKeys.GetShortVersion(info) ?? InfoPlistKeys.XtoolDefaultShortVersion} ({InfoPlistKeys.GetBuildVersion(info) ?? InfoPlistKeys.XtoolDefaultBuildVersion})";
        MinIosText.Text = _config?.Manifest?.IosDeploymentTarget ?? $"{PackageManifest.XtoolDefaultIosDeploymentTarget} (xtool's default)";
        var extensions = _config?.Xtool.Extensions ?? [];
        ExtensionsText.Text = extensions.Count == 0 ? "None" : string.Join(", ", extensions.Select(e => e.Product ?? "?"));
        SignedText.Text = s?.SignedIn == true
            ? $"{s.AuthField("Apple ID") ?? "Apple ID"}{(s.AuthField("Team ID") is { } team ? $", team {team}" : "")}"
            : "Not signed in: Run asks for it.";
        AppStateText.Text = Build.AppOpenedAt is { } at && Build.AppOpenedFor == Ws.Path ? $"Opened from here at {at:HH:mm}."
            : s?.DeviceReady == true ? "Connected. Run installs and opens the app." : "No device connected.";

        if (Build.IsRunning)
        {
            LastTitle.Text = (Build.Command ?? "Working") + "...";
            LastMessage.Text = Build.Step ?? "";
        }
        else if (Build.ResultTitle != null)
        {
            LastTitle.Text = Build.ResultTitle + (Build.StartedAt is { } started ? $"  ·  {started:HH:mm}" : "");
            LastMessage.Text = Build.ResultMessage ?? "";
        }
        Timeline.Children.Clear();
        foreach (var (stage, time) in Build.Timings)
        {
            Timeline.Children.Add(new Border
            {
                Padding = new Thickness(8, 2, 8, 2),
                CornerRadius = new CornerRadius(4),
                Background = (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"],
                Child = new TextBlock { Text = $"{stage} {Seconds(time)}", Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"] },
            });
        }
    }

    private static string Seconds(TimeSpan t) => t.TotalSeconds < 10 ? $"{t.TotalSeconds:0.0} s" : $"{t.TotalSeconds:0} s";

    private void ChangeBundle_Click(object sender, RoutedEventArgs e)
    {
        ShowTab("general");
        BundleBox.Focus(FocusState.Programmatic);
        BundleBox.SelectAll();
    }

    // ------------------------------------------------------------------ settings tabs
    private void LoadConfig()
    {
        _config = ProjectConfig.Load(Ws.Path);
        _loading = true;
        var c = _config;
        var info = c.Info;
        BundleBox.Text = c.Xtool.BundleId ?? "";
        DisplayNameBox.Text = info != null ? InfoPlistKeys.GetDisplayName(info) ?? "" : "";
        VersionBox.Text = info != null ? InfoPlistKeys.GetShortVersion(info) ?? "" : "";
        BuildBox.Text = info != null ? InfoPlistKeys.GetBuildVersion(info) ?? "" : "";
        var minIos = c.Manifest?.IosDeploymentTarget ?? "";
        if (MinIosBox.Items.Contains(minIos)) MinIosBox.SelectedItem = minIos;
        else { MinIosBox.SelectedItem = null; MinIosBox.Text = minIos; }
        IconBox.Text = c.Xtool.IconPath ?? "";
        SchemesBox.Text = info != null ? string.Join(", ", InfoPlistKeys.GetUrlSchemes(info)) : "";
        InfoFileText.Text = c.Xtool.InfoPath is { Length: > 0 } infoPath
            ? $"Saved in {infoPath} (xtool merges it into the Info.plist it writes)."
            : $"Saving creates {ProjectConfig.DefaultInfoFile} and names it in xtool.yml (infoPath).";

        BuildOrientations(PhoneOrientations, false, info);
        BuildOrientations(PadOrientations, true, info);
        UsageList.Children.Clear();
        _usageBoxes.Clear();
        if (info != null)
            foreach (var (key, text) in InfoPlistKeys.FindUsageDescriptions(info)) AddUsageRow(key, text);
        BuildEntitlements();
        BuildPackages();
        UpdateAccount();

        var prefs = Settings.For(Ws.Path);
        ArgsBox.Text = prefs.LaunchArguments;
        EnvBox.Text = prefs.LaunchEnvironment;
        ManagedConfigBox.Text = prefs.ManagedConfigPath;
        ManagedConfigSwitch.IsOn = prefs.ManagedConfigOn;
        UpdateManagedConfigStatus();
        PreBuildBox.Text = prefs.PreBuild;
        PostBuildBox.Text = prefs.PostBuild;
        SetDirty(false);
        ShowProblems();
        // A text box raises TextChanged after its Text is set, not as it is: loading ends once those have run.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _loading = false;
            SetDirty(false);
        });
    }

    private void ShowProblems()
    {
        if (_config == null) return;
        var problems = _config.Problems.Concat(_config.Xtool.Problems()).ToList();
        var fieldProblems = 0;
        if (BundleBox.Text.Trim() is { Length: > 0 } b && !ProjectFiles.IsValidBundleId(b)) { problems.Add("The bundle ID has characters iOS doesn't allow."); fieldProblems++; }
        if (BuildBox.Text.Trim() is { Length: > 0 } v && !InfoPlistKeys.IsValidBundleVersion(v)) { problems.Add("Build is numbers separated by dots (1, 1.2, 1.2.3)."); fieldProblems++; }
        GeneralProblems.Text = string.Join("\n", problems);
        SaveButton.IsEnabled = fieldProblems == 0;
    }

    private void BuildOrientations(StackPanel panel, bool iPad, Plist? info)
    {
        while (panel.Children.Count > 1) panel.Children.RemoveAt(1);
        var current = (info != null ? InfoPlistKeys.GetOrientations(info, iPad) : null) ?? InfoPlistKeys.XtoolDefaultOrientations(iPad);
        foreach (var o in InfoPlistKeys.AllOrientations)
        {
            var box = new CheckBox
            {
                Content = o switch
                {
                    InfoPlistKeys.Portrait => "Portrait",
                    InfoPlistKeys.PortraitUpsideDown => "Upside down",
                    InfoPlistKeys.LandscapeLeft => "Landscape left",
                    _ => "Landscape right",
                },
                IsChecked = current.Contains(o),
            };
            box.Click += (_, _) => SetDirty(true);
            _orientationBoxes[(iPad ? "pad:" : "phone:") + o] = box;
            panel.Children.Add(box);
        }
    }

    private void AddUsageRow(UsageDescriptionKey key, string text)
    {
        if (_usageBoxes.TryGetValue(key.Key, out var existing)) { existing.Focus(FocusState.Programmatic); return; }
        var box = new TextBox { Header = key.Name, Text = text, PlaceholderText = "Why the app needs it (shown to the user)", TextWrapping = TextWrapping.Wrap };
        box.TextChanged += Field_Changed;
        var remove = new Button
        {
            Content = new FontIcon { Glyph = "", FontSize = 12 },
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, "Remove " + key.Name);
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(remove, 1);
        row.Children.Add(box);
        row.Children.Add(remove);
        remove.Click += (_, _) => { UsageList.Children.Remove(row); _usageBoxes.Remove(key.Key); SetDirty(true); };
        _usageBoxes[key.Key] = box;
        UsageList.Children.Add(row);
    }

    private void AddUsage_Click(object sender, RoutedEventArgs e)
    {
        if (AddUsageBox.SelectedItem is not ComboBoxItem { Tag: string key }) return;
        var usage = InfoPlistKeys.UsageDescriptions.First(u => u.Key == key);
        AddUsageRow(usage, "");
        _usageBoxes[key].Focus(FocusState.Programmatic);
        SetDirty(true);
    }

    private void BuildEntitlements()
    {
        EntitlementsList.Children.Clear();
        _entitlementControls.Clear();
        var ent = _config?.Entitlements;
        foreach (var key in EntitlementKeys.Common)
        {
            Control control;
            if (key.Kind == PlistKind.Boolean)
            {
                var box = new CheckBox { Content = key.Name, IsChecked = ent?.Root.GetBool(key.Key) == true };
                box.Click += (_, _) => SetDirty(true);
                control = box;
            }
            else
            {
                var text = key.Kind == PlistKind.Array ? string.Join(", ", ent?.Root.GetStringArray(key.Key) ?? []) : ent?.Root.GetString(key.Key) ?? "";
                var box = new TextBox { Header = key.Name, Text = text, PlaceholderText = key.Kind == PlistKind.Array ? "Values separated by commas" : "" };
                box.TextChanged += Field_Changed;
                control = box;
            }
            ToolTipService.SetToolTip(control, key.Key);
            _entitlementControls[key.Key] = control;
            var note = new TextBlock
            {
                Text = Capabilities.Note(key),
                TextWrapping = TextWrapping.Wrap,
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                Foreground = (Brush)Application.Current.Resources[
                    key.Support == CapabilitySupport.Any ? "TextFillColorSecondaryBrush" : "SystemFillColorCautionBrush"],
            };
            AutomationProperties.SetHelpText(control, note.Text);
            var item = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 0, 6) };
            item.Children.Add(control);
            item.Children.Add(note);
            EntitlementsList.Children.Add(item);
        }
        EntitlementsFileText.Text = (_config?.Xtool.EntitlementsPath is { Length: > 0 } path ? $"Saved in {path}. " : "")
            + "xtool registers them with Apple when it signs (Run, Export .ipa). Problems are listed in Issues before it builds.";
    }

    /// <summary>Whether the signing team is a free one; null until its profiles were seen on the device.</summary>
    private static bool? TeamIsFree(EnvStatus? s) =>
        s?.AuthField("Team ID") is { } team && State.Settings.TeamIsFree.TryGetValue(team, out var free) ? free : null;

    private void UpdateAccount()
    {
        var s = State.Status;
        AccountText.Text = s?.SignedIn == true ? s.AuthField("Apple ID") ?? "Signed in" : "Not signed in";
        var kind = TeamIsFree(s) switch
        {
            true => " (free account: paid capabilities are left out)",
            false => " (paid developer account)",
            null => "",
        };
        AccountDetail.Text = s?.SignedIn == true
            ? $"Team {s.AuthField("Team ID") ?? "?"}{kind}. Change it with the account menu (top right)."
            : "Run asks for your Apple ID; the account menu (top right) signs in too.";
    }

    private void BuildPackages()
    {
        PackagesList.Items.Clear();
        var deps = _config?.Manifest?.Dependencies ?? [];
        foreach (var dep in deps)
        {
            var pin = _config?.Resolved?.Find(dep.Identity);
            var version = pin?.Version ?? pin?.Branch ?? (pin?.Revision is { } rev ? rev[..Math.Min(8, rev.Length)] : null);
            PackagesList.Items.Add(new StackPanel
            {
                Padding = new Thickness(0, 4, 0, 4),
                Children =
                {
                    new TextBlock { Text = dep.Name ?? dep.Identity, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] },
                    new TextBlock
                    {
                        Text = $"{dep.Location}  ·  wants {dep.Requirement}" + (version != null ? $"  ·  resolved {version}" : "  ·  not resolved yet"),
                        Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
                        Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    },
                },
            });
        }
        PackagesEmpty.Visibility = deps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        PackagesList.Visibility = deps.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void Resolve_Click(object sender, RoutedEventArgs e) => await PackageCommandAsync("resolve");

    private async void Update_Click(object sender, RoutedEventArgs e) => await PackageCommandAsync("update");

    private async Task PackageCommandAsync(string verb)
    {
        if (!Ws.IsOpen) return;
        Execute?.Invoke("show-output");
        var log = Output.To(Output.Build);
        log($"> swift package {verb}");
        var code = await Wsl.RunAsync(Settings.Distro, $"export NO_COLOR=1 TERM=dumb; exec swift package {verb}", log, Ws.Path);
        log(code == 0 ? "Done." : $"swift package {verb} failed (exit code {code}).");
        _config?.Reload();
        BuildPackages();
    }

    private void EditManifest_Click(object sender, RoutedEventArgs e)
    {
        if (Ws.IsOpen) EditorLauncher.OpenFile(Path.Combine(Ws.Path, "Package.swift"));
    }

    private async void BrowseIcon_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        picker.FileTypeFilter.Add(".png");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.WindowHandle);
        if (await picker.PickSingleFileAsync() is not { } file) return;
        var relative = Path.GetRelativePath(Ws.Path, file.Path);
        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
        {
            await Ui.MessageAsync(XamlRoot, "Choose a file in the project", "xtool reads the icon from the project folder: copy it there first.");
            return;
        }
        IconBox.Text = relative.Replace('\\', '/');
    }

    // ------------------------------------------------------------------ managed app configuration
    private async void ChooseManagedConfig_Click(object sender, RoutedEventArgs e)
    {
        if (!Ws.IsOpen || await Ui.PickFileAsync(".plist") is not { } file) return;
        ManagedConfigBox.Text = ManagedConfig.StoredPath(Ws.Path, file);
    }

    private void ManagedConfig_Changed(object sender, object e)
    {
        Field_Changed(sender, e);
        UpdateManagedConfigStatus();
    }

    /// <summary>Says what the file gives the app (its top keys) or why it can't be passed, as Run would read it now.</summary>
    private void UpdateManagedConfigStatus()
    {
        var stored = ManagedConfigBox.Text.Trim();
        string? problem = null;
        string status;
        if (!Ws.IsOpen || stored.Length == 0)
            status = "No file: the app gets no managed configuration from here.";
        else
        {
            var path = stored;
            status = "";
            try
            {
                path = ManagedConfig.ResolvePath(Ws.Path, stored);
                var xml = File.ReadAllText(path);
                ManagedConfig.Argument(xml);   // what Run checks: a plist with a dictionary at the top, not too long
                var keys = ManagedConfig.TopKeys(xml);
                var listed = keys.Count == 1 ? "1 key" : $"{keys.Count} keys";
                if (keys.Count > 0) listed += ": " + string.Join(", ", keys);
                status = ManagedConfigSwitch.IsOn
                    ? $"Passed when the app is opened from here ({listed})."
                    : $"Not passed while switched off ({listed}).";
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                problem = $"{path} doesn't exist.";
            }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException
                                           or ArgumentException or NotSupportedException)
            {
                problem = ex.Message;
            }
        }
        // Switched off, Run doesn't read the file: a problem with it is information, not an error.
        if (problem != null && !ManagedConfigSwitch.IsOn)
        {
            status = "Not passed while switched off. The file can't be used: " + ScreenshotMode.Text(problem);
            problem = null;
        }
        ManagedConfigStatus.Text = status;
        ManagedConfigStatus.Visibility = problem == null ? Visibility.Visible : Visibility.Collapsed;
        ManagedConfigError.Text = ScreenshotMode.Text(problem ?? "");
        ManagedConfigError.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void MinIos_Changed(object sender, SelectionChangedEventArgs e) => Field_Changed(sender, e);

    private void MinIos_Submitted(ComboBox sender, ComboBoxTextSubmittedEventArgs args) => Field_Changed(sender, args);

    private void Field_Changed(object sender, object e)
    {
        if (_loading) return;
        SetDirty(true);
        ShowProblems();
    }

    private void SetDirty(bool dirty)
    {
        _dirty = dirty && !_loading;
        SaveBar.Visibility = _dirty ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Revert_Click(object sender, RoutedEventArgs e) => LoadConfig();

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_config == null) return;
        var c = _config;
        try
        {
            // xtool.yml
            if (BundleBox.Text.Trim() is { Length: > 0 } bundle) c.Xtool.BundleId = bundle;
            c.Xtool.IconPath = Empty(IconBox.Text);
            // Package.swift
            if (Empty(MinIosBox.Text ?? "") is { } minIos) c.NewIosTarget = minIos;

            // Info.plist: only when something differs from xtool's defaults (it writes those itself).
            var phone = Orientations("phone:");
            var pad = Orientations("pad:");
            var schemes = SchemesBox.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var needInfo = c.Info != null || Empty(DisplayNameBox.Text) != null || Empty(VersionBox.Text) != null
                           || Empty(BuildBox.Text) != null || _usageBoxes.Values.Any(b => Empty(b.Text) != null) || schemes.Length > 0
                           || !phone.SequenceEqual(InfoPlistKeys.XtoolDefaultOrientations(false))
                           || !pad.SequenceEqual(InfoPlistKeys.XtoolDefaultOrientations(true));
            if (needInfo)
            {
                var info = c.EnsureInfo();
                InfoPlistKeys.SetDisplayName(info, Empty(DisplayNameBox.Text));
                InfoPlistKeys.SetShortVersion(info, Empty(VersionBox.Text));
                InfoPlistKeys.SetBuildVersion(info, Empty(BuildBox.Text));
                InfoPlistKeys.SetOrientations(info, false, phone);
                InfoPlistKeys.SetOrientations(info, true, pad);
                foreach (var usage in InfoPlistKeys.UsageDescriptions)
                    InfoPlistKeys.SetUsageDescription(info, usage.Key, _usageBoxes.TryGetValue(usage.Key, out var box) ? Empty(box.Text) : null);
                if (schemes.Length > 0 || InfoPlistKeys.GetUrlSchemes(info).Count > 0)
                    InfoPlistKeys.SetUrlTypes(info, schemes.Length == 0 ? [] : [new UrlType(c.Xtool.BundleId, schemes)]);
            }

            // Entitlements: only when one is set.
            var anyEntitlement = _entitlementControls.Values.Any(v => v is CheckBox { IsChecked: true } || (v is TextBox t && Empty(t.Text) != null));
            if (c.Entitlements != null || anyEntitlement)
            {
                var ent = c.EnsureEntitlements();
                foreach (var key in EntitlementKeys.Common)
                {
                    switch (_entitlementControls[key.Key])
                    {
                        case CheckBox box when box.IsChecked == true: ent.Root.SetBool(key.Key, true); break;
                        case CheckBox: ent.Root.Remove(key.Key); break;
                        case TextBox t when Empty(t.Text) == null: ent.Root.Remove(key.Key); break;
                        case TextBox t when key.Kind == PlistKind.Array:
                            ent.Root.SetStringArray(key.Key, t.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                            break;
                        case TextBox t: ent.Root.SetString(key.Key, t.Text.Trim()); break;
                    }
                }
            }

            var written = c.Save();

            var prefs = Settings.For(Ws.Path);
            prefs.LaunchArguments = ArgsBox.Text.Trim();
            prefs.LaunchEnvironment = EnvBox.Text.Trim();
            prefs.ManagedConfigPath = ManagedConfigBox.Text.Trim();
            prefs.ManagedConfigOn = ManagedConfigSwitch.IsOn;
            prefs.PreBuild = PreBuildBox.Text.Trim();
            prefs.PostBuild = PostBuildBox.Text.Trim();
            Settings.Save();

            if (written.Count > 0) Output.To(Output.Build)($"Saved {string.Join(", ", written)}. The next build uses it.");
            LoadConfig();
            await State.RefreshNowAsync();
        }
        catch (ProjectFileChangedException ex)
        {
            if (await Ui.ConfirmAsync(XamlRoot, "Changed on disk",
                    ex.Message + " Reload shows the files as they are now; then make your changes again.", "Reload"))
            {
                LoadConfig();
                Update();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or FormatException)
        {
            await Ui.MessageAsync(XamlRoot, "Couldn't save", ex.Message);
        }
    }

    private List<string> Orientations(string prefix) =>
        InfoPlistKeys.AllOrientations.Where(o => _orientationBoxes.TryGetValue(prefix + o, out var b) && b.IsChecked == true).ToList();

    private static string? Empty(string text) => text.Trim() is { Length: > 0 } t ? t : null;

    // ------------------------------------------------------------------ start page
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
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var button = new Button
            {
                Content = new StackPanel { Children = { name, where } },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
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

    // ------------------------------------------------------------------ commands
    private void New_Click(object sender, RoutedEventArgs e) => Execute?.Invoke("new-project");
    private void Open_Click(object sender, RoutedEventArgs e) => Execute?.Invoke("open-folder");
    private void Editor_Click(object sender, RoutedEventArgs e) => Execute?.Invoke("editor");
    private void Reveal_Click(object sender, RoutedEventArgs e) => Execute?.Invoke("reveal");
    private void Terminal_Click(object sender, RoutedEventArgs e) => Execute?.Invoke("terminal");
}

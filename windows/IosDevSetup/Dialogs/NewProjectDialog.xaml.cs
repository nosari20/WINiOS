using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace IosDevSetup.Dialogs;

/// <summary>Asks for a new project's name, folder and bundle ID: in a new folder, or in the folder open
/// now when it is empty or a fresh clone ("In this folder"). Creating it is the caller's job.</summary>
public sealed partial class NewProjectDialog : ContentDialog
{
    private const string NewFolderIntro = "Creates a SwiftUI app with xtool (Package.swift, xtool.yml and two Swift files) and opens it.";
    private const string ThisFolderIntro = "Adds a SwiftUI app made by xtool (Package.swift, xtool.yml, Sources) to this folder. " +
        "Files already there stay: README and LICENSE are kept, .gitignore gets the lines it lacks.";

    private bool _bundleEdited;
    private string _prefix = "";
    private readonly string? _thisFolder;
    private string _parent = "";

    public string ProjectName => NameBox.Text.Trim();
    /// <summary>The parent folder (in a new folder), or the folder itself (<see cref="InThisFolder"/>).</summary>
    public string Location => LocationBox.Text.Trim();
    public string BundleId => BundleBox.Text.Trim();
    /// <summary>"app" (xtool's template) or "tests" (plus a Core library and its tests).</summary>
    public string TemplateId => (TemplateBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "app";
    public bool InitGit => GitBox.IsChecked == true;
    public bool SetUpVsCode => VsCodeBox.IsChecked == true;
    /// <summary>The project goes in <see cref="Location"/> itself (init) rather than in a new folder.</summary>
    public bool InThisFolder => ThisFolderOption.IsChecked == true;

    /// <param name="thisFolder">The folder "In this folder" uses (it qualifies), or null to disable that choice.</param>
    public NewProjectDialog(string? thisFolder = null, bool inThisFolder = false)
    {
        InitializeComponent();
        _thisFolder = thisFolder;
        var settings = AppState.Current.Settings;
        // Next to the current project, else in Documents.
        var current = settings.ProjectPath;
        LocationBox.Text = _parent = current.Length > 0 && Directory.GetParent(current) is { Exists: true } parent
            ? parent.FullName
            : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        // Reuse the current project's bundle ID prefix ("com.you" of "com.you.app").
        var bundle = AppState.Current.Status?.BundleId;
        if (bundle != null && !BuildService.IsPlaceholderBundleId(bundle) && bundle.Contains('.'))
            _prefix = bundle[..bundle.LastIndexOf('.')];
        ThisFolderOption.IsEnabled = thisFolder != null;
        if (thisFolder != null && inThisFolder) ThisFolderOption.IsChecked = true;
        Validate();
    }

    /// <summary>Shows the dialog; the dialog when the user chose Create with valid values, else null.</summary>
    public static async Task<NewProjectDialog?> AskAsync(XamlRoot root, string? thisFolder = null, bool inThisFolder = false)
    {
        var dialog = new NewProjectDialog(thisFolder, inThisFolder) { XamlRoot = root };
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? dialog : null;
    }

    private void Where_Changed(object sender, RoutedEventArgs e)
    {
        if (LocationBox == null) return;  // while the page loads
        var here = InThisFolder && _thisFolder != null;
        if (here)
        {
            _parent = LocationBox.Text;
            LocationBox.Text = _thisFolder!;
            if (ProjectName.Length == 0) NameBox.Text = ProjectInit.NameFromFolder(Path.GetFileName(_thisFolder!)) ?? "";
            // Already a repository: nothing to create, and its .gitignore gets the build folders anyway.
            if (Path.Exists(Path.Combine(_thisFolder!, ".git"))) GitBox.IsChecked = false;
            GitBox.IsEnabled = !Path.Exists(Path.Combine(_thisFolder!, ".git"));
        }
        else
        {
            LocationBox.Text = _parent;
            GitBox.IsEnabled = true;
        }
        LocationBox.IsEnabled = BrowseButton.IsEnabled = !here;
        LocationBox.Header = here ? "Folder" : "Location";
        IntroText.Text = here ? ThisFolderIntro : NewFolderIntro;
        Validate();
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        // The picker is a separate window, so it opens over the dialog.
        var folder = await Ui.PickFolderAsync();
        if (folder != null) LocationBox.Text = folder;
    }

    private void Field_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_bundleEdited && _prefix.Length > 0 && ReferenceEquals(sender, NameBox))
            BundleBox.Text = ProjectName.Length > 0 ? $"{_prefix}.{ProjectName.ToLowerInvariant()}" : "";
        Validate();
    }

    private void Bundle_Changed(object sender, TextChangedEventArgs e)
    {
        if (BundleBox.FocusState != FocusState.Unfocused) _bundleEdited = true;
        Validate();
    }

    private void Validate()
    {
        string? problem = null;
        if (ProjectName.Length > 0 && ProjectInit.NameError(ProjectName) is { } badName)
            problem = badName;
        else if (Location.Length > 0 && !Directory.Exists(Location))
            problem = "That location doesn't exist.";
        else if (!InThisFolder && ProjectName.Length > 0 && Location.Length > 0 && Path.Exists(Path.Combine(Location, ProjectName)))
            problem = $"{Path.Combine(Location, ProjectName)} already exists.";
        else if (BundleId.Length > 0 && ProjectInit.BundleIdError(BundleId) is { } badBundle)
            problem = badBundle;
        ProblemText.Text = problem ?? "";
        IsPrimaryButtonEnabled = problem == null && ProjectName.Length > 0 && Location.Length > 0 && BundleId.Length > 0;
    }
}

using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace IosDevSetup.Dialogs;

/// <summary>Asks for a new project's name, folder and bundle ID. Creating it is the caller's job.</summary>
public sealed partial class NewProjectDialog : ContentDialog
{
    private bool _bundleEdited;
    private string _prefix = "";

    public string ProjectName => NameBox.Text.Trim();
    public string Location => LocationBox.Text.Trim();
    public string BundleId => BundleBox.Text.Trim();
    /// <summary>"app" (xtool's template) or "tests" (plus a Core library and its tests).</summary>
    public string TemplateId => (TemplateBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "app";
    public bool InitGit => GitBox.IsChecked == true;
    public bool SetUpVsCode => VsCodeBox.IsChecked == true;

    public NewProjectDialog()
    {
        InitializeComponent();
        var settings = AppState.Current.Settings;
        // Next to the current project, else in Documents.
        var current = settings.ProjectPath;
        LocationBox.Text = current.Length > 0 && Directory.GetParent(current) is { Exists: true } parent
            ? parent.FullName
            : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        // Reuse the current project's bundle ID prefix ("com.you" of "com.you.app").
        var bundle = AppState.Current.Status?.BundleId;
        if (bundle != null && !bundle.StartsWith("com.example.", StringComparison.OrdinalIgnoreCase) && bundle.Contains('.'))
            _prefix = bundle[..bundle.LastIndexOf('.')];
        Validate();
    }

    /// <summary>Shows the dialog; true when the user chose Create with valid values.</summary>
    public static async Task<NewProjectDialog?> AskAsync(XamlRoot root)
    {
        var dialog = new NewProjectDialog { XamlRoot = root };
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? dialog : null;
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
        if (ProjectName.Length > 0 && !Actions.IsValidProjectName(ProjectName))
            problem = "The name must start with a letter and use only letters, digits and _ (it becomes the Swift module).";
        else if (Location.Length > 0 && !Directory.Exists(Location))
            problem = "That location doesn't exist.";
        else if (ProjectName.Length > 0 && Location.Length > 0 && Directory.Exists(Path.Combine(Location, ProjectName)))
            problem = $"{Path.Combine(Location, ProjectName)} already exists.";
        else if (BundleId.Length > 0 && !ProjectFiles.IsValidBundleId(BundleId))
            problem = "A bundle ID looks like com.yourname.myapp: letters, digits, - and dots.";
        else if (BundleId.StartsWith("com.example.", StringComparison.OrdinalIgnoreCase))
            problem = "Use your own bundle ID: com.example is taken by everyone.";
        ProblemText.Text = problem ?? "";
        IsPrimaryButtonEnabled = problem == null && ProjectName.Length > 0 && Location.Length > 0 && BundleId.Length > 0;
    }
}

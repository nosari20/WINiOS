using System.Collections.ObjectModel;
using IosDevSetup.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace IosDevSetup.Controls;

/// <summary>Errors and warnings of the last command, from <see cref="BuildService.Issues"/>.
/// Double-click or Enter opens the file at the line in the code editor.</summary>
public sealed partial class IssuesView : UserControl
{
    private readonly DispatcherQueueTimer _timer;
    private int _shownVersion = -1;

    public ObservableCollection<Issue> Items { get; } = [];

    /// <summary>Raised on the UI thread when the counts change.</summary>
    public event EventHandler? CountsChanged;

    /// <summary>A message for the user (an issue without a file, no editor...).</summary>
    public event EventHandler<string>? Notice;

    public int Errors { get; private set; }
    public int Warnings { get; private set; }

    private static IssueParser Parser => BuildService.Current.Issues;

    public IssuesView()
    {
        InitializeComponent();
        // The parser fills from reader threads: pick up changes a few times a second.
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(250);
        _timer.Tick += (_, _) => Sync();
        _timer.Start();
    }

    public static Brush SeverityBrush(IssueSeverity severity) => (Brush)Application.Current.Resources[
        severity == IssueSeverity.Error ? "SystemFillColorCriticalBrush" : "SystemFillColorCautionBrush"];

    public static string SeverityGlyph(IssueSeverity severity) =>
        severity == IssueSeverity.Error ? "" : "";

    private void Sync()
    {
        var version = Parser.Version;
        if (version == _shownVersion) return;
        _shownVersion = version;

        // Errors first, like Xcode's issue navigator; within a kind, in build order. Usually issues
        // are only added at the end: append them. Otherwise (new build, error after warnings) refill.
        var all = Parser.Snapshot();
        var ordered = all.Where(i => i.IsError).Concat(all.Where(i => !i.IsError)).ToList();
        var isPrefix = Items.Count <= ordered.Count && Items.Select((item, i) => ReferenceEquals(item, ordered[i])).All(same => same);
        if (!isPrefix) Items.Clear();
        for (var i = Items.Count; i < ordered.Count; i++) Items.Add(ordered[i]);

        EmptyText.Visibility = Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var (errors, warnings) = Parser.Counts();
        if (errors == Errors && warnings == Warnings) return;
        Errors = errors;
        Warnings = warnings;
        CountsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Open(Issue? issue)
    {
        if (issue == null) return;
        if (issue.File == null) { Notice?.Invoke(this, "This issue has no source location: see the Output panel."); return; }
        if (!File.Exists(issue.File)) { Notice?.Invoke(this, $"{issue.File} isn't there any more."); return; }
        if (!EditorLauncher.OpenFile(issue.File, issue.Line, issue.Column))
            Notice?.Invoke(this, $"Couldn't open {issue.FileName}.");
    }

    /// <summary>Opens the first error (or warning) in the editor.</summary>
    public void OpenFirst() => Open(Items.FirstOrDefault());

    private void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e) =>
        Open((e.OriginalSource as FrameworkElement)?.DataContext as Issue ?? List.SelectedItem as Issue);

    private void List_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        Open(List.SelectedItem as Issue);
        e.Handled = true;
    }

    private void List_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if ((args.OriginalSource as FrameworkElement)?.DataContext is not Issue issue) return;
        args.Handled = true;
        var menu = new MenuFlyout();
        var open = new MenuFlyoutItem { Text = "Open in editor", Icon = new FontIcon { Glyph = "" }, IsEnabled = issue.File != null };
        open.Click += (_, _) => Open(issue);
        var copy = new MenuFlyoutItem { Text = "Copy", Icon = new FontIcon { Glyph = "" } };
        copy.Click += (_, _) =>
        {
            var data = new DataPackage();
            data.SetText((issue.IsError ? "error: " : "warning: ") + issue.Details);
            Clipboard.SetContent(data);
        };
        menu.Items.Add(open);
        menu.Items.Add(copy);
        if (args.TryGetPosition(sender, out var point)) menu.ShowAt(sender, point);
        else menu.ShowAt(args.OriginalSource as FrameworkElement ?? (FrameworkElement)sender);
    }
}

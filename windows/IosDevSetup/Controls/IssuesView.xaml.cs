using System.Collections.ObjectModel;
using IosDevSetup.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace IosDevSetup.Controls;

/// <summary>A line of the Issues list: a file heading or an issue.</summary>
public sealed class IssueRow
{
    public Issue? Issue { get; init; }
    public string Header { get; init; } = "";
    public string HeaderDetail { get; init; } = "";
    public bool Grouped { get; init; }

    public bool IsHeader => Issue == null;
    public Visibility HeaderVisibility => IsHeader ? Visibility.Visible : Visibility.Collapsed;
    public Visibility IssueVisibility => IsHeader ? Visibility.Collapsed : Visibility.Visible;
    public Thickness IssueMargin => Grouped ? new Thickness(22, 0, 0, 0) : new Thickness(0);
    public string Message => Issue?.Message ?? "";
    public string Location => Issue == null ? "" : Grouped ? LineText : Issue.Location;
    private string LineText => Issue!.Line > 0 ? (Issue.Column > 0 ? $"{Issue.Line}:{Issue.Column}" : $"{Issue.Line}") : "";
    public string NotesText => Issue == null ? "" : string.Join("\n", Issue.Notes.Select(n => "note: " + n));
    public Visibility NotesVisibility => Issue?.Notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public Brush Brush => IssuesView.SeverityBrush(Issue?.Severity ?? IssueSeverity.Warning);
    public string Glyph => IssuesView.SeverityGlyph(Issue?.Severity ?? IssueSeverity.Warning);
    public string? Tooltip => Issue?.Details;
    public string SpokenText => Issue == null ? $"{Header}, {HeaderDetail}"
        : $"{(Issue.IsError ? "Error" : "Warning")}: {Issue.Message}. {Issue.Location}";
}

/// <summary>Errors and warnings of the last build, from <see cref="BuildService.Issues"/>: grouped by
/// file, filtered by text and kind. Double-click or Enter opens the file at the line in the editor.</summary>
public sealed partial class IssuesView : UserControl
{
    private readonly DispatcherQueueTimer _timer;
    private int _shownVersion = -1;
    private readonly ObservableCollection<IssueRow> _rows = [];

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
        List.ItemsSource = _rows;
        // The parser fills from reader threads: pick up changes a few times a second.
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(250);
        _timer.Tick += (_, _) => Guarded.Run(() => Sync());
        _timer.Start();
    }

    public static Brush SeverityBrush(IssueSeverity severity) => (Brush)Application.Current.Resources[
        severity == IssueSeverity.Error ? "SystemFillColorCriticalBrush" : "SystemFillColorCautionBrush"];

    public static string SeverityGlyph(IssueSeverity severity) =>
        severity == IssueSeverity.Error ? "" : "";

    /// <summary>Issues in the order F8 walks them: errors first, then warnings, each in build order.</summary>
    public IEnumerable<Issue> Ordered()
    {
        var all = Parser.Snapshot();
        return all.Where(i => i.IsError).Concat(all.Where(i => !i.IsError));
    }

    /// <summary>Selects an issue in the list and scrolls to it (F8).</summary>
    public void Select(Issue issue)
    {
        Sync(force: true);
        var row = _rows.FirstOrDefault(r => ReferenceEquals(r.Issue, issue));
        if (row == null) return;
        List.SelectedItem = row;
        List.ScrollIntoView(row);
    }

    private void Filter_Changed(object sender, RoutedEventArgs e) => Sync(force: true);

    private void Sync(bool force = false)
    {
        var version = Parser.Version;
        if (version == _shownVersion && !force) return;
        _shownVersion = version;

        var all = Parser.Snapshot();
        var query = FilterBox.Text.Trim();
        var showErrors = ErrorsToggle.IsChecked == true;
        var showWarnings = WarningsToggle.IsChecked == true;
        var shown = Ordered().Where(i => (i.IsError ? showErrors : showWarnings)
            && (query.Length == 0 || i.Message.Contains(query, StringComparison.OrdinalIgnoreCase)
                || i.FileName.Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();

        var rows = new List<IssueRow>();
        if (GroupToggle.IsChecked == true)
        {
            // Files with errors first, then by name; issues without a file at the end.
            foreach (var group in shown.GroupBy(i => i.File ?? "")
                         .OrderBy(g => g.Key.Length == 0 ? 1 : 0).ThenBy(g => g.Any(i => i.IsError) ? 0 : 1).ThenBy(g => Path.GetFileName(g.Key)))
            {
                var errors = group.Count(i => i.IsError);
                var warnings = group.Count() - errors;
                var detail = string.Join(", ", new[] { errors > 0 ? Plural(errors, "error") : null, warnings > 0 ? Plural(warnings, "warning") : null }.Where(s => s != null));
                rows.Add(new IssueRow
                {
                    Header = group.Key.Length == 0 ? "Without a source file" : Path.GetFileName(group.Key),
                    HeaderDetail = group.Key.Length == 0 ? detail : $"{detail}  ·  {ScreenshotMode.Text(Path.GetDirectoryName(group.Key) ?? "")}",
                });
                rows.AddRange(group.OrderBy(i => i.Line).Select(i => new IssueRow { Issue = i, Grouped = true }));
            }
        }
        else rows.AddRange(shown.Select(i => new IssueRow { Issue = i }));

        var selected = (List.SelectedItem as IssueRow)?.Issue;
        _rows.Clear();
        foreach (var row in rows) _rows.Add(row);
        if (selected != null && _rows.FirstOrDefault(r => ReferenceEquals(r.Issue, selected)) is { } again) List.SelectedItem = again;

        EmptyText.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var (errorCount, warningCount) = Parser.Counts();
        ErrorsLabel.Text = $"Errors {errorCount}";
        WarningsLabel.Text = $"Warnings {warningCount}";
        if (errorCount == Errors && warningCount == Warnings) return;
        Errors = errorCount;
        Warnings = warningCount;
        CountsChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";

    private void Open(IssueRow? row)
    {
        if (row?.Issue is not { } issue) return;
        if (issue.File == null) { Notice?.Invoke(this, "This issue has no source location: see the Output panel."); return; }
        if (!LocalPath.IsSafe(issue.File) || !File.Exists(issue.File)) { Notice?.Invoke(this, $"{issue.File} isn't there any more."); return; }
        if (!EditorLauncher.OpenFile(issue.File, issue.Line, issue.Column))
            Notice?.Invoke(this, $"Couldn't open {issue.FileName}.");
    }

    private void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e) =>
        Open((e.OriginalSource as FrameworkElement)?.DataContext as IssueRow ?? List.SelectedItem as IssueRow);

    private void List_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        Open(List.SelectedItem as IssueRow);
        e.Handled = true;
    }

    private void List_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if ((args.OriginalSource as FrameworkElement)?.DataContext is not IssueRow { Issue: { } issue } row) return;
        args.Handled = true;
        var menu = new MenuFlyout();
        var open = new MenuFlyoutItem { Text = "Open in editor", Icon = new FontIcon { Glyph = "" }, IsEnabled = issue.File != null };
        open.Click += (_, _) => Open(row);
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

using System.Collections.ObjectModel;
using IosDevSetup.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI.Text;

namespace IosDevSetup.Controls;

public enum TestRowKind { Suite, Test, Failure }

/// <summary>A line of the Tests panel: a suite, a test, or one failure of a test.</summary>
public sealed class TestRow
{
    public TestRowKind Kind { get; init; }
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    public string Right { get; init; } = "";
    public string Glyph { get; init; } = "";
    public Brush Brush { get; init; } = null!;
    public TestResult? Test { get; init; }
    public TestFailure? Failure { get; init; }
    /// <summary>The swift test --filter that runs this suite or test.</summary>
    public string? Filter { get; init; }

    public Thickness Indent => Kind switch
    {
        TestRowKind.Suite => new Thickness(0),
        TestRowKind.Test => new Thickness(20, 0, 0, 0),
        _ => new Thickness(42, 0, 0, 0),
    };
    public FontWeight Weight => Kind == TestRowKind.Suite ? FontWeights.SemiBold : FontWeights.Normal;
    public TextWrapping Wrap => Kind == TestRowKind.Failure ? TextWrapping.Wrap : TextWrapping.NoWrap;
    public Visibility DetailVisibility => Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string SpokenText => Kind switch
    {
        TestRowKind.Suite => $"Suite {Title}, {Right}",
        TestRowKind.Test => $"{Title}: {Test?.Status}{(Right.Length > 0 ? ", " + Right : "")}",
        _ => $"Failure: {Title}. {Right}",
    };
}

/// <summary>
/// Results of `swift test`, live: suites, tests and failures from <see cref="TestOutputParser"/>.
/// Double-click a failure to open the file at the line; run all, the failed ones, or one test again.
/// </summary>
public sealed partial class TestsView : UserControl
{
    private readonly TestOutputParser _parser = new();
    private readonly ObservableCollection<TestRow> _rows = [];
    private readonly DispatcherQueueTimer _timer;
    private int _shownVersion = -1;
    private bool _running;
    private bool _started;
    private DateTime _startedAt;
    private TimeSpan? _took;

    /// <summary>Raised on the UI thread when the summary (status bar) changes.</summary>
    public event EventHandler? SummaryChanged;

    /// <summary>Asks the window to run tests: null for all, otherwise a swift test --filter.</summary>
    public event EventHandler<string?>? RunRequested;

    /// <summary>A message for the user (no editor, file not found...).</summary>
    public event EventHandler<string>? Notice;

    public TestsView()
    {
        InitializeComponent();
        List.ItemsSource = _rows;
        _parser.Distro = AppState.Current.Settings.Distro;
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(250);
        _timer.Tick += (_, _) => Guarded.Run(() => Sync());
        _timer.Start();
        Sync(force: true);
    }

    /// <summary>For the status bar: "12 passed, 1 failed"; null before any run.</summary>
    public string? SummaryText { get; private set; }

    /// <summary>True when the last run passed, false when it failed, null while running or before any run.</summary>
    public bool? Passed { get; private set; }

    public int FailedCount { get; private set; }

    /// <summary>A test run starts: results of the previous one go.</summary>
    public void Start(string projectPath)
    {
        _parser.Clear();
        _parser.BaseDir = projectPath;
        _parser.Distro = AppState.Current.Settings.Distro;
        _running = true;
        _started = true;
        _startedAt = DateTime.Now;
        _took = null;
        Sync(force: true);
    }

    /// <summary>A line of swift test output (any thread).</summary>
    public void Feed(string line) => _parser.Feed(line);

    /// <summary>Every failure of the last run (for squiggles in the editor).</summary>
    public IReadOnlyList<TestFailure> Failures() => _parser.Results.SelectMany(r => r.Failures.ToArray()).ToList();

    /// <summary>The run ended (the process exited).</summary>
    public void Finish(bool succeeded)
    {
        _parser.Complete();
        _running = false;
        _took = DateTime.Now - _startedAt;
        Sync(force: true);
    }

    public void Clear()
    {
        if (_running) return;
        _parser.Clear();
        _started = false;
        Sync(force: true);
    }

    // ------------------------------------------------------------------ view
    private void Filter_Changed(object sender, TextChangedEventArgs e) => Sync(force: true);

    private void FailedOnly_Click(object sender, RoutedEventArgs e) => Sync(force: true);

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    private static (string Glyph, Brush Brush) Look(TestStatus status) => status switch
    {
        TestStatus.Passed => ("", Res("SystemFillColorSuccessBrush")),
        TestStatus.Failed => ("", Res("SystemFillColorCriticalBrush")),
        TestStatus.Skipped => ("", Res("TextFillColorTertiaryBrush")),
        _ => ("", Res("TextFillColorSecondaryBrush")),
    };

    private static string Seconds(double? s) => s is { } v ? (v < 1 ? $"{v * 1000:0} ms" : $"{v:0.00} s") : "";

    // swift test --filter takes a regex on "Module.Suite/test" or the names: escape what isn't a word.
    private static string RegexEscape(string s) => System.Text.RegularExpressions.Regex.Escape(s);

    private void Sync(bool force = false)
    {
        var version = _parser.Version;
        if (version == _shownVersion && !force) return;
        _shownVersion = version;

        var results = _parser.Results;
        var summary = _parser.Summary;
        var query = FilterBox.Text.Trim();
        var failedOnly = FailedOnlyToggle.IsChecked == true;
        var shown = results.Where(r => (!failedOnly || r.Status == TestStatus.Failed)
            && (query.Length == 0 || r.FullName.Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();

        var rows = new List<TestRow>();
        foreach (var suite in shown.GroupBy(r => r.Suite ?? ""))
        {
            var tests = suite.ToList();
            if (suite.Key.Length > 0 || shown.Any(r => r.Suite != null))
            {
                var failed = tests.Count(t => t.Status == TestStatus.Failed);
                var status = failed > 0 ? TestStatus.Failed
                    : tests.Any(t => t.Status == TestStatus.Running) ? TestStatus.Running : TestStatus.Passed;
                var (g, b) = Look(status);
                rows.Add(new TestRow
                {
                    Kind = TestRowKind.Suite,
                    Title = suite.Key.Length > 0 ? suite.Key : "Swift Testing",
                    Right = failed > 0 ? $"{failed} of {tests.Count} failed" : $"{tests.Count} test{(tests.Count == 1 ? "" : "s")}",
                    Glyph = g,
                    Brush = b,
                    Filter = suite.Key.Length > 0 ? RegexEscape(suite.Key) + "/" : null,
                });
            }
            foreach (var test in tests)
            {
                var (glyph, brush) = Look(test.Status);
                rows.Add(new TestRow
                {
                    Kind = TestRowKind.Test,
                    Test = test,
                    Title = test.Name,
                    Detail = test.Status == TestStatus.Skipped && test.SkipReason is { Length: > 0 } why ? "Skipped: " + why : "",
                    Right = Seconds(test.Duration),
                    Glyph = glyph,
                    Brush = brush,
                    Filter = test.Suite != null
                        ? RegexEscape(test.Suite) + "/" + RegexEscape(test.Name.Split('(')[0]) + "\\b"
                        : RegexEscape(test.Name.Split('(')[0]),
                });
                foreach (var failure in test.Failures)
                {
                    var details = string.Join("\n", failure.Details);
                    if (failure.Arguments is { Length: > 0 } args) details = $"Arguments: {args}" + (details.Length > 0 ? "\n" + details : "");
                    rows.Add(new TestRow
                    {
                        Kind = TestRowKind.Failure,
                        Test = test,
                        Failure = failure,
                        Title = failure.Message,
                        Detail = details,
                        Right = failure.Location,
                        Glyph = "",
                        Brush = Res("TextFillColorSecondaryBrush"),
                    });
                }
            }
        }

        var selected = List.SelectedItem as TestRow;
        _rows.Clear();
        foreach (var row in rows) _rows.Add(row);
        if (selected != null && _rows.FirstOrDefault(r => r.Test?.Id == selected.Test?.Id && r.Kind == selected.Kind && r.Title == selected.Title) is { } again)
            List.SelectedItem = again;

        // Empty state, summary and status bar.
        EmptyView.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        List.Visibility = results.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (results.Count == 0)
        {
            EmptyTitle.Text = _running ? (summary.BuildComplete ? "Running tests..." : "Building the tests...")
                : summary.BuildFailed ? TestBuildHint.For(BuildService.Current.Issues.Snapshot()) ?? "The tests didn't build: see the Issues panel."
                : summary.Crashed ? summary.CrashMessage ?? "The test process crashed."
                : _started ? "No tests ran. Does the package have a test target (Tests/<Name>Tests)?"
                : "No test results yet.";
        }

        string? text;
        bool? passed;
        if (!_started) { text = null; passed = null; }
        else if (_running) { text = summary.Total > 0 ? $"Testing: {summary.PassedCount + summary.FailedCount + summary.SkippedCount} of {summary.Total} done" : "Testing..."; passed = null; }
        else if (summary.BuildFailed) { text = "Tests didn't build"; passed = false; }
        else
        {
            var parts = new List<string> { $"{summary.PassedCount} passed" };
            if (summary.FailedCount > 0) parts.Add($"{summary.FailedCount} failed");
            if (summary.SkippedCount > 0) parts.Add($"{summary.SkippedCount} skipped");
            if (summary.Crashed) parts.Add("crashed");
            text = string.Join(", ", parts);
            passed = summary.Passed;
        }
        SummaryLabel.Text = text == null ? "" : text + (_took is { } t && !_running ? $"  ·  {t.TotalSeconds:0.0} s" : "");
        RunAllButton.IsEnabled = !_running;
        RunFailedButton.IsEnabled = !_running && summary.FailedCount > 0;

        if (text == SummaryText && passed == Passed && summary.FailedCount == FailedCount) return;
        SummaryText = text;
        Passed = passed;
        FailedCount = summary.FailedCount;
        SummaryChanged?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ actions
    private void RunAll_Click(object sender, RoutedEventArgs e) => RunRequested?.Invoke(this, null);

    private void RunFailed_Click(object sender, RoutedEventArgs e)
    {
        var failed = _parser.Results.Where(r => r.Status == TestStatus.Failed)
            .Select(r => _rows.FirstOrDefault(row => row.Kind == TestRowKind.Test && row.Test?.Id == r.Id)?.Filter)
            .Where(f => f != null).Distinct().ToList();
        if (failed.Count > 0) RunRequested?.Invoke(this, string.Join("|", failed.Select(f => "(" + f + ")")));
    }

    private void Open(TestRow? row)
    {
        var failure = row?.Failure ?? row?.Test?.Failures.FirstOrDefault();
        if (failure == null) return;
        if (failure.File is not { } file || !LocalPath.IsSafe(file) || !File.Exists(file))
        {
            Notice?.Invoke(this, failure.FileName != null ? $"Couldn't find {failure.FileName} in the project." : "This failure has no source location.");
            return;
        }
        if (!EditorLauncher.OpenFile(file, failure.Line ?? 0, failure.Column ?? 0))
            Notice?.Invoke(this, $"Couldn't open {failure.FileName}.");
    }

    private void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e) =>
        Open((e.OriginalSource as FrameworkElement)?.DataContext as TestRow ?? List.SelectedItem as TestRow);

    private void List_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        Open(List.SelectedItem as TestRow);
        e.Handled = true;
    }

    private void List_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if ((args.OriginalSource as FrameworkElement)?.DataContext is not TestRow row) return;
        args.Handled = true;
        var menu = new MenuFlyout();
        if (row.Filter != null)
        {
            var run = new MenuFlyoutItem
            {
                Text = row.Kind == TestRowKind.Suite ? "Run this suite" : "Run this test",
                Icon = new FontIcon { Glyph = "" },
                IsEnabled = !_running,
            };
            run.Click += (_, _) => RunRequested?.Invoke(this, row.Filter);
            menu.Items.Add(run);
        }
        if (row.Failure != null || row.Test?.Failures.Count > 0)
        {
            var open = new MenuFlyoutItem { Text = "Open in editor", Icon = new FontIcon { Glyph = "" } };
            open.Click += (_, _) => Open(row);
            menu.Items.Add(open);
        }
        var copy = new MenuFlyoutItem { Text = "Copy", Icon = new FontIcon { Glyph = "" } };
        copy.Click += (_, _) =>
        {
            var data = new DataPackage();
            data.SetText(row.Kind == TestRowKind.Failure ? $"{row.Right}: {row.Title}\n{row.Detail}".Trim() : row.Test?.FullName ?? row.Title);
            Clipboard.SetContent(data);
        };
        menu.Items.Add(copy);
        if (args.TryGetPosition(sender, out var point)) menu.ShowAt(sender, point);
        else menu.ShowAt(args.OriginalSource as FrameworkElement ?? (FrameworkElement)sender);
    }
}

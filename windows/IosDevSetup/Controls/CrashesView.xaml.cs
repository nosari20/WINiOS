using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using IosDevSetup.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;

namespace IosDevSetup.Controls;

/// <summary>A crash report in the list.</summary>
public sealed class CrashItem
{
    public required CrashReport Report { get; init; }
    public string Title => Report.Kind switch
    {
        CrashKind.AppCrash => $"{Report.Process}: {Report.ExceptionType ?? Report.Signal ?? "crash"}",
        CrashKind.Jetsam => "Out of memory" + (Report.KilledProcesses.Count > 0 ? ": " + string.Join(", ", Report.KilledProcesses.Take(3)) : ""),
        CrashKind.Resource => $"{Report.Process}: used too much {(Report.Reason?.Contains("cpu", StringComparison.OrdinalIgnoreCase) == true ? "CPU" : "of a resource")}",
        _ => Report.Summary,
    };
    public string Detail => (Report.Time is { } t ? t.LocalDateTime.ToString("g") + "  ·  " : "")
                            + (Report.KeyFrame is { } f && Report.Kind == CrashKind.AppCrash ? f.DisplayName : Report.FileName);
    public string Glyph => Report.Kind switch { CrashKind.AppCrash => "", CrashKind.Jetsam => "", _ => "" };
    public Brush Brush => (Brush)Application.Current.Resources[Report.Kind switch
    {
        CrashKind.AppCrash => "SystemFillColorCriticalBrush",
        CrashKind.Jetsam => "SystemFillColorCautionBrush",
        _ => "TextFillColorSecondaryBrush",
    }];
}

/// <summary>A frame of the crashed thread.</summary>
public sealed class FrameRow
{
    public required CrashFrame Frame { get; init; }
    public string? WindowsFile { get; init; }
    public string Number => Frame.Index.ToString();
    public string Image => Frame.Image;
    public string Name => Frame.DisplayName;
    public string Location => Frame.Line is { } line ? $"{Path.GetFileName(WindowsFile ?? Frame.File ?? "")}:{line}" : "";
    public FontWeight Weight => Frame.IsAppImage ? FontWeights.SemiBold : FontWeights.Normal;
    public Brush LocationBrush => (Brush)Application.Current.Resources[WindowsFile != null ? "AccentTextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush"];
    public string Spoken => $"Frame {Frame.Index}, {Frame.Image}, {Frame.DisplayName}{(Location.Length > 0 ? ", " + Location : "")}";
}

/// <summary>
/// Crash reports of the device (copied into the data folder), newest first: what crashed and where, with
/// the app's frames looked up in the last build by lldb so a double-click opens the line.
/// </summary>
public sealed partial class CrashesView : UserControl
{
    private static AppState State => AppState.Current;
    private readonly ObservableCollection<CrashItem> _items = [];
    private readonly ObservableCollection<FrameRow> _frames = [];
    private bool _loaded;
    private bool _busy;

    /// <summary>A message for the user.</summary>
    public event EventHandler<string>? Notice;

    public CrashesView()
    {
        InitializeComponent();
        ReportsList.ItemsSource = _items;
        FramesList.ItemsSource = _frames;
        ScopeBox.SelectedIndex = 0;
        State.StatusChanged += (_, _) => UpdateButtons();
        UpdateButtons();
    }

    private static string Root => Path.Combine(AppSettings.DataDir, "crashes");

    private static string? Product => Workspace.Current.IsOpen ? State.Status?.ProductName : null;

    private bool AppOnly => ScopeBox.SelectedIndex == 0 && Product != null;

    private void UpdateButtons()
    {
        PullButton.IsEnabled = !_busy && State.Status is { DeviceReady: true, LauncherInstalled: true };
        AppScopeItem.Content = Product is { } p ? $"This app ({p})" : "This app";
        Ring.IsActive = _busy;
        var report = (ReportsList.SelectedItem as CrashItem)?.Report;
        SymbolicateButton.IsEnabled = !_busy && report != null && report.AppFrames.Any() && Workspace.Current.IsOpen;
    }

    /// <summary>The panel is shown: list the reports already copied.</summary>
    public void Shown()
    {
        if (!_loaded) Reload();
    }

    /// <summary>The project or device changed: list again next time it is shown.</summary>
    public void RefreshSoon()
    {
        _loaded = false;
        if (IsLoaded && Visibility == Visibility.Visible) Reload();
        UpdateButtons();
    }

    private void Scope_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (StateText != null) Reload();
    }

    private void Reload()
    {
        _loaded = true;
        var selected = (ReportsList.SelectedItem as CrashItem)?.Report.FilePath;
        _items.Clear();
        if (Directory.Exists(Root))
        {
            var product = AppOnly ? Product : null;
            var files = new DirectoryInfo(Root).EnumerateFiles("*.ips", SearchOption.AllDirectories)
                .Where(f => product == null || f.Name.StartsWith(product + "-", StringComparison.Ordinal) || f.Name.StartsWith(product + ".", StringComparison.Ordinal))
                .GroupBy(f => f.Name).Select(g => g.First())  // the same report in "all" and the app's folder
                .OrderByDescending(f => f.LastWriteTimeUtc).Take(300);
            foreach (var file in files)
            {
                try { _items.Add(new CrashItem { Report = CrashReportParser.ParseFile(file.FullName, Product) }); }
                catch (IOException) { }
            }
        }
        var count = _items.Count;
        EmptyText.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Body.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        StateText.Text = count == 0 ? "" : $"{count} report{(count == 1 ? "" : "s")}";
        ReportsList.SelectedItem = _items.FirstOrDefault(i => i.Report.FilePath == selected) ?? _items.FirstOrDefault();
    }

    private async void Pull_Click(object sender, RoutedEventArgs e) => await PullAsync();

    /// <summary>Copies new reports from the device (the app's, or all), then lists them.</summary>
    public async Task PullAsync()
    {
        if (_busy || State.Status is not { DeviceReady: true, LauncherInstalled: true })
        {
            if (!_loaded) Reload();
            return;
        }
        _busy = true;
        UpdateButtons();
        StateText.Text = "Copying reports from the device...";
        var product = AppOnly ? Product : null;
        var folder = Path.Combine(Root, product != null && SafeNameRegex().IsMatch(product) ? product : "all");
        var log = Output.To(Output.Device);
        try
        {
            var match = product != null ? "^" + Regex.Escape(product) + "[-.]" : null;
            if (!await Actions.PullCrashesAsync(folder, match, log))
                Notice?.Invoke(this, "Couldn't copy the crash reports: see the Device output.");
        }
        finally
        {
            _busy = false;
            Reload();
            UpdateButtons();
        }
    }

    /// <summary>
    /// A report of <paramref name="product"/> written after <paramref name="since"/>, after copying the new
    /// ones from the device; null when there is none (the app was closed, not crashed).
    /// </summary>
    public async Task<CrashReport?> FindNewCrashAsync(string product, DateTime since)
    {
        // iOS writes the report a few seconds after the crash.
        await Task.Delay(TimeSpan.FromSeconds(4));
        ScopeBox.SelectedIndex = 0;
        await PullAsync();
        return _items.Select(i => i.Report)
            .FirstOrDefault(r => r.Kind == CrashKind.AppCrash && r.Process == product && r.Time?.LocalDateTime >= since.AddSeconds(-5));
    }

    /// <summary>Selects a report (from a notice).</summary>
    public void Select(CrashReport report)
    {
        ReportsList.SelectedItem = _items.FirstOrDefault(i => i.Report.FilePath == report.FilePath);
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Root);
        Ui.Open(Root);
    }

    private void OpenReport_Click(object sender, RoutedEventArgs e)
    {
        if ((ReportsList.SelectedItem as CrashItem)?.Report.FilePath is { } file && File.Exists(file))
            EditorLauncher.OpenFile(file);
    }

    // ------------------------------------------------------------------ details
    private void Reports_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ShowReport();
        UpdateButtons();
        // The app's frames: look them up right away when the last build is there.
        if (ReportsList.SelectedItem is CrashItem { Report: var report } && report.AppFrames.Any(f => f.Line == null)
            && FindBinary(report) != null)
            _ = SymbolicateAsync(report, quiet: true);
    }

    private void ShowReport()
    {
        _frames.Clear();
        if (ReportsList.SelectedItem is not CrashItem item) return;
        var r = item.Report;
        ReportTitle.Text = item.Title;
        ReportReason.Text = r.Reason ?? (r.Kind == CrashKind.Jetsam
            ? "iOS ended the app to free memory. Look at the memory footprint in the Monitor tab while it runs."
            : "");
        ReportReason.Visibility = ReportReason.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ReportMeta.Text = string.Join("  ·  ", new[]
        {
            r.Time?.LocalDateTime.ToString("F"),
            r.AppVersion != null ? "version " + r.AppVersion : null,
            r.OsVersion,
            r.FileName,
        }.Where(s => !string.IsNullOrEmpty(s)));

        var frames = r.LastExceptionBacktrace is { Count: > 0 } ex ? ex : r.CrashedThread;
        FramesTitle.Text = frames.Count == 0 ? ""
            : r.LastExceptionBacktrace is { Count: > 0 } ? "Where the exception was thrown (double-click a line with a file to open it)"
            : $"Crashed thread {r.CrashedThreadIndex}{(r.CrashedThreadName is { Length: > 0 } n ? " (" + n + ")" : "")} (double-click a line with a file to open it)";
        var baseDir = Workspace.Current.IsOpen ? Workspace.Current.Path : null;
        foreach (var frame in frames)
        {
            var windows = frame.File != null ? PathMap.ToWindows(frame.File, baseDir, State.Settings.Distro) : null;
            _frames.Add(new FrameRow { Frame = frame, WindowsFile = windows != null && LocalPath.IsSafe(windows) && File.Exists(windows) ? windows : null });
        }
        if (_frames.FirstOrDefault(f => f.Frame.IsAppImage) is { } first) FramesList.ScrollIntoView(first);
    }

    private static string? FindBinary(CrashReport report)
    {
        if (!Workspace.Current.IsOpen) return null;
        var image = report.AppFrames.FirstOrDefault()?.Image;
        if (image == null || !SafeNameRegex().IsMatch(image)) return null;
        var path = Path.Combine(Workspace.Current.Path, "xtool", image + ".app", image);
        return File.Exists(path) ? path : null;
    }

    private async void Symbolicate_Click(object sender, RoutedEventArgs e)
    {
        if (ReportsList.SelectedItem is CrashItem item) await SymbolicateAsync(item.Report, quiet: false);
    }

    private async Task SymbolicateAsync(CrashReport report, bool quiet)
    {
        if (_busy) return;
        var binary = FindBinary(report);
        if (binary == null)
        {
            if (!quiet) Notice?.Invoke(this, "Build the app first: the lines come from the last build in the project's xtool folder.");
            return;
        }
        var frames = (report.LastExceptionBacktrace ?? []).Concat(report.CrashedThread).ToList();
        var command = CrashSymbolicator.BuildLldbCommand(Wsl.ToWslPath(binary), frames);
        if (command == null) return;
        _busy = true;
        UpdateButtons();
        StateText.Text = "Looking up the app's frames...";
        var output = new System.Text.StringBuilder();
        try
        {
            await Wsl.RunAsync(State.Settings.Distro, command, line => { lock (output) output.AppendLine(line); });
            var text = output.ToString();
            var found = CrashSymbolicator.ApplyLldbOutput(text, frames);
            if (found == 0)
            {
                var why = CrashSymbolicator.DescribeLldbError(text);
                StateText.Text = why ?? "No lines found for the app's frames.";
                if (!quiet && why != null) Notice?.Invoke(this, why);
            }
            else StateText.Text = $"{found} frame{(found == 1 ? "" : "s")} located in the last build";
        }
        finally
        {
            _busy = false;
            if (ReportsList.SelectedItem is CrashItem { Report: var shown } && ReferenceEquals(shown, report)) ShowReport();
            UpdateButtons();
        }
    }

    private void Open(FrameRow? row)
    {
        if (row == null) return;
        if (row.WindowsFile == null)
        {
            if (row.Frame.IsAppImage) Notice?.Invoke(this, "No line for this frame: Find lines looks it up in the last build.");
            return;
        }
        if (!EditorLauncher.OpenFile(row.WindowsFile, row.Frame.Line ?? 0, row.Frame.Column ?? 0))
            Notice?.Invoke(this, $"Couldn't open {Path.GetFileName(row.WindowsFile)}.");
    }

    private void Frames_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e) =>
        Open((e.OriginalSource as FrameworkElement)?.DataContext as FrameRow ?? FramesList.SelectedItem as FrameRow);

    private void Frames_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        Open(FramesList.SelectedItem as FrameRow);
        e.Handled = true;
    }

    [GeneratedRegex("^[A-Za-z0-9_]+$")]
    private static partial Regex SafeNameRegex();
}

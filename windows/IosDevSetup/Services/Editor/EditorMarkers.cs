namespace IosDevSetup.Services;

/// <summary>A squiggle in the editor. Severity is Monaco's MarkerSeverity (8 error, 4 warning); lines and
/// columns are 1-based; EndColumn 0 means the end of the line.</summary>
public sealed record EditorMarker(int Severity, int Line, int Column, int EndColumn, string Message);

/// <summary>The last build's issues and test failures of one file, as editor squiggles.</summary>
public static class EditorMarkers
{
    public const int MaxPerFile = 300;
    private const int Error = 8, Warning = 4;

    public static IReadOnlyList<EditorMarker> For(string file, IEnumerable<Issue> issues, IEnumerable<TestFailure> failures)
    {
        var key = EditorPolicy.Key(file);
        bool Same(string? other) => other != null && EditorPolicy.Key(other) == key;

        var fromIssues = issues.Where(i => Same(i.File)).Select(i => Marker(
            i.Severity == IssueSeverity.Error ? Error : Warning, i.Line, i.Column, Join(i.Message, i.Notes)));
        var fromTests = failures.Where(f => Same(f.File)).Select(f => Marker(
            Error, f.Line ?? 0, f.Column ?? 0, Join(f.Message, f.Details)));
        return fromIssues.Concat(fromTests)
            .OrderByDescending(m => m.Severity).ThenBy(m => m.Line).ThenBy(m => m.Column)
            .Take(MaxPerFile).ToList();
    }

    private static EditorMarker Marker(int severity, int line, int column, string message) =>
        new(severity, Math.Max(line, 1), Math.Max(column, 1), 0, message);

    private static string Join(string message, IEnumerable<string> more) => string.Join("\n", more.Prepend(message));
}

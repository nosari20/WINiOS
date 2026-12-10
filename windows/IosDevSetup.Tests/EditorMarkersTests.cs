using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class EditorMarkersTests
{
    private const string File = @"C:\P\A.swift";

    private static Issue Issue(IssueSeverity severity, int line, int column, string message = "msg", string file = File) =>
        new() { Severity = severity, File = file, Line = line, Column = column, Message = message };

    [Fact]
    public void Errors_and_warnings_of_the_file_become_markers()
    {
        var markers = EditorMarkers.For(File,
            [Issue(IssueSeverity.Error, 16, 43, "no member 'add'"), Issue(IssueSeverity.Warning, 15, 13, "never used"),
             Issue(IssueSeverity.Error, 1, 1, "elsewhere", @"C:\P\B.swift"), Issue(IssueSeverity.Error, 2, 2, "spelled", "c:/P/A.swift")],
            []);
        Assert.Equal(3, markers.Count);
        Assert.Contains(new EditorMarker(8, 16, 43, 0, "no member 'add'"), markers);
        Assert.Contains(new EditorMarker(4, 15, 13, 0, "never used"), markers);
        Assert.Contains(markers, m => m.Message == "spelled");
        Assert.DoesNotContain(markers, m => m.Message == "elsewhere");
    }

    [Fact]
    public void Missing_line_or_column_points_at_the_start()
    {
        var m = Assert.Single(EditorMarkers.For(File, [Issue(IssueSeverity.Error, 0, 0)], []));
        Assert.Equal((1, 1), (m.Line, m.Column));
    }

    [Fact]
    public void Notes_and_details_join_the_message()
    {
        var issue = Issue(IssueSeverity.Error, 3, 1);
        issue.Notes.Add("note: x");
        var failure = new TestFailure { File = File, Line = 9, Message = "fail", Details = ["a", "b"] };
        var markers = EditorMarkers.For(File, [issue], [failure]);
        Assert.Contains(markers, m => m.Message == "msg\nnote: x");
        Assert.Contains(markers, m => m.Message == "fail\na\nb");
    }

    [Fact]
    public void Failed_expectations_are_errors()
    {
        var m = Assert.Single(EditorMarkers.For(File, [], [new TestFailure { File = File, Line = 32, Column = 9, Message = "Expectation failed" }]));
        Assert.Equal(new EditorMarker(8, 32, 9, 0, "Expectation failed"), m);
    }

    [Fact]
    public void At_most_300_markers_per_file()
    {
        var issues = Enumerable.Range(1, 300).Select(i => Issue(IssueSeverity.Warning, i, 1))
            .Concat(Enumerable.Range(1, 100).Select(i => Issue(IssueSeverity.Error, 1000 + i, 1))).ToList();
        var markers = EditorMarkers.For(File, issues, []);
        Assert.Equal(EditorMarkers.MaxPerFile, markers.Count);
        Assert.Equal(100, markers.Count(m => m.Severity == 8));
        Assert.Equal(8, markers[0].Severity);
    }
}

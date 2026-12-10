using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class IssueParserTests
{
    private const string Project = @"C:\Projects\Hello";

    private static IssueParser NewParser() => new() { BaseDir = Project, Distro = "Ubuntu" };

    // stderr of `xtool dev build` (xtool 1.24, Swift 6.4) for a missing symbol, colours removed.
    private static readonly string[] XtoolCompileFailure =
    [
        "error: SwiftCompile normal arm64 /mnt/c/Projects/Hello/Sources/Hello/ContentView.swift failed with a nonzero exit code. Command line:     cd /mnt/c/Projects/Hello/xtool",
        "    builtin-SwiftPerFileCompile ContentView.swift",
        "/mnt/c/Projects/Hello/Sources/Hello/ContentView.swift:6:9: error: cannot find 'undefinedThing' in scope",
        " 4 |     var body: some View {",
        " 5 |         let unused = 5",
        " 6 |         undefinedThing()",
        "   |         `- error: cannot find 'undefinedThing' in scope",
        " 7 |         VStack {",
        "Failed frontend command:",
        "/root/.local/share/swiftly/toolchains/6.4.3/usr/bin/swift-frontend -frontend -c -primary-file /mnt/c/Projects/Hello/Sources/Hello/ContentView.swift -dwarf-version\\=4",
        "error: Build failed",
        "Error: exited(1)",
    ];

    [Fact]
    public void Xtool_failure_gives_one_located_error()
    {
        var parser = NewParser();
        foreach (var line in XtoolCompileFailure) parser.Feed(line);

        var issue = Assert.Single(parser.Snapshot());
        Assert.Equal(IssueSeverity.Error, issue.Severity);
        Assert.Equal("cannot find 'undefinedThing' in scope", issue.Message);
        Assert.Equal(@"C:\Projects\Hello\Sources\Hello\ContentView.swift", issue.File);
        Assert.Equal(6, issue.Line);
        Assert.Equal(9, issue.Column);
        Assert.Equal("ContentView.swift:6:9", issue.Location);
        Assert.Equal((1, 0), parser.Counts());
    }

    [Fact]
    public void Warning_with_line_but_no_column()
    {
        var parser = NewParser();
        var issue = parser.Feed("/mnt/d/Work/App/Sources/App/Model.swift:12: warning: variable 'x' was never mutated");

        Assert.NotNull(issue);
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal(@"D:\Work\App\Sources\App\Model.swift", issue.File);
        Assert.Equal(12, issue.Line);
        Assert.Equal(0, issue.Column);
        Assert.Equal("Model.swift:12", issue.Location);
    }

    [Fact]
    public void Relative_path_is_taken_from_the_project()
    {
        var issue = NewParser().Feed("Sources/Hello/HelloApp.swift:3:1: error: expected declaration");
        Assert.Equal(@"C:\Projects\Hello\Sources\Hello\HelloApp.swift", issue?.File);
    }

    [Fact]
    public void Note_is_attached_to_the_previous_issue()
    {
        var parser = NewParser();
        parser.Feed("/mnt/c/Projects/Hello/Sources/Hello/A.swift:5:3: error: invalid redeclaration of 'x'");
        parser.Feed("/mnt/c/Projects/Hello/Sources/Hello/A.swift:2:3: note: 'x' previously declared here");

        var issue = Assert.Single(parser.Snapshot());
        Assert.Equal("'x' previously declared here (A.swift:2)", Assert.Single(issue.Notes));
        Assert.Contains("note: 'x' previously declared here", issue.Details);
    }

    [Fact]
    public void Same_diagnostic_twice_is_listed_once()
    {
        var parser = NewParser();
        const string line = "/mnt/c/Projects/Hello/Sources/Hello/A.swift:5:3: warning: unused";
        Assert.NotNull(parser.Feed(line));
        Assert.Null(parser.Feed(line));
        Assert.Single(parser.Snapshot());
    }

    [Fact]
    public void Errors_without_location_are_kept_with_their_tool()
    {
        var parser = NewParser();
        var linker = parser.Feed("ld64.lld: error: undefined symbol: _OBJC_CLASS_$_Foo");
        var xtool = parser.Feed("Error: The bundle identifier is not available");

        Assert.Equal("ld64.lld: undefined symbol: _OBJC_CLASS_$_Foo", linker?.Message);
        Assert.Null(linker?.File);
        Assert.Equal("", linker?.Location);
        Assert.Equal("The bundle identifier is not available", xtool?.Message);
        Assert.Equal(2, parser.Counts().Errors);
    }

    [Theory]
    [InlineData("[3/7] Compiling Hello ContentView.swift")]
    [InlineData("Planning...")]
    [InlineData("   |         `- error: cannot find 'x' in scope")]
    [InlineData("[Installing] 86%")]
    [InlineData("error: Build failed")]
    [InlineData("Error: exited(1)")]
    [InlineData("")]
    public void Other_lines_are_ignored(string line)
    {
        Assert.Null(NewParser().Feed(line));
    }

    [Fact]
    public void Clear_empties_the_list_and_bumps_the_version()
    {
        var parser = NewParser();
        parser.Feed("/mnt/c/Projects/Hello/A.swift:1:1: error: x");
        var before = parser.Version;
        parser.Clear();
        Assert.Empty(parser.Snapshot());
        Assert.True(parser.Version > before);
    }

    [Fact]
    public void Feed_is_safe_from_two_threads()
    {
        var parser = NewParser();
        Parallel.For(0, 1000, i => parser.Feed($"/mnt/c/Projects/Hello/A.swift:{i}:1: warning: w{i}"));
        Assert.Equal(1000, parser.Snapshot().Count);
    }
}

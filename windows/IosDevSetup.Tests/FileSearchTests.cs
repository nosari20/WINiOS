using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>Go to file (Ctrl+P): the project's files for what is typed.</summary>
public class FileSearchTests
{
    private const string Root = @"C:\P";

    private static readonly string[] Files =
    [
        @"C:\P\xtool.yml",
        @"C:\P\Sources\App\ContentView.swift",
        @"C:\P\Tests\CoreTests\CounterTests.swift",
        @"C:\P\Package.swift",
        @"C:\P\Sources\Core\Counter.swift",
        @"C:\P\Sources\App\AppMain.swift",
    ];

    private static string[] Names(IEnumerable<string> paths) => paths.Select(Path.GetFileName).ToArray()!;

    [Fact]
    public void With_nothing_typed_every_file_is_listed_by_its_path_in_the_project()
    {
        Assert.Equal(
            ["Package.swift", "AppMain.swift", "ContentView.swift", "Counter.swift", "CounterTests.swift", "xtool.yml"],
            Names(FileSearch.Rank("", Files, Root)));
    }

    [Fact]
    public void Typing_matches_file_names_the_closest_first()
    {
        Assert.Equal(["Counter.swift", "CounterTests.swift"], Names(FileSearch.Rank("counter", Files, Root)));
        Assert.Equal(["ContentView.swift"], Names(FileSearch.Rank("cv", Files, Root)));
    }

    [Theory]
    [InlineData("core/count")]
    [InlineData(@"core\count")]
    public void A_folder_in_the_query_matches_the_path(string query)
    {
        var found = Names(FileSearch.Rank(query, Files, Root));

        Assert.Equal("Counter.swift", found[0]);
        Assert.DoesNotContain("AppMain.swift", found);
    }

    [Fact]
    public void Nothing_matching_lists_nothing()
    {
        Assert.Empty(FileSearch.Rank("zzz", Files, Root));
    }

    [Fact]
    public void The_list_stops_at_the_limit()
    {
        Assert.Equal(3, FileSearch.Rank("", Files, Root, max: 3).Count);
        Assert.Equal(2, FileSearch.Rank("swift", Files, Root, max: 2).Count);
    }
}

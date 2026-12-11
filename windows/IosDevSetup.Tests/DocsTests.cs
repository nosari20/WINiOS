using System.Text.RegularExpressions;
using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>The documentation against the code: these fail when one changes without the other.</summary>
public class DocsTests
{
    /// <summary>A file of the repository (the folder holding IosDevSetup.slnx), by its path from there.</summary>
    public static string RepoFile(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "IosDevSetup.slnx")))
                return Path.Combine(dir.FullName, relative.Replace('/', Path.DirectorySeparatorChar));
        throw new DirectoryNotFoundException("The repository root (IosDevSetup.slnx) wasn't found above the tests.");
    }

    private static readonly int[] ExitCodes = [0, 1, 2, 3, 4, 5];

    [Fact]
    public void Help_names_every_command_option_and_exit_code()
    {
        foreach (var command in CommandChannel.Commands)
            Assert.Matches($@"\b{command}\b", CommandChannel.Usage);
        foreach (var option in new[] { "--project", "--paths", "--no-wait" })
            Assert.Contains(option, CommandChannel.Usage);
        foreach (var code in ExitCodes)
            Assert.Matches(new Regex($@"^\s+{code}\s", RegexOptions.Multiline), CommandChannel.Usage);
    }

    [Fact]
    public void Help_shows_the_call_that_captures_output_in_PowerShell() =>
        Assert.Contains("2>&1 | Out-String", CommandChannel.Usage);

    [Fact]
    public void Help_fits_a_screen()
    {
        var lines = CommandChannel.Usage.Split('\n');
        Assert.True(lines.Length <= 60, $"{lines.Length} lines");
        Assert.All(lines, line => Assert.True(line.Length <= 100, $"{line.Length} characters: {line}"));
    }

    [Fact]
    public void Cli_doc_has_a_row_for_every_command_and_exit_code()
    {
        var doc = File.ReadAllText(RepoFile("docs/cli.md"));
        foreach (var command in CommandChannel.Commands)
            Assert.Matches(new Regex($@"^\| `{command}` \|", RegexOptions.Multiline), doc);
        foreach (var code in ExitCodes)
            Assert.Matches(new Regex($@"^\| {code} \|", RegexOptions.Multiline), doc);
    }
}

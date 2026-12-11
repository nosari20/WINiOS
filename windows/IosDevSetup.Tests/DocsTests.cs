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

    /// <summary>The keys in the first column of the user guide's "Keyboard shortcuts" table.</summary>
    private static List<string> GuideShortcutKeys()
    {
        var lines = File.ReadAllLines(RepoFile("docs/user-guide.md"));
        var start = Array.FindIndex(lines, l => l.StartsWith("## Keyboard shortcuts", StringComparison.Ordinal));
        Assert.True(start >= 0, "The guide has no \"## Keyboard shortcuts\" section.");
        var keys = new List<string>();
        foreach (var line in lines.Skip(start + 1).TakeWhile(l => !l.StartsWith("## ", StringComparison.Ordinal)))
            if (line.StartsWith('|') && line.Split('|') is { Length: > 2 } cells)
                // `F5`, or `` Ctrl+` `` for a key that is itself a backtick.
                foreach (Match m in Regex.Matches(cells[1], "``\\s(.+?)\\s``|`([^`]+)`"))
                    keys.Add(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        return keys;
    }

    [Fact]
    public void Guide_lists_every_built_in_shortcut()
    {
        var keys = GuideShortcutKeys();
        foreach (var (key, _) in Keybindings.Defaults)
            Assert.Contains(key, keys);
    }

    [Fact]
    public void Guide_lists_no_shortcut_that_isnt_built_in()
    {
        var defaults = Keybindings.Defaults.Select(d => d.Key).ToHashSet();
        Assert.All(GuideShortcutKeys(), key => Assert.Contains(key, defaults));
    }

    public static TheoryData<string> Documents()
    {
        var data = new TheoryData<string> { "README.md", "CONTRIBUTING.md" };
        foreach (var file in Directory.GetFiles(RepoFile("docs"), "*.md"))
            data.Add("docs/" + Path.GetFileName(file));
        return data;
    }

    [Theory]
    [MemberData(nameof(Documents))]
    public void Relative_links_in_the_docs_point_to_files(string document)
    {
        var path = RepoFile(document);
        var text = File.ReadAllText(path);
        // [text](target) and ![alt](target), outside code spans and blocks.
        var prose = Regex.Replace(Regex.Replace(text, "```.*?```", "", RegexOptions.Singleline), "`[^`\n]*`", "");
        var broken = new List<string>();
        foreach (Match m in Regex.Matches(prose, @"\]\(([^)\s]+)\)"))
        {
            var target = m.Groups[1].Value;
            if (target.StartsWith('#') || Regex.IsMatch(target, "^(https?|mailto):")) continue;
            var file = Path.Combine(Path.GetDirectoryName(path)!, Uri.UnescapeDataString(target.Split('#')[0]));
            if (!File.Exists(file) && !Directory.Exists(file)) broken.Add(target);
        }
        Assert.Empty(broken);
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

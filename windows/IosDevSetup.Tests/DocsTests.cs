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
        // Each command on its own line ("  build   Build the app..."), not just named somewhere.
        foreach (var command in CommandChannel.Commands)
            Assert.Matches(new Regex($@"^\s{{2}}{command}\s", RegexOptions.Multiline), CommandChannel.Usage);
        foreach (var option in CommandChannel.Options)
            Assert.Matches(new Regex($@"^\s{{2}}{option}\s", RegexOptions.Multiline), CommandChannel.Usage);
        foreach (var code in ExitCodes)
            Assert.Matches(new Regex($@"^\s+{code}\s", RegexOptions.Multiline), CommandChannel.Usage);
    }

    [Fact]
    public void Help_shows_the_call_that_captures_output_in_PowerShell() =>
        Assert.Contains("2>&1 | Out-String", CommandChannel.Usage);

    // An agent in PowerShell reads the top of the help; a plain call there prints nothing.
    [Fact]
    public void Help_shows_the_PowerShell_call_in_its_first_lines()
    {
        var lines = CommandChannel.Usage.Split('\n');
        var at = Array.FindIndex(lines, l => l.Contains("2>&1 | Out-String", StringComparison.Ordinal));
        Assert.InRange(at, 0, 14);
    }

    // "Run succeeded: The app is installed..." is exit 0, but the app isn't open.
    [Fact]
    public void Help_and_cli_doc_say_run_may_only_install()
    {
        Assert.Contains("The app is installed", CommandChannel.Usage);
        Assert.Contains("The app is installed", File.ReadAllText(RepoFile("docs/cli.md")));
    }

    [Fact]
    public void Help_fits_a_screen()
    {
        var lines = CommandChannel.Usage.Split('\n');
        Assert.True(lines.Length <= 100, $"{lines.Length} lines");
        Assert.All(lines, line => Assert.True(line.Length <= 100, $"{line.Length} characters: {line}"));
    }

    /// <summary>(key, command id) of each key in the user guide's "Keyboard shortcuts" table.</summary>
    private static List<(string Key, string Id)> GuideShortcuts()
    {
        var lines = File.ReadAllLines(RepoFile("docs/user-guide.md"));
        var start = Array.FindIndex(lines, l => l.StartsWith("## Keyboard shortcuts", StringComparison.Ordinal));
        Assert.True(start >= 0, "The guide has no \"## Keyboard shortcuts\" section.");
        var keys = new List<(string, string)>();
        foreach (var line in lines.Skip(start + 1).TakeWhile(l => !l.StartsWith("## ", StringComparison.Ordinal)))
            if (line.StartsWith('|') && line.Split('|') is { Length: > 4 } cells && cells[3].Trim().Trim('`') is var id)
                // `F5`, or `` Ctrl+` `` for a key that is itself a backtick.
                foreach (Match m in Regex.Matches(cells[1], "``\\s(.+?)\\s``|`([^`]+)`"))
                    keys.Add((m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, id));
        return keys;
    }

    [Fact]
    public void Guide_lists_every_built_in_shortcut()
    {
        var shortcuts = GuideShortcuts();
        foreach (var (key, id) in Keybindings.Defaults)
            Assert.Contains((key, id), shortcuts);
    }

    [Fact]
    public void Guide_lists_no_shortcut_that_isnt_built_in()
    {
        var defaults = Keybindings.Defaults.Select(d => (d.Key, d.Command)).ToHashSet();
        Assert.All(GuideShortcuts(), shortcut => Assert.Contains(shortcut, defaults));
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
            if (Regex.IsMatch(target, "^(https?|mailto):")) continue;
            var parts = target.Split('#');
            var file = parts[0] == "" ? path : Path.Combine(Path.GetDirectoryName(path)!, Uri.UnescapeDataString(parts[0]));
            if (!File.Exists(file) && !Directory.Exists(file)) broken.Add(target);
            else if (parts.Length > 1 && file.EndsWith(".md", StringComparison.Ordinal) && !Anchors(file).Contains(parts[1]))
                broken.Add(target);
        }
        Assert.Empty(broken);
    }

    /// <summary>GitHub's anchors for a Markdown file's headings.</summary>
    private static HashSet<string> Anchors(string file) =>
        File.ReadAllLines(file).Where(l => Regex.IsMatch(l, "^#{1,6} "))
            .Select(l => Regex.Replace(l.TrimStart('#').Trim().ToLowerInvariant(), @"[^\p{L}\p{N} _-]", "").Replace(' ', '-'))
            .ToHashSet();

    // A shell command an agent copies must work as written.
    [Theory]
    [MemberData(nameof(Documents))]
    public void Commands_in_the_docs_work_when_copied(string document)
    {
        var lines = File.ReadAllLines(RepoFile(document));
        // In bash, an unquoted C:\src loses its backslash.
        Assert.DoesNotContain(lines, l => Regex.IsMatch(l, @"^\$ .*\s[A-Za-z]:\\"));
        // A pipe escaped for a Markdown table is copied with its backslash.
        Assert.DoesNotContain(lines, l => l.Contains("\\| Out-String", StringComparison.Ordinal));
    }

    [Fact]
    public void Cli_doc_has_a_row_for_every_option()
    {
        var doc = File.ReadAllText(RepoFile("docs/cli.md"));
        foreach (var option in CommandChannel.Options)
            Assert.Matches(new Regex($@"^\| `{option}[ `]", RegexOptions.Multiline), doc);
    }

    // A command's own options (new's --bundle-id...): named in the help, with a row in cli.md.
    [Fact]
    public void Help_and_cli_doc_name_every_command_option()
    {
        var doc = File.ReadAllText(RepoFile("docs/cli.md"));
        foreach (var option in CommandSpecs.Ordered.SelectMany(spec => spec.Options.Keys).Distinct())
        {
            Assert.Matches(new Regex($@"{option}\b"), CommandChannel.Usage);
            Assert.Matches(new Regex($@"^\| `{option}[ `]", RegexOptions.Multiline), doc);
        }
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

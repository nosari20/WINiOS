using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>What iOSDevSetup.exe does with its arguments.</summary>
public class CommandArgsTests
{
    private const string Project = @"C:\src\MyApp";
    private static bool Exists(string path) => path == Project;

    [Theory]
    [InlineData(new string[0], CommandArgs.Window)]
    [InlineData(new[] { "build" }, CommandArgs.Command)]
    [InlineData(new[] { "run", "--project", Project }, CommandArgs.Command)]
    [InlineData(new[] { "--help" }, CommandArgs.Help)]
    [InlineData(new[] { "-h" }, CommandArgs.Help)]
    [InlineData(new[] { "/?" }, CommandArgs.Help)]
    [InlineData(new[] { Project }, CommandArgs.OpenFolder)]
    public void Arguments_are_classified(string[] args, CommandArgs expected) =>
        Assert.Equal(expected, CommandChannel.Classify(args, Exists));

    // An agent's typo must not look like success (exit 0) or start the window and wait for it.
    [Theory]
    [InlineData("Build")]
    [InlineData("tests")]
    [InlineData("help")]
    [InlineData("--project")]
    [InlineData(@"C:\src\MyAp")]
    public void Anything_else_is_an_unknown_command(string first) =>
        Assert.Equal(CommandArgs.Unknown, CommandChannel.Classify([first, "build"], Exists));

    [Fact]
    public void A_folder_followed_by_more_is_an_unknown_command() =>
        Assert.Equal(CommandArgs.Unknown, CommandChannel.Classify([Project, "build"], Exists));

    [Fact]
    public void A_missing_folder_alone_is_an_unknown_command() =>
        Assert.Equal(CommandArgs.Unknown, CommandChannel.Classify([@"C:\src\Nope"], Exists));

    [Fact]
    public void Options_default_to_the_current_folder_windows_paths_and_waiting()
    {
        var (options, error) = CommandChannel.ParseOptions([]);
        Assert.Null(error);
        Assert.Equal(new CommandOptions(null, WslPaths: false, Wait: true), options);
    }

    [Fact]
    public void Options_are_read()
    {
        var (options, error) = CommandChannel.ParseOptions(["--project", Project, "--paths", "wsl", "--no-wait"]);
        Assert.Null(error);
        Assert.Equal(new CommandOptions(Project, WslPaths: true, Wait: false), options);
    }

    [Fact]
    public void Paths_windows_is_accepted() =>
        Assert.False(CommandChannel.ParseOptions(["--paths", "windows"]).Options!.WslPaths);

    // "WSL" or "linux" used to give Windows paths without a word.
    [Theory]
    [InlineData("--paths", "WSL")]
    [InlineData("--paths", "linux")]
    [InlineData("--paths")]
    [InlineData("--project")]
    [InlineData("--verbose")]
    public void Bad_options_are_an_error(params string[] args)
    {
        var (options, error) = CommandChannel.ParseOptions(args);
        Assert.Null(options);
        Assert.Contains(args[^1], error);
    }
}

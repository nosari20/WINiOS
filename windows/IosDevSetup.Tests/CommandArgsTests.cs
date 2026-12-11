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
}

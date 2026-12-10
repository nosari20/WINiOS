using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class CommandChannelTests
{
    [Theory]
    [InlineData("build", true, true, 0)]
    [InlineData("build", true, false, 1)]
    [InlineData("build", false, false, 5)]
    [InlineData("build", false, true, 5)]   // the previous command's success says nothing about this one
    [InlineData("stop", false, false, 0)]
    public void The_exit_code_says_whether_the_command_ran_and_succeeded(string command, bool ran, bool succeeded, int expected) =>
        Assert.Equal(expected, CommandChannel.ExitCode(command, ran, succeeded));
}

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
    [InlineData("stop", false, false, 0)]   // nothing to stop, or a command cancelled
    [InlineData("stop", true, true, 0)]     // the app closed
    [InlineData("stop", true, false, 1)]    // closing the app failed
    public void The_exit_code_says_whether_the_command_ran_and_succeeded(string command, bool ran, bool succeeded, int expected) =>
        Assert.Equal(expected, CommandChannel.ExitCode(command, ran, succeeded));

    // --no-wait: 0 whatever the result, but a bad call (2) or busy (4) known before returning still counts.
    [Theory]
    [InlineData(null, 0)]   // still running
    [InlineData(0, 0)]
    [InlineData(1, 0)]      // a result, not a refusal: --no-wait doesn't report it
    [InlineData(5, 0)]
    [InlineData(3, 0)]
    [InlineData(2, 2)]      // e.g. run --managed-config with a missing file
    [InlineData(4, 4)]
    public void No_wait_answers_0_except_a_bad_call_or_busy(int? finished, int expected) =>
        Assert.Equal(expected, CommandChannel.NoWaitExitCode(finished));
}

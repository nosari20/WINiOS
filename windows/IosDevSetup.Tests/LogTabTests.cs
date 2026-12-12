using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>The Device log tab's Start/Stop button and status line, from who holds the stream.</summary>
public class LogTabTests
{
    [Theory]
    // tab holds, stream runs, a command-line launch holds, could start -> shows Stop, enabled
    [InlineData(false, false, false, true, false, true)]    // stopped: Start, when it can start
    [InlineData(false, false, false, false, false, false)]  // stopped, no device: Start, disabled
    [InlineData(true, true, false, true, true, true)]       // the tab's own stream: Stop
    [InlineData(true, true, true, true, true, true)]
    [InlineData(false, true, true, true, true, true)]       // only a command-line run/launch holds it: Stop drops that
    [InlineData(false, true, true, false, true, true)]      // ... even when the tab couldn't start one itself
    [InlineData(false, true, false, true, false, true)]     // only a following log command (it ends by itself): Start the tab's own
    [InlineData(false, true, false, false, false, false)]
    public void Shows_Stop_while_the_stream_runs_whoever_holds_it(bool tabHolds, bool streamRuns, bool launchHolds, bool canStart,
        bool stop, bool enabled)
    {
        var button = LogTab.Button(tabHolds, streamRuns, launchHolds, canStart);
        Assert.Equal(stop, button.Stop);
        Assert.Equal(enabled, button.Enabled);
    }

    [Theory]
    [InlineData(true, true, 0, "Streaming MyApp and its extensions")]
    [InlineData(false, true, 0, "Streaming MyApp and its extensions for the command line")]
    [InlineData(false, false, 12, "Stopped")]
    [InlineData(false, false, 0, "")]
    public void Says_who_streams(bool tabHolds, bool streamRuns, int lines, string expected)
    {
        Assert.Equal(expected, LogTab.Status(tabHolds, streamRuns, "MyApp and its extensions", lines));
    }
}

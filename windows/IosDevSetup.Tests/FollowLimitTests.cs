using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>run/launch --console: how long the command follows the app's output, and how it ends.</summary>
public class FollowLimitTests
{
    private static AgentRequest Request(params string[] args) =>
        AgentRequest.Parse("launch", args).Request ?? throw new InvalidOperationException(AgentRequest.Parse("launch", args).Error);

    [Fact]
    public void Default_for_is_used_without_options()
    {
        Assert.Equal(TimeSpan.FromSeconds(60), new FollowLimit(null, null, TimeSpan.FromSeconds(60)).Deadline);
        Assert.Equal(TimeSpan.FromSeconds(60), FollowLimit.FromRequest(Request("--console"))!.Deadline);
        Assert.Equal(TimeSpan.FromSeconds(5), FollowLimit.FromRequest(Request("--console", "--for", "5s"))!.Deadline);
        // --until alone: until the text, the app's end, or the longest duration (every follow ends by itself).
        Assert.Equal(Durations.Max, FollowLimit.FromRequest(Request("--console", "--until", "ready"))!.Deadline);
        Assert.Null(FollowLimit.FromRequest(Request()));
    }

    [Fact]
    public void Until_matches_part_of_a_line()
    {
        var limit = new FollowLimit(null, "ready", FollowLimit.DefaultFor);
        Assert.True(limit.Matches("App is ready now"));
        Assert.False(limit.Matches("App is Ready now"));   // ordinal
        Assert.False(new FollowLimit(null, null, FollowLimit.DefaultFor).Matches("ready"));
    }

    [Fact]
    public void Ended_texts()
    {
        Assert.Equal("Stopped following after 60 s. The app is still running.",
            FollowLimit.Ended(FollowEnd.TimeUp, TimeSpan.FromSeconds(60), null));
        Assert.Equal("Stopped following after 1.5 s. The app is still running.",
            FollowLimit.Ended(FollowEnd.TimeUp, TimeSpan.FromMilliseconds(1500), null));
        Assert.Equal("Stopped following: saw \"ready\". The app is still running.",
            FollowLimit.Ended(FollowEnd.SawText, TimeSpan.FromSeconds(3), "ready"));
        Assert.Equal("Detached in the window. The app is still running.",
            FollowLimit.Ended(FollowEnd.Detached, TimeSpan.FromSeconds(3), null));
        Assert.Equal("Taken over by a command-line launch.",
            FollowLimit.Ended(FollowEnd.TakenOver, TimeSpan.FromSeconds(3), null));
        Assert.Equal("Taken over by a command-line launch.", FollowLimit.TakenOverText);
    }

    [Fact]
    public void Follow_ends_when_the_app_quits()
    {
        Assert.Equal("App quit.", FollowLimit.Ended(FollowEnd.AppQuit, TimeSpan.FromSeconds(3), null));
        Assert.Equal("App crashed: EXC_BREAKPOINT at ContentView.swift:12",
            FollowLimit.Ended(FollowEnd.AppCrashed, TimeSpan.FromSeconds(3), null, "EXC_BREAKPOINT at ContentView.swift:12"));
        Assert.Equal(1, FollowLimit.ExitCode(FollowEnd.AppCrashed));
        foreach (var end in new[] { FollowEnd.AppQuit, FollowEnd.SawText, FollowEnd.TimeUp, FollowEnd.Detached, FollowEnd.TakenOver })
            Assert.Equal(0, FollowLimit.ExitCode(end));
    }

    [Fact]
    public void Crash_detail_names_the_exception_and_the_source_line()
    {
        var crash = new CrashReport
        {
            ExceptionType = "EXC_BREAKPOINT", Signal = "SIGTRAP",
            CrashedThread = [new CrashFrame { Image = "MyApp", IsAppImage = true, Symbol = "ContentView.body.getter", File = "/mnt/c/src/MyApp/Sources/MyApp/ContentView.swift", Line = 12 }],
        };
        Assert.Equal("EXC_BREAKPOINT at ContentView.swift:12", FollowLimit.CrashDetail(crash));

        var unsymbolicated = new CrashReport { Signal = "SIGSEGV", CrashedThread = [new CrashFrame { Image = "MyApp", IsAppImage = true, ImageOffset = 0x1234 }] };
        Assert.Equal("SIGSEGV in MyApp + 0x1234", FollowLimit.CrashDetail(unsymbolicated));
        Assert.Equal("Crash", FollowLimit.CrashDetail(new CrashReport()));
    }

    [Fact]
    public void Durations_over_an_hour_are_refused()
    {
        Assert.NotNull(FollowLimit.RequestError(Request("--console", "--for", "2h")));
        Assert.NotNull(FollowLimit.RequestError(Request("--console", "--for", "61m")));
        Assert.NotNull(FollowLimit.RequestError(Request("--console", "--for", "soon")));
        Assert.Null(FollowLimit.RequestError(Request("--console", "--for", "60m")));
    }

    [Fact]
    public void For_and_until_need_the_console()
    {
        Assert.Equal("--for needs --console.", FollowLimit.RequestError(Request("--for", "5s")));
        Assert.Equal("--until needs --console.", FollowLimit.RequestError(Request("--until", "ready")));
        Assert.Equal("--until needs a text.", FollowLimit.RequestError(Request("--console", "--until", "")));
        Assert.Equal("--console needs to wait: leave out --no-wait.", FollowLimit.RequestError(Request("--console", "--no-wait")));
        Assert.Null(FollowLimit.RequestError(Request("--console", "--for", "5s", "--until", "ready")));
        Assert.Null(FollowLimit.RequestError(Request("--no-wait")));
        Assert.NotNull(AgentRequest.Parse("run", ["--console", "--for", "30s", "--until", "x"]).Request);
    }

    [Fact]
    public async Task Follower_prints_lines_and_ends_at_the_text()
    {
        var printed = new List<string>();
        var follower = new ConsoleFollower(new FollowLimit(null, "3", FollowLimit.DefaultFor), printed.Add);
        follower.OnLine("1");
        follower.OnLine("line 3");
        follower.OnLine("4");   // after the end: not printed
        var (end, detail) = await follower.WaitAsync(CancellationToken.None);
        Assert.Equal(FollowEnd.SawText, end);
        Assert.Null(detail);
        Assert.Equal(["1", "line 3"], printed);
    }

    [Fact]
    public async Task Follower_ends_when_the_time_is_up()
    {
        var follower = new ConsoleFollower(new FollowLimit(TimeSpan.FromMilliseconds(50), null, FollowLimit.DefaultFor), _ => { });
        Assert.Equal(FollowEnd.TimeUp, (await follower.WaitAsync(CancellationToken.None)).End);
    }

    [Fact]
    public async Task Follower_keeps_the_first_end()
    {
        var follower = new ConsoleFollower(new FollowLimit(null, null, FollowLimit.DefaultFor), _ => { });
        follower.End(FollowEnd.AppCrashed, "SIGABRT");
        follower.End(FollowEnd.TakenOver);
        Assert.Equal((FollowEnd.AppCrashed, "SIGABRT"), await follower.WaitAsync(CancellationToken.None));
        Assert.True(follower.IsDone);
    }

    [Fact]
    public async Task Follower_detaches_when_the_client_goes_away()
    {
        using var gone = new CancellationTokenSource();
        var follower = new ConsoleFollower(new FollowLimit(null, null, FollowLimit.DefaultFor), _ => { });
        var waiting = follower.WaitAsync(gone.Token);
        gone.Cancel();
        Assert.Equal(FollowEnd.Detached, (await waiting).End);
    }
}

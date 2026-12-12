using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>One console launch: its output, and how its own follower (never another launch's) hears the end.</summary>
public class ConsoleSessionTests
{
    private static ConsoleFollower Follower(List<string>? printed = null) =>
        new(new FollowLimit(null, null, FollowLimit.DefaultFor), line => printed?.Add(line));

    [Fact]
    public void Reads_the_launchers_markers_and_forwards_the_apps_lines()
    {
        var printed = new List<string>();
        using var session = new ConsoleSession(Follower(printed));
        Assert.Equal(SessionOutput.Line, session.Read("starting"));
        Assert.False(session.Opened);
        Assert.Equal(SessionOutput.Opened, session.Read("@@pid 812 MyApp"));
        Assert.True(session.Opened);
        Assert.Equal(812, session.Pid);
        Assert.Equal(SessionOutput.Line, session.Read("tick 1"));
        Assert.Equal(SessionOutput.Exited, session.Read("@@exited 812"));
        Assert.True(session.Quit);
        Assert.Equal("tick 1", session.Last);
        Assert.Equal(["starting", "tick 1"], printed);
    }

    [Theory]
    [InlineData(true, false, false, null, FollowEnd.AppQuit)]
    [InlineData(true, false, false, "SIGABRT", FollowEnd.AppCrashed)]
    [InlineData(false, true, false, null, FollowEnd.Detached)]
    [InlineData(true, true, false, null, FollowEnd.Detached)]     // exited while detaching: Detach wins
    [InlineData(false, true, true, null, FollowEnd.TakenOver)]
    public async Task Finish_tells_the_follower_how_it_ended(bool exited, bool detaching, bool takenOver, string? crash, FollowEnd expected)
    {
        var follower = Follower();
        using var session = new ConsoleSession(follower);
        session.Read("@@pid 1 MyApp");
        if (exited) session.Read("@@exited 1");
        if (takenOver) session.TakeOver(); else if (detaching) session.Detach();
        session.Finish(crash);
        var (end, detail) = await follower.WaitAsync(CancellationToken.None);
        Assert.Equal(expected, end);
        Assert.Equal(crash, detail);
    }

    [Fact]
    public void A_launch_that_never_opened_tells_its_follower_nothing()
    {
        var follower = Follower();
        using var session = new ConsoleSession(follower);
        session.Read("Error: not installed");
        session.Finish(null);
        Assert.False(follower.IsDone);
    }

    [Fact]
    public async Task An_old_session_ending_late_never_touches_the_new_follower()
    {
        var oldPrinted = new List<string>();
        var newPrinted = new List<string>();
        var oldFollower = Follower(oldPrinted);
        var newFollower = Follower(newPrinted);
        using var old = new ConsoleSession(oldFollower);
        old.Read("@@pid 1 MyApp");
        old.TakeOver();
        using var next = new ConsoleSession(newFollower);
        next.Read("@@pid 2 MyApp");
        old.Read("tick 9");          // the old process still draining
        next.Read("args: -crash");
        old.Finish(null);            // ends after the new one started
        Assert.Equal(FollowEnd.TakenOver, (await oldFollower.WaitAsync(CancellationToken.None)).End);
        Assert.False(newFollower.IsDone);
        Assert.Equal(["args: -crash"], newPrinted);
        next.Read("@@exited 2");
        next.Finish("EXC_BREAKPOINT at main.swift:3");
        Assert.Equal(FollowEnd.AppCrashed, (await newFollower.WaitAsync(CancellationToken.None)).End);
    }

    [Fact]
    public void Detach_cancels_the_launch()
    {
        using var session = new ConsoleSession(null);
        Assert.False(session.Token.IsCancellationRequested);
        session.Detach();
        Assert.True(session.Token.IsCancellationRequested);
        session.Finish(null);   // no follower: nothing to tell
    }

    [Fact]
    public void Remembers_when_the_app_opened()
    {
        using var session = new ConsoleSession(null);
        Assert.Null(session.OpenedAt);
        var before = DateTime.UtcNow;
        session.Read("@@pid 7 MyApp");
        Assert.InRange(session.OpenedAt!.Value, before, DateTime.UtcNow);
    }

    // The app quit while its console was attached: a crash lookup, unless this window closed it since it opened
    // (close-app, stop, or run closing it to install again), whatever command runs meanwhile.
    [Theory]
    [InlineData(null, true)]        // never closed from here: a build running meanwhile changes nothing
    [InlineData(-60, true)]         // closed from here before this launch: not this app's end
    [InlineData(0, false)]          // closed the moment it opened
    [InlineData(5, false)]          // close-app, stop, or run's close before installing
    public void Looks_for_a_crash_unless_this_window_closed_the_app(int? closedSecondsAfterOpen, bool looks)
    {
        var opened = new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);
        DateTime? closed = closedSecondsAfterOpen is { } s ? opened.AddSeconds(s) : null;
        Assert.Equal(looks, ConsoleSession.LooksForCrash(opened, closed));
    }

    [Fact]
    public void Looks_for_a_crash_when_the_open_time_is_unknown()
    {
        Assert.True(ConsoleSession.LooksForCrash(null, null));
        Assert.True(ConsoleSession.LooksForCrash(null, DateTime.UtcNow));
    }
}

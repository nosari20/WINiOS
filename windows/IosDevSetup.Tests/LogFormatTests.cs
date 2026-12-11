using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>The log command: its line format, its filter, its options, the stream's holders and the follow's tail.</summary>
public class LogFormatTests
{
    private static AgentRequest Request(params string[] args) =>
        AgentRequest.Parse("log", args).Request ?? throw new InvalidOperationException(AgentRequest.Parse("log", args).Error);

    private static LogEntry Entry(string process, LogLevel level = LogLevel.Default, string message = "hello", string? subsystem = null) =>
        new("2026-12-10 09:38:14.748617", process, subsystem, 412, level, message);

    // ----- the line -----

    [Fact]
    public void Line_format()
    {
        Assert.Equal("09:38:14.748 NOTICE MyApp[412] SwiftUI: Loaded 12 items",
            LogFormat.Line(new LogEntry("2026-12-10 09:38:14.748617", "MyApp", "SwiftUI", 412, LogLevel.Default, "Loaded 12 items")));
        // No subsystem (or the process itself): left out.
        Assert.Equal("09:38:14.748 ERROR MyApp[412] Save failed",
            LogFormat.Line(new LogEntry("2026-12-10 09:38:14.748617", "MyApp", null, 412, LogLevel.Error, "Save failed")));
        Assert.Equal("09:38:14.748 INFO MyApp[412] ready",
            LogFormat.Line(new LogEntry("2026-12-10 09:38:14.748617", "MyApp", "MyApp", 412, LogLevel.Info, "ready")));
        // idevicesyslog has no fraction.
        Assert.Equal("09:38:14 DEBUG MyApp[7] x", LogFormat.Line(new LogEntry("Dec 10 09:38:14", "MyApp", null, 7, LogLevel.Debug, "x")));
        Assert.Equal("09:38:14 FAULT MyApp[7] x", LogFormat.Line(new LogEntry("Dec 10 09:38:14", "MyApp", null, 7, LogLevel.Fault, "x")));
        // A line that isn't a log entry (the tool's own output): as it is.
        Assert.Equal("[connected:0000]", LogFormat.Line(new LogEntry("", "", null, 0, LogLevel.Unknown, "[connected:0000]")));
    }

    [Fact]
    public void Multi_line_messages_are_indented()
    {
        var parser = new LogLineParser();
        var entry = parser.Feed("2026-12-10 09:38:14.748617 MyApp{MyApp}[412] <NOTICE>: first").Entry!;
        parser.Feed("second");
        parser.Feed("");
        parser.Feed("  fourth");
        // Each continuation line indented by 4 (a blank one stays blank).
        Assert.Equal("09:38:14.748 NOTICE MyApp[412] first\n    second\n\n      fourth", LogFormat.Line(entry));
    }

    // ----- the filter -----

    [Fact]
    public void Default_level_hides_debug()
    {
        var filter = LogFormat.Filter("MyApp", null, null, allProcesses: false);
        Assert.False(filter.Matches(Entry("MyApp", LogLevel.Debug)));
        Assert.True(filter.Matches(Entry("MyApp", LogLevel.Info)));
        Assert.True(filter.Matches(Entry("MyApp", LogLevel.Fault)));
        Assert.True(LogFormat.Filter("MyApp", "debug", null, false).Matches(Entry("MyApp", LogLevel.Debug)));
        var errors = LogFormat.Filter("MyApp", "error", null, false);
        Assert.False(errors.Matches(Entry("MyApp", LogLevel.Default)));
        Assert.True(errors.Matches(Entry("MyApp", LogLevel.Error)));
        Assert.True(errors.Matches(Entry("MyApp", LogLevel.Fault)));
        Assert.False(LogFormat.Filter("MyApp", "notice", null, false).Matches(Entry("MyApp", LogLevel.Info)));
    }

    [Fact]
    public void Grep_is_case_insensitive()
    {
        var filter = LogFormat.Filter("MyApp", null, "loaded", false);
        Assert.True(filter.Matches(Entry("MyApp", message: "LOADED 12 items")));
        Assert.False(filter.Matches(Entry("MyApp", message: "Saved")));
        // A leading "!" is text like any other here (the window's search box excludes with it).
        Assert.True(LogFormat.Filter("MyApp", null, "!x", false).Matches(Entry("MyApp", message: "a !X b")));
    }

    [Fact]
    public void App_filter_matches_extensions()
    {
        var filter = LogFormat.Filter("MyApp", null, null, false);
        Assert.True(filter.Matches(Entry("MyApp")));
        Assert.True(filter.Matches(Entry("MyAppWidget")));
        Assert.False(filter.Matches(Entry("SpringBoard")));
        Assert.True(LogFormat.Filter("MyApp", null, null, allProcesses: true).Matches(Entry("SpringBoard")));
        Assert.True(LogFormat.Filter(null, null, null, allProcesses: true).Matches(Entry("SpringBoard")));
    }

    // ----- the options -----

    [Fact]
    public void Request_errors()
    {
        Assert.Null(LogFormat.RequestError(Request()));
        Assert.Null(LogFormat.RequestError(Request("--level", "fault", "--grep", "x", "--all-processes", "--for", "5s", "--until", "ready")));
        Assert.Equal("Unknown value for --level: warn (debug, info, notice, error or fault).", LogFormat.RequestError(Request("--level", "warn")));
        Assert.Contains("--for 5 minutes", LogFormat.RequestError(Request("--for", "5 minutes")));
        Assert.Equal("--until needs a text.", LogFormat.RequestError(Request("--until", "")));
        Assert.Equal("--grep needs a text.", LogFormat.RequestError(Request("--grep", "")));
        Assert.Equal("--for needs to wait: leave out --no-wait.", LogFormat.RequestError(Request("--for", "5s", "--no-wait")));
        Assert.Equal("--until needs to wait: leave out --no-wait.", LogFormat.RequestError(Request("--until", "x", "--no-wait")));
        Assert.Null(LogFormat.RequestError(Request("--no-wait")));
    }

    [Fact]
    public void Follow_only_when_asked_or_when_the_stream_starts()
    {
        Assert.Null(LogFormat.Follow(Request(), streamRunning: true));
        Assert.Equal(TimeSpan.FromSeconds(10), LogFormat.Follow(Request(), streamRunning: false)!.Deadline);
        Assert.Equal(TimeSpan.FromSeconds(5), LogFormat.Follow(Request("--for", "5s"), streamRunning: true)!.Deadline);
        var until = LogFormat.Follow(Request("--until", "ready"), streamRunning: true)!;
        Assert.Equal(Durations.Max, until.Deadline);
        Assert.True(until.Matches("09:38:14.748 NOTICE MyApp[1] ready"));
    }

    [Fact]
    public void Result_line() => Assert.Equal("3 log lines.", LogFormat.Result(3));

    [Fact]
    public void Log_is_any_time_and_never_switches_the_project()
    {
        var spec = CommandSpecs.All["log"];
        Assert.False(spec.OneAtATime);
        Assert.False(spec.OpensProject);
    }

    // ----- the stream's holders -----

    [Fact]
    public void Holders_choose_the_stream_filter()
    {
        var holds = new LogHolds();
        Assert.False(holds.Held);
        var view = holds.Add("MyApp");
        Assert.True(holds.Held);
        Assert.Equal("MyApp", holds.Filter);
        var launch = holds.Add("OtherApp");
        Assert.Equal("OtherApp", holds.Filter);   // the most recent holder's app
        var all = holds.Add(null);
        Assert.Null(holds.Filter);                // any holder of all processes: all
        Assert.True(holds.Remove(all));
        Assert.Equal("OtherApp", holds.Filter);
        Assert.False(holds.Remove(all));          // once
        Assert.True(holds.Remove(launch));
        Assert.Equal("MyApp", holds.Filter);
        Assert.True(holds.Remove(view));
        Assert.False(holds.Held);
        Assert.Null(holds.Filter);
    }

    // ----- the follow's tail -----

    private static LogEntry Added(LogBuffer buffer, string process, string message = "m")
    {
        var e = Entry(process, message: message);
        buffer.Add(e);
        return e;
    }

    [Fact]
    public void Tail_holds_the_newest_entry_back_until_the_next_or_a_quiet_moment()
    {
        var buffer = new LogBuffer();
        var shown = new List<string>();
        var tail = new LogTail(LogFormat.Filter("MyApp", null, null, false), e => shown.Add(e.Message));
        tail.Start(0);
        var first = Added(buffer, "MyApp", "one");
        tail.OnEntry(first, now: 1000);
        Assert.Empty(shown);                 // it may still grow
        tail.OnEntry(Added(buffer, "SpringBoard"), now: 1010);
        Assert.Equal(["one"], shown);
        tail.OnEntry(Added(buffer, "MyAppWidget", "two"), now: 1020);
        tail.Flush(now: 1100, quietMs: 200);
        Assert.Equal(["one"], shown);        // the SpringBoard line went by unprinted; "two" is still new
        tail.Flush(now: 1220, quietMs: 200);
        Assert.Equal(["one", "two"], shown);
        tail.Flush(now: 2000, quietMs: 200);
        Assert.Equal(["one", "two"], shown); // once
    }

    [Fact]
    public void Tail_skips_entries_already_printed_from_the_buffer()
    {
        var buffer = new LogBuffer();
        var shown = new List<string>();
        var tail = new LogTail(LogFormat.Filter(null, null, null, true), e => shown.Add(e.Message));
        var early = Added(buffer, "A", "early");     // arrives before the buffer is printed: printed from there
        tail.OnEntry(early, now: 0);
        var later = Added(buffer, "A", "later");     // after the buffer was read, before Start
        tail.OnEntry(later, now: 0);
        tail.Start(early.Id);
        tail.OnEntry(Added(buffer, "A", "last"), now: 0);
        Assert.Equal(["later"], shown);
    }
    // ----- fix round 1 -----

    [Fact]
    public void A_running_stream_covers_a_request_only_when_it_reads_that_app()
    {
        Assert.False(LogFormat.Covers(streamRunning: false, streamApp: null, requestApp: "MyApp"));
        Assert.True(LogFormat.Covers(true, null, "MyApp"));          // all processes covers any app
        Assert.True(LogFormat.Covers(true, null, null));
        Assert.True(LogFormat.Covers(true, "MyApp", "MyApp"));
        Assert.True(LogFormat.Covers(true, "MyApp", "MyAppWidget")); // the stream reads MyApp's extensions too
        Assert.False(LogFormat.Covers(true, "OtherApp", "MyApp"));   // another project's app
        Assert.False(LogFormat.Covers(true, "MyApp", null));         // --all-processes needs every process
    }

    [Fact]
    public void A_stream_for_another_app_counts_as_not_running_for_the_follow()
    {
        var covered = LogFormat.Covers(true, "OtherApp", "MyApp");
        Assert.Equal(LogFormat.DefaultFollow, LogFormat.Follow(Request(), covered)!.Deadline);
    }

    [Fact]
    public void Releasing_the_launch_hold_keeps_a_following_command_holding()
    {
        var holds = new LogHolds();
        var follow = holds.Add("MyApp");
        var launch = holds.Add("MyApp");
        holds.Remove(launch);   // the tab's Stop drops the launch hold
        Assert.True(holds.Held);
        Assert.Equal("MyApp", holds.Filter);
        holds.Remove(follow);
        Assert.False(holds.Held);
    }

    [Fact]
    public void Tail_flush_all_prints_the_held_back_entry_once()
    {
        var buffer = new LogBuffer();
        var shown = new List<string>();
        var tail = new LogTail(LogFormat.Filter(null, null, null, true), e => shown.Add(e.Message));
        tail.Start(0);
        tail.OnEntry(Added(buffer, "A", "last"), now: 0);
        Assert.Empty(shown);
        tail.FlushAll();
        tail.FlushAll();
        Assert.Equal(["last"], shown);
    }

    [Fact]
    public async Task The_follower_flushes_before_time_is_up_but_not_when_the_client_is_gone()
    {
        var lines = new List<string>();
        ConsoleFollower? follower = null;
        follower = new ConsoleFollower(new FollowLimit(TimeSpan.FromMilliseconds(20), null, LogFormat.DefaultFollow), lines.Add,
            beforeTimeUp: () => follower!.OnLine("held back"));
        var (end, _) = await follower.WaitAsync(CancellationToken.None);
        Assert.Equal(FollowEnd.TimeUp, end);
        Assert.Equal(["held back"], lines);

        var gone = new List<string>();
        using var cts = new CancellationTokenSource();
        ConsoleFollower? second = null;
        second = new ConsoleFollower(new FollowLimit(TimeSpan.FromSeconds(30), null, LogFormat.DefaultFollow), gone.Add,
            beforeTimeUp: () => second!.OnLine("held back"));
        var wait = second.WaitAsync(cts.Token);
        cts.Cancel();
        Assert.Equal(FollowEnd.Detached, (await wait).End);
        Assert.Empty(gone);
    }
}

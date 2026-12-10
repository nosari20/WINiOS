using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class LogParsingTests
{
    // `pymobiledevice3 syslog live` on an iPad (iOS 26) while ScreenCast was broadcasting, plus ERROR, FAULT, a
    // line without an image, a multi-line message and a time without fraction, which that capture didn't have.
    private static readonly string[] Pymobiledevice3Stream =
    [
        "2026-12-10 10:31:04.424197 audiomxd{AudioToolbox}[112] <DEBUG>:      AudioQueueObject.cpp:7745  ConvertInput: bufid 1034 0x0/0x1000 bytes, 0/1024 packets, mNumPacketDescriptions=0",
        "2026-12-10 10:31:04.425202 ScreenCastBroadcast{libxpc.dylib}[987] <DEBUG>: [0x106266d40] 'processPayload:completion:': Transaction created",
        "2026-12-10 10:31:04.425281 ScreenCastBroadcast{ReplayKit}[987] <NOTICE>:  [INFO] -[RPBroadcastSampleHandler _processPayloadWithAudioSample:type:]:180 Broadcast extension received audio payload from replayd",
        "2026-12-10 10:31:04.448456 replayd{replayd}[452] <NOTICE>:  [INFO] -[RPSystemBroadcastSession processSampleBuffer:transformFlags:]:613 processing sample buffer for streaming",
        "2026-12-10 10:31:04.491579 kernel{AppleIISController}[0] <DEBUG>: mca1a:AppleARMIISController::completeIISCommand:381: this <decode: bad range for [%p] got [offs:47 len:0 within:0]>",
        "2026-12-10 10:31:04.538739 bluetoothd{bluetoothd}[99] <INFO>: decryptProximityPairingPayload device:<private> address:<private>",
        "2026-12-10 10:31:04.548934 locationd{locationd}[78] <INFO>: {\"msg\":\"processAdvertisementCache with last location\", \"geotaggingEngine\":\"CLGeotaggingEngine\"}",
        "2026-12-10 10:31:05.001200 ScreenCast{ScreenCast}[990] <ERROR>: Upload failed: The request timed out.",
        "2026-12-10 10:31:05.002000 ScreenCast{ScreenCast}[990] <FAULT>: Unexpected state",
        "2026-12-10 10:31:05.003100 ScreenCast[990] <NOTICE>: Session summary:",
        "  frames: 120",
        "",
        "  dropped: 0",
        "2026-12-10 10:31:06 ScreenCast{SwiftUI}[990] <NOTICE>: Python prints no fraction for .000000",
    ];

    // `idevicesyslog --no-colors` from the same iPad (no device name: idevicesyslog leaves it out unless asked),
    // plus a padded day and a multi-line message.
    private static readonly string[] IdevicesyslogStream =
    [
        "[connected]",
        "Dec 10 10:31:05 replayd[452] <Notice>:  [INFO] -[RPSystemBroadcastSession processSampleBuffer:transformFlags:]:613 processing sample buffer for streaming",
        "Dec 10 10:31:05 replayd(MediaToolbox)[452] <Notice>: <<<< FigVirtualDisplayProcessor >>>><private> fvdp_statsReport: stats/sec: | Submits 21 | Encodes 21 | EncDrops  0",
        "Dec 10 10:31:05 ScreenCastBroadcast(ReplayKit)[987] <Notice>:  [INFO] -[RPBroadcastSampleHandler _processPayloadWithVideoSample:]:150 Broadcast extension received video payload from replayd",
        "Dec 10 10:31:05 kernel()[0] <Notice>: IO80211ControllerMonitor::setAMPDUstat unhandled kAMPDUStat_ type 14",
        "Dec 10 10:31:05 wifid(WiFiPolicy)[56] <Error>: LQM-WiFi: WME RX MPDUs (rxPER 0 %) in tids 0:16, 1:0, 2:0, 3:0, 4:0, 5:0, 6:0, 7:0",
        "Dec 10 10:31:05 backboardd(CoreBrightness)[72] <Notice>: ALS event with orientation 6 discarded by color filter.",
        "Dec 10 10:31:06 watchdogd[64] <Notice>: 47234304895000: <private>",
        "Dec  1 09:05:03 ScreenCast(ScreenCast)[990] <Error>: Decoding failed:",
        "keyNotFound(\"width\")",
        "[disconnected]",
    ];

    private static List<LogEntry> FeedAll(IEnumerable<string> lines)
    {
        var parser = new LogLineParser();
        var entries = new List<LogEntry>();
        foreach (var line in lines)
        {
            var result = parser.Feed(line);
            if (result.IsNew) entries.Add(result.Entry!);
        }
        return entries;
    }

    private static LogEntry Entry(string process, LogLevel level = LogLevel.Default, string message = "hello", string? subsystem = null) =>
        new("Dec 10 10:31:05", process, subsystem, 1, level, message);

    // ----- Parse: pymobiledevice3 -----

    [Fact]
    public void Pymobiledevice3_line_with_image()
    {
        var e = new LogLineParser().Parse(Pymobiledevice3Stream[2])!;

        Assert.Equal("2026-12-10 10:31:04.425281", e.Time);
        Assert.Equal("ScreenCastBroadcast", e.Process);
        Assert.Equal("ReplayKit", e.Subsystem);
        Assert.Equal(987, e.Pid);
        Assert.Equal(LogLevel.Default, e.Level);
        Assert.Equal("[INFO] -[RPBroadcastSampleHandler _processPayloadWithAudioSample:type:]:180 Broadcast extension received audio payload from replayd", e.Message);
        Assert.Equal(Pymobiledevice3Stream[2], e.Raw);
        Assert.Equal(1, e.LineCount);
        Assert.Equal(0, e.Id);
    }

    [Fact]
    public void Pymobiledevice3_line_without_image()
    {
        var e = new LogLineParser().Parse("2026-12-10 10:31:05.003100 ScreenCast[990] <NOTICE>: Session summary:")!;

        Assert.Equal("ScreenCast", e.Process);
        Assert.Null(e.Subsystem);
        Assert.Equal(990, e.Pid);
        Assert.Equal("Session summary:", e.Message);
    }

    [Fact]
    public void Pymobiledevice3_kernel_dylib_and_json_lines()
    {
        var parser = new LogLineParser();

        var kernel = parser.Parse(Pymobiledevice3Stream[4])!;
        Assert.Equal(("kernel", "AppleIISController", 0, LogLevel.Debug), (kernel.Process, kernel.Subsystem, kernel.Pid, kernel.Level));

        var xpc = parser.Parse(Pymobiledevice3Stream[1])!;
        Assert.Equal("libxpc.dylib", xpc.Subsystem);
        Assert.Equal("[0x106266d40] 'processPayload:completion:': Transaction created", xpc.Message);

        var json = parser.Parse(Pymobiledevice3Stream[6])!;
        Assert.Equal(LogLevel.Info, json.Level);
        Assert.StartsWith("{\"msg\":", json.Message);
    }

    [Theory]
    [InlineData("2026-12-10 10:31:06 ScreenCast{SwiftUI}[990] <NOTICE>: x", "2026-12-10 10:31:06")]
    [InlineData("2026-12-10 10:31:06.5+01:00 ScreenCast{SwiftUI}[990] <NOTICE>: x", "2026-12-10 10:31:06.5+01:00")]
    public void Pymobiledevice3_times_without_fraction_or_with_offset(string line, string time)
    {
        var e = new LogLineParser().Parse(line)!;
        Assert.Equal(time, e.Time);
        Assert.Equal("SwiftUI", e.Subsystem);
        Assert.Equal("x", e.Message);
    }

    [Theory]
    [InlineData("DEBUG", LogLevel.Debug)]
    [InlineData("INFO", LogLevel.Info)]
    [InlineData("NOTICE", LogLevel.Default)]
    [InlineData("DEFAULT", LogLevel.Default)]
    [InlineData("USER_ACTION", LogLevel.Default)]
    [InlineData("ERROR", LogLevel.Error)]
    [InlineData("FAULT", LogLevel.Fault)]
    [InlineData("SOMETHING", LogLevel.Unknown)]
    public void Pymobiledevice3_levels(string printed, LogLevel level)
    {
        var e = new LogLineParser().Parse($"2026-12-10 10:31:05.001200 ScreenCast{{ScreenCast}}[990] <{printed}>: message")!;
        Assert.Equal(level, e.Level);
        Assert.Equal("message", e.Message);
    }

    // ----- Parse: idevicesyslog -----

    [Fact]
    public void Idevicesyslog_line_with_image()
    {
        var e = new LogLineParser().Parse(IdevicesyslogStream[3])!;

        Assert.Equal("Dec 10 10:31:05", e.Time);
        Assert.Equal("ScreenCastBroadcast", e.Process);
        Assert.Equal("ReplayKit", e.Subsystem);
        Assert.Equal(987, e.Pid);
        Assert.Equal(LogLevel.Default, e.Level);
        Assert.Equal("[INFO] -[RPBroadcastSampleHandler _processPayloadWithVideoSample:]:150 Broadcast extension received video payload from replayd", e.Message);
        Assert.Equal(IdevicesyslogStream[3], e.Raw);
    }

    [Fact]
    public void Idevicesyslog_without_image_and_empty_parentheses()
    {
        var parser = new LogLineParser();

        var replayd = parser.Parse(IdevicesyslogStream[1])!;
        Assert.Equal(("replayd", (string?)null, 452), (replayd.Process, replayd.Subsystem, replayd.Pid));

        var kernel = parser.Parse(IdevicesyslogStream[4])!;
        Assert.Equal(("kernel", (string?)null, 0), (kernel.Process, kernel.Subsystem, kernel.Pid));
        Assert.Equal("IO80211ControllerMonitor::setAMPDUstat unhandled kAMPDUStat_ type 14", kernel.Message);
    }

    [Fact]
    public void Idevicesyslog_error_and_padded_day()
    {
        var parser = new LogLineParser();

        var wifi = parser.Parse(IdevicesyslogStream[5])!;
        Assert.Equal(("wifid", "WiFiPolicy", LogLevel.Error), (wifi.Process, wifi.Subsystem, wifi.Level));

        var padded = parser.Parse("Dec  1 09:05:03 ScreenCast(ScreenCast)[990] <Error>: Decoding failed:")!;
        Assert.Equal("Dec  1 09:05:03", padded.Time);
        Assert.Equal("ScreenCast", padded.Process);
    }

    [Theory]
    [InlineData("Debug", LogLevel.Debug)]
    [InlineData("Info", LogLevel.Info)]
    [InlineData("Notice", LogLevel.Default)]
    [InlineData("Default", LogLevel.Default)]
    [InlineData("Warning", LogLevel.Error)]
    [InlineData("Error", LogLevel.Error)]
    [InlineData("Fault", LogLevel.Fault)]
    [InlineData("Critical", LogLevel.Fault)]
    [InlineData("Whatever", LogLevel.Unknown)]
    public void Idevicesyslog_levels(string printed, LogLevel level)
    {
        var e = new LogLineParser().Parse($"Dec 10 10:31:05 ScreenCast(ScreenCast)[990] <{printed}>: message")!;
        Assert.Equal(level, e.Level);
        Assert.Equal("message", e.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[connected]")]
    [InlineData("  frames: 120")]
    [InlineData("keyNotFound(\"width\")")]
    [InlineData("Traceback (most recent call last):")]
    [InlineData("2026-12-10 10:31:05.001200 no pid here <ERROR>: x")]
    [InlineData("Dec 10 10:31:05 no level[1]: x")]
    public void Lines_that_are_not_entries_parse_to_null(string line) => Assert.Null(new LogLineParser().Parse(line));

    [Fact]
    public void Colours_and_line_endings_are_removed()
    {
        var e = new LogLineParser().Parse("\u001b[32mDec 10 10:31:05 replayd[452] \u001b[1;31m<Error>:\u001b[0m broken\r\n")!;
        Assert.Equal(LogLevel.Error, e.Level);
        Assert.Equal("broken", e.Message);
        Assert.Equal("Dec 10 10:31:05 replayd[452] <Error>: broken", e.Raw);
    }

    [Fact]
    public void Empty_message()
    {
        var e = new LogLineParser().Parse("Dec 10 10:31:05 replayd[452] <Notice>:")!;
        Assert.Equal("", e.Message);
    }

    [Fact]
    public void Process_names_are_shared()
    {
        var parser = new LogLineParser();
        var a = parser.Parse(Pymobiledevice3Stream[1])!;
        var b = parser.Parse(Pymobiledevice3Stream[2])!;
        Assert.Same(a.Process, b.Process);
    }

    // ----- Feed: whole streams and continuations -----

    [Fact]
    public void Pymobiledevice3_stream_gives_one_entry_per_record()
    {
        var entries = FeedAll(Pymobiledevice3Stream);

        Assert.Equal(11, entries.Count);
        Assert.DoesNotContain(entries, e => e.Level == LogLevel.Unknown);
        Assert.Equal(
            [LogLevel.Debug, LogLevel.Debug, LogLevel.Default, LogLevel.Default, LogLevel.Debug, LogLevel.Info, LogLevel.Info,
             LogLevel.Error, LogLevel.Fault, LogLevel.Default, LogLevel.Default],
            entries.Select(e => e.Level));

        var summary = entries[9];
        Assert.Equal("Session summary:\n  frames: 120\n\n  dropped: 0", summary.Message);
        Assert.Equal(4, summary.LineCount);
        Assert.Equal(string.Join("\n", Pymobiledevice3Stream[9..13]), summary.Raw);
    }

    [Fact]
    public void Idevicesyslog_stream_gives_one_entry_per_record_and_status_lines_alone()
    {
        var entries = FeedAll(IdevicesyslogStream);

        Assert.Equal(10, entries.Count);
        Assert.Equal("[connected]", entries[0].Message);
        Assert.Equal((LogLevel.Unknown, "", 0), (entries[0].Level, entries[0].Process, entries[0].Pid));
        Assert.Equal("[disconnected]", entries[^1].Message);
        Assert.Equal(LogLevel.Unknown, entries[^1].Level);

        var decoding = entries[^2];
        Assert.Equal("Decoding failed:\nkeyNotFound(\"width\")", decoding.Message);
        Assert.Equal(2, decoding.LineCount);
        Assert.All(entries[1..^1], e => Assert.NotEqual(LogLevel.Unknown, e.Level));
    }

    [Fact]
    public void Feed_returns_an_entry_at_once_and_then_grows_it()
    {
        var parser = new LogLineParser();

        var first = parser.Feed("Dec 10 10:31:05 ScreenCast[990] <Error>: Decoding failed:");
        Assert.Equal(LogFeedKind.New, first.Kind);
        Assert.True(first.IsNew);
        Assert.Equal("Decoding failed:", first.Entry!.Message);

        var more = parser.Feed("    keyNotFound(\"width\")");
        Assert.Equal(LogFeedKind.Continued, more.Kind);
        Assert.True(more.IsContinuation);
        Assert.Same(first.Entry, more.Entry);
        Assert.Equal("Decoding failed:\n    keyNotFound(\"width\")", first.Entry.Message);
        Assert.Equal("Dec 10 10:31:05 ScreenCast[990] <Error>: Decoding failed:\n    keyNotFound(\"width\")", first.Entry.Raw);

        var next = parser.Feed("Dec 10 10:31:06 ScreenCast[990] <Notice>: next");
        Assert.True(next.IsNew);
        Assert.NotSame(first.Entry, next.Entry);
        Assert.Equal(2, first.Entry.LineCount);
    }

    [Fact]
    public void Blank_lines_count_only_when_text_follows()
    {
        var parser = new LogLineParser();
        var entry = parser.Feed("Dec 10 10:31:05 ScreenCast[990] <Notice>: one").Entry!;

        Assert.Equal(LogFeedKind.None, parser.Feed("").Kind);
        Assert.Equal(LogFeedKind.None, parser.Feed("   ").Kind);
        Assert.Null(parser.Feed("\r").Entry);
        Assert.Equal("one", entry.Message);

        parser.Feed("two");
        Assert.Equal("one\n\n\n\ntwo", entry.Message);
        Assert.Equal(5, entry.LineCount);

        parser.Feed("");
        parser.Feed("Dec 10 10:31:06 ScreenCast[990] <Notice>: three");
        Assert.Equal("one\n\n\n\ntwo", entry.Message);
    }

    [Fact]
    public void Lines_before_any_entry_become_an_unknown_entry_that_continues()
    {
        var parser = new LogLineParser();

        var orphan = parser.Feed("Traceback (most recent call last):");
        Assert.True(orphan.IsNew);
        Assert.Equal((LogLevel.Unknown, "", "", (string?)null), (orphan.Entry!.Level, orphan.Entry.Process, orphan.Entry.Time, orphan.Entry.Subsystem));

        var more = parser.Feed("  File \"syslog.py\", line 3");
        Assert.True(more.IsContinuation);
        Assert.Equal("Traceback (most recent call last):\n  File \"syslog.py\", line 3", orphan.Entry.Message);
    }

    [Fact]
    public void Status_line_ends_the_entry_before_it()
    {
        var parser = new LogLineParser();
        var entry = parser.Feed("Dec 10 10:31:05 ScreenCast[990] <Notice>: one").Entry!;

        var status = parser.Feed("[disconnected:0000-REDACTED]");
        Assert.True(status.IsNew);
        Assert.Equal(LogLevel.Unknown, status.Entry!.Level);

        var after = parser.Feed("stray text");
        Assert.True(after.IsNew);
        Assert.NotSame(status.Entry, after.Entry);
        Assert.Equal("one", entry.Message);
    }

    [Fact]
    public void Reset_stops_continuations()
    {
        var parser = new LogLineParser();
        var entry = parser.Feed("Dec 10 10:31:05 ScreenCast[990] <Notice>: one").Entry!;
        parser.Reset();

        var after = parser.Feed("more");
        Assert.True(after.IsNew);
        Assert.Equal(LogLevel.Unknown, after.Entry!.Level);
        Assert.Equal("one", entry.Message);
    }

    [Fact]
    public void Runaway_message_starts_a_new_entry_with_the_same_header()
    {
        var parser = new LogLineParser();
        var first = parser.Feed("Dec 10 10:31:05 ScreenCast(ScreenCast)[990] <Error>: dump").Entry!;
        var chunk = new string('x', 1000);
        LogFeedResult result;
        do result = parser.Feed(chunk);
        while (result.IsContinuation);

        Assert.True(result.IsNew);
        Assert.True(first.Raw.Length <= LogLineParser.MaxEntryLength);
        Assert.Equal((first.Process, first.Subsystem, first.Level, first.Time), (result.Entry!.Process, result.Entry.Subsystem, result.Entry.Level, result.Entry.Time));
        Assert.Equal(chunk, result.Entry.Message);
    }

    // ----- LogFilter -----

    [Fact]
    public void Default_filter_hides_only_debug()
    {
        var filter = new LogFilter();

        Assert.False(filter.Matches(Entry("ScreenCast", LogLevel.Debug)));
        foreach (var level in new[] { LogLevel.Info, LogLevel.Default, LogLevel.Error, LogLevel.Fault, LogLevel.Unknown })
            Assert.True(filter.Matches(Entry("ScreenCast", level)), level.ToString());
        Assert.True(LogFilter.All.Matches(Entry("ScreenCast", LogLevel.Debug)));
    }

    [Fact]
    public void Level_chips_and_minimum_level()
    {
        var noInfo = new LogFilter().WithLevel(LogLevel.Info, visible: false).WithLevel(LogLevel.Debug, visible: true);
        Assert.Equal(LogLevels.Info, noInfo.HiddenLevels);
        Assert.True(noInfo.Matches(Entry("a", LogLevel.Debug)));
        Assert.False(noInfo.Matches(Entry("a", LogLevel.Info)));

        var errors = LogFilter.All.WithMinimumLevel(LogLevel.Error);
        Assert.Equal(LogLevels.Debug | LogLevels.Info | LogLevels.Default, errors.HiddenLevels);
        Assert.False(errors.Matches(Entry("a", LogLevel.Default)));
        Assert.True(errors.Matches(Entry("a", LogLevel.Error)));
        Assert.True(errors.Matches(Entry("a", LogLevel.Fault)));
        Assert.True(errors.Matches(Entry("a", LogLevel.Unknown)));

        var unknownHidden = LogFilter.All.WithLevel(LogLevel.Unknown, false).WithMinimumLevel(LogLevel.Info);
        Assert.Equal(LogLevels.Debug | LogLevels.Unknown, unknownHidden.HiddenLevels);
        Assert.True(unknownHidden.IsVisible(LogLevel.Info));
        Assert.False(unknownHidden.IsVisible(LogLevel.Unknown));
    }

    [Fact]
    public void App_scope_includes_extensions_only()
    {
        var filter = LogFilter.ForApp("ScreenCast");

        Assert.True(filter.Matches(Entry("ScreenCast")));
        Assert.True(filter.Matches(Entry("ScreenCastBroadcast")));
        Assert.False(filter.Matches(Entry("replayd")));
        Assert.False(filter.Matches(Entry("screencast")));
        Assert.False(filter.Matches(Entry("", LogLevel.Unknown)));
        Assert.False(filter.Matches(Entry("ScreenCast", LogLevel.Debug)));
        Assert.True((filter with { App = "" }).Matches(Entry("replayd")));
    }

    [Fact]
    public void Subsystem_contains_ignoring_case()
    {
        var filter = LogFilter.All with { Subsystem = "replay" };

        Assert.True(filter.Matches(Entry("replayd", subsystem: "ReplayKit")));
        Assert.False(filter.Matches(Entry("replayd", subsystem: "MediaToolbox")));
        Assert.False(filter.Matches(Entry("replayd")));
    }

    [Fact]
    public void Text_search_looks_at_message_process_and_subsystem()
    {
        var filter = LogFilter.All.WithSearch("  timed OUT ");
        Assert.Equal("timed OUT", filter.Text);
        Assert.False(filter.ExcludeText);

        Assert.True(filter.Matches(Entry("ScreenCast", message: "The request timed out.")));
        Assert.False(filter.Matches(Entry("ScreenCast", message: "fine")));
        Assert.True(LogFilter.All.WithSearch("replay").Matches(Entry("replayd", message: "x")));
        Assert.True(LogFilter.All.WithSearch("kit").Matches(Entry("x", message: "y", subsystem: "ReplayKit")));
    }

    [Fact]
    public void Text_search_sees_continuation_lines()
    {
        var parser = new LogLineParser();
        var entry = parser.Feed("Dec 10 10:31:05 ScreenCast[990] <Error>: Decoding failed:").Entry!;
        var filter = LogFilter.All.WithSearch("keyNotFound");

        Assert.False(filter.Matches(entry));
        parser.Feed("keyNotFound(\"width\")");
        Assert.True(filter.Matches(entry));
    }

    [Fact]
    public void Exclamation_mark_excludes_text()
    {
        var filter = LogFilter.All.WithSearch("! locationd");
        Assert.Equal(("locationd", true, "!locationd"), (filter.Text, filter.ExcludeText, filter.Search));

        Assert.False(filter.Matches(Entry("locationd", message: "x")));
        Assert.True(filter.Matches(Entry("replayd", message: "x")));
        Assert.True((LogFilter.All with { Text = "x", ExcludeText = true }).Matches(Entry("a", message: "y")));

        var cleared = filter.WithSearch("!");
        Assert.Null(cleared.Text);
        Assert.False(cleared.ExcludeText);
        Assert.Equal("", cleared.Search);
        Assert.Equal(LogFilter.All, cleared);
    }

    [Fact]
    public void Filter_combinations()
    {
        var filter = LogFilter.ForApp("ScreenCast").WithMinimumLevel(LogLevel.Error).WithSearch("!timed out") with { Subsystem = "kit" };
        var entries = FeedAll(Pymobiledevice3Stream.Concat(
        [
            "2026-12-10 10:31:07.000001 ScreenCastBroadcast{ReplayKit}[987] <ERROR>: Broadcast stopped",
            "2026-12-10 10:31:07.000002 ScreenCastBroadcast{ReplayKit}[987] <ERROR>: Upload timed out",
            "2026-12-10 10:31:07.000003 ScreenCastBroadcast{ReplayKit}[987] <NOTICE>: Broadcast started",
            "2026-12-10 10:31:07.000004 replayd{ReplayKit}[452] <ERROR>: Broadcast stopped",
        ]));

        var shown = Assert.Single(entries, filter.Matches);
        Assert.Equal("Broadcast stopped", shown.Message);
        Assert.Equal("ScreenCastBroadcast", shown.Process);

        Assert.Equal(new LogFilter { App = "ScreenCast" }, LogFilter.ForApp("ScreenCast"));
        Assert.NotEqual(LogFilter.ForApp("ScreenCast"), LogFilter.ForApp("ScreenCast").WithLevel(LogLevel.Fault, false));
    }

    // ----- LogBuffer -----

    [Fact]
    public void Add_sets_ids_and_versions()
    {
        var buffer = new LogBuffer(10);
        Assert.Equal(0, buffer.Count);
        Assert.Equal((0L, 1L), (buffer.LastId, buffer.FirstId));

        var a = Entry("a");
        var b = Entry("b");
        Assert.Equal(1, buffer.Add(a));
        Assert.Equal(2, buffer.Add(b));

        Assert.Equal((1L, 2L), (a.Id, b.Id));
        Assert.True(b.Version > a.Version);
        Assert.Equal(b.Version, buffer.Version);
        Assert.Equal(2, buffer.Count);
        Assert.Equal((1L, 2L), (buffer.FirstId, buffer.LastId));
        Assert.Throws<ArgumentException>(() => buffer.Add(a));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LogBuffer(0));
        Assert.Equal(LogBuffer.DefaultCapacity, new LogBuffer().Capacity);
    }

    [Fact]
    public void Snapshot_returns_newest_matching_entries_in_order()
    {
        var buffer = new LogBuffer(100);
        for (var i = 1; i <= 20; i++) buffer.Add(Entry(i % 2 == 0 ? "even" : "odd", message: i.ToString()));

        Assert.Equal(Enumerable.Range(1, 20).Select(i => i.ToString()), buffer.Snapshot(null).Select(e => e.Message));
        Assert.Equal(["16", "18", "20"], buffer.Snapshot(LogFilter.ForApp("even"), 3).Select(e => e.Message));
        Assert.Empty(buffer.Snapshot(LogFilter.ForApp("none")));
        Assert.Empty(buffer.Snapshot(null, 0));

        buffer.Snapshot(null, 5, out var version);
        Assert.Equal(buffer.Version, version);
    }

    [Fact]
    public void Ring_buffer_wraps_around()
    {
        var buffer = new LogBuffer(5);
        for (var i = 1; i <= 12; i++) buffer.Add(Entry("p", message: i.ToString()));

        Assert.Equal(5, buffer.Count);
        Assert.Equal((8L, 12L), (buffer.FirstId, buffer.LastId));
        Assert.Equal(["8", "9", "10", "11", "12"], buffer.Snapshot(null).Select(e => e.Message));
        Assert.Equal([8L, 9, 10, 11, 12], buffer.Snapshot(null).Select(e => e.Id));
        Assert.Equal(["11", "12"], buffer.Snapshot(null, 2).Select(e => e.Message));

        buffer.Add(Entry("p", message: "13"));
        Assert.Equal(["9", "10", "11", "12", "13"], buffer.Snapshot(null).Select(e => e.Message));
    }

    [Fact]
    public void Clear_empties_and_ids_carry_on()
    {
        var buffer = new LogBuffer(5);
        for (var i = 0; i < 7; i++) buffer.Add(Entry("p"));
        var before = buffer.Version;

        buffer.Clear();
        Assert.Equal(0, buffer.Count);
        Assert.Empty(buffer.Snapshot(null));
        Assert.True(buffer.Version > before);
        Assert.Equal((8L, 7L), (buffer.FirstId, buffer.LastId));

        var next = Entry("p");
        buffer.Add(next);
        Assert.Equal(8, next.Id);
        Assert.Equal([8L], buffer.Snapshot(null).Select(e => e.Id));
    }

    [Fact]
    public void CopySince_returns_new_and_grown_entries()
    {
        var buffer = new LogBuffer(100);
        var parser = new LogLineParser();
        var changes = new List<LogEntry>();

        buffer.Apply(parser.Feed("Dec 10 10:31:05 ScreenCast[990] <Error>: Decoding failed:"));
        var seen = buffer.CopySince(0, null, changes);
        var first = Assert.Single(changes);
        Assert.Equal(buffer.Version, seen);

        changes.Clear();
        Assert.Equal(seen, buffer.CopySince(seen, null, changes));
        Assert.Empty(changes);

        // It grows, then two more arrive, one of which grows: all three come back, oldest first.
        buffer.Apply(parser.Feed("keyNotFound(\"width\")"));
        buffer.Apply(parser.Feed("Dec 10 10:31:06 ScreenCast[990] <Notice>: two"));
        buffer.Apply(parser.Feed("Dec 10 10:31:06 ScreenCast[990] <Debug>: three"));
        buffer.Apply(parser.Feed("more"));
        buffer.Apply(parser.Feed(""));
        seen = buffer.CopySince(seen, null, changes);

        Assert.Equal([1L, 2, 3], changes.Select(e => e.Id));
        Assert.Same(first, changes[0]);
        Assert.Equal("Decoding failed:\nkeyNotFound(\"width\")", changes[0].Message);
        Assert.Equal("three\nmore", changes[2].Message);
        Assert.Equal(3, buffer.Count);

        changes.Clear();
        buffer.Add(Entry("other"));
        buffer.Add(Entry("ScreenCast", LogLevel.Debug));
        buffer.Add(Entry("ScreenCast"));
        buffer.CopySince(seen, LogFilter.ForApp("ScreenCast"), changes);
        Assert.Equal([6L], changes.Select(e => e.Id));
    }

    [Fact]
    public void CopySince_finds_an_older_entry_that_changed()
    {
        var buffer = new LogBuffer(100);
        var entries = Enumerable.Range(0, 10).Select(_ => Entry("p")).ToList();
        foreach (var e in entries) buffer.Add(e);
        var seen = buffer.Version;

        buffer.Changed(entries[2]);
        buffer.Add(Entry("p"));
        var changes = new List<LogEntry>();
        var now = buffer.CopySince(seen, null, changes);
        Assert.Equal([3L, 11], changes.Select(e => e.Id));

        changes.Clear();
        buffer.CopySince(now, null, changes);
        Assert.Empty(changes);
    }

    [Fact]
    public void CopySince_after_falling_behind_returns_what_is_left()
    {
        var buffer = new LogBuffer(5);
        buffer.Add(Entry("p"));
        var seen = buffer.Version;
        for (var i = 0; i < 20; i++) buffer.Add(Entry("p"));

        var changes = new List<LogEntry>();
        buffer.CopySince(seen, null, changes);
        Assert.Equal([17L, 18, 19, 20, 21], changes.Select(e => e.Id));
    }

    [Fact]
    public void Changed_ignores_entries_no_longer_held()
    {
        var buffer = new LogBuffer(2);
        var old = Entry("p");
        buffer.Add(old);
        buffer.Add(Entry("p"));
        buffer.Add(Entry("p"));
        var version = buffer.Version;

        buffer.Changed(old);
        buffer.Changed(Entry("never added"));
        Assert.Equal(version, buffer.Version);
    }

    [Fact]
    public async Task Parallel_adds_keep_every_entry_once_and_in_id_order()
    {
        const int threads = 8, perThread = 5000;
        var buffer = new LogBuffer();
        var stop = false;
        var readerChecks = 0;

        // The reader must be running before the writers start, and check at least once, or a slow
        // thread pool lets the writers finish first and the test checks nothing.
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = Task.Run(() =>
        {
            long seen = 0;
            var changes = new List<LogEntry>();
            started.SetResult();
            do
            {
                var snapshot = buffer.Snapshot(null, 1000);
                for (var i = 1; i < snapshot.Count; i++) Assert.Equal(snapshot[i - 1].Id + 1, snapshot[i].Id);
                changes.Clear();
                seen = buffer.CopySince(seen, null, changes);
                for (var i = 1; i < changes.Count; i++) Assert.True(changes[i - 1].Id < changes[i].Id);
                readerChecks++;
            }
            while (!Volatile.Read(ref stop));
        });
        await started.Task;

        Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads }, t =>
        {
            for (var i = 0; i < perThread; i++) buffer.Add(Entry("p" + t, message: i.ToString()));
        });
        Volatile.Write(ref stop, true);
        await reader;

        Assert.Equal(threads * perThread, buffer.Count);
        var all = buffer.Snapshot(null);
        Assert.Equal(Enumerable.Range(1, threads * perThread).Select(i => (long)i), all.Select(e => e.Id));
        Assert.Equal(threads * perThread, all.Distinct().Count());
        for (var t = 0; t < threads; t++)
            Assert.Equal(Enumerable.Range(0, perThread).Select(i => i.ToString()), all.Where(e => e.Process == "p" + t).Select(e => e.Message));
        Assert.True(readerChecks > 0);
    }

    [Fact]
    public void Parallel_adds_past_capacity_keep_the_newest()
    {
        var buffer = new LogBuffer(1000);
        Parallel.For(0, 20_000, i => buffer.Add(Entry("p", message: i.ToString())));

        Assert.Equal(1000, buffer.Count);
        Assert.Equal(20_000, buffer.LastId);
        Assert.Equal(Enumerable.Range(19_001, 1000).Select(i => (long)i), buffer.Snapshot(null).Select(e => e.Id));
    }
}

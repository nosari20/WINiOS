using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>The crashes command: how a report is printed, which reports it prints, and its options.</summary>
public class CrashFormatTests
{
    // lldb's paths are WSL paths; the command prints them per --paths.
    private static string Windows(string path) => path.Replace("/mnt/c/", @"C:\", StringComparison.Ordinal).Replace('/', '\\');

    private static CrashReport SwiftCrash() => CrashReportParser.Parse(CrashReportTests.SwiftFatalError, "CrashDemo");

    private static AgentRequest Request(params string[] args) =>
        AgentRequest.Parse("crashes", args).Request ?? throw new InvalidOperationException(AgentRequest.Parse("crashes", args).Error);

    // ----- the report -----

    [Fact]
    public void Report_header_line()
    {
        Assert.Equal("2026-12-10 08:56:59 CrashDemo: EXC_BREAKPOINT (SIGTRAP) CrashDemo/ContentView.swift:17: Fatal error: Index out of range",
            CrashFormat.Lines(SwiftCrash(), Windows).First());
    }

    [Fact]
    public void Symbolicated_frames_as_compiler_locations()
    {
        var report = SwiftCrash();
        CrashSymbolicator.ApplyLldbOutput(CrashReportTests.LldbDebugOutput, report.CrashedThread.ToList());

        Assert.Equal(new[]
        {
            @"C:\Projects\CrashDemo\Sources\CrashDemo\ContentView.swift:17:26: ContentView.crash(at:)",
            @"C:\Projects\CrashDemo\Sources\CrashDemo\ContentView.swift:10:17: closure #1 in closure #1 in ContentView.body.getter",
        }, CrashFormat.Lines(report, Windows).Skip(1));
        // --paths wsl: lldb's paths as they are.
        Assert.Equal("/mnt/c/Projects/CrashDemo/Sources/CrashDemo/ContentView.swift:17:26: ContentView.crash(at:)",
            CrashFormat.Lines(report, path => path).ElementAt(1));
    }

    [Fact]
    public void Unsymbolicated_frames_show_image_and_offset()
    {
        // Only the app's own frames (2 and 3), not the system's; frame 3 has the report's symbol, no line.
        Assert.Equal(new[]
        {
            "CrashDemo + 0x51d4",
            "CrashDemo + 0x5178: closure #1 in closure #1 in ContentView.body.getter",
        }, CrashFormat.Lines(SwiftCrash(), Windows).Skip(1));
    }

    [Fact]
    public void Uncaught_exception_shows_where_it_was_thrown()
    {
        // The crashed thread is abort() in the system; the app's lines are in the exception's backtrace.
        var lines = CrashFormat.Lines(CrashReportParser.Parse(CrashReportTests.UncaughtException, "CrashDemo"), Windows).ToList();

        Assert.StartsWith("2026-12-10 09:12:39 CrashDemo: EXC_CRASH (SIGABRT) *** Terminating app due to uncaught exception", lines[0]);
        Assert.Equal(new[] { "CrashDemo + 0x51d4: ContentView.crash(at:)", "CrashDemo + 0x5178: closure #1 in closure #1 in ContentView.body.getter" },
            lines.Skip(1));
    }

    [Fact]
    public void Other_reports_print_their_reason()
    {
        Assert.Equal(new[] { "2026-11-28 18:25:32 JetsamEvent: killed CrashDemo (per-process-limit), contactsdonationagent (highwater); largest process CrashDemo" },
            CrashFormat.Lines(CrashReportParser.Parse(CrashReportTests.Jetsam), Windows));
    }

    [Fact]
    public void Header_leaves_out_what_the_report_lacks()
    {
        var report = new CrashReport { Kind = CrashKind.AppCrash, Process = "MyApp", Signal = "SIGSEGV", Reason = "two\nlines" };
        Assert.Equal("MyApp: SIGSEGV two lines", CrashFormat.Header(report));
        Assert.Equal("MyApp: EXC_BAD_ACCESS", CrashFormat.Header(new CrashReport { Process = "MyApp", ExceptionType = "EXC_BAD_ACCESS" }));
        Assert.Equal("Unknown", CrashFormat.Header(new CrashReport()));
    }

    // ----- which reports -----

    [Fact]
    public void Reports_since_the_time_oldest_first()
    {
        var since = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.FromHours(1));
        var early = new CrashReport { Process = "early", Time = since.AddMinutes(-1) };
        var late = new CrashReport { Process = "late", Time = since.AddHours(2) };
        var middle = new CrashReport { Process = "middle", Time = since.AddHours(1).ToOffset(TimeSpan.Zero) };
        var untimed = new CrashReport { Process = "untimed" };   // the file's time counts

        var picked = CrashFormat.Pick([(late, since), (early, since), (untimed, since.AddMinutes(30)), (middle, since)], since);

        Assert.Equal(new[] { "untimed", "middle", "late" }, picked.Select(r => r.Process));
    }

    [Fact]
    public void Default_since_is_the_last_command_line_launch_else_a_day()
    {
        var now = new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
        var launched = now.AddMinutes(-5);

        Assert.Equal(launched, CrashFormat.Since(Request(), now, launched));
        Assert.Equal(now.AddHours(-24), CrashFormat.Since(Request(), now, null));
        Assert.Equal(now.AddDays(-7), CrashFormat.Since(Request("--since", "7d"), now, launched));
        Assert.Equal(now.AddMinutes(-90), CrashFormat.Since(Request("--since", "90m"), now, null));
    }

    [Theory]
    [InlineData("1500ms", 1500)]
    [InlineData("30s", 30_000)]
    [InlineData("90m", 5_400_000)]
    [InlineData("2h", 7_200_000)]
    [InlineData("30d", 2_592_000_000)]
    [InlineData("720h", 2_592_000_000)]
    [InlineData("2592000000ms", 2_592_000_000)]
    public void Since_durations(string text, long ms)
    {
        Assert.Equal(TimeSpan.FromMilliseconds(ms), Durations.ParseSince(text));
    }

    [Theory]
    [InlineData("0s")]
    [InlineData("31d")]
    [InlineData("721h")]
    [InlineData("1w")]
    [InlineData("2 h")]
    [InlineData("-1d")]
    [InlineData("")]
    [InlineData("99999999999999999999d")]
    [InlineData("100000000d")]
    [InlineData("1000000000h")]
    [InlineData("10000000000m")]
    [InlineData("2592000001ms")]
    public void Bad_since_durations(string text)
    {
        Assert.Null(Durations.ParseSince(text));
    }

    [Fact]
    public void Follow_durations_keep_their_hour()
    {
        Assert.Null(Durations.Parse("2h"));
        Assert.Null(Durations.Parse("1d"));
        Assert.Equal(TimeSpan.FromMinutes(60), Durations.Parse("60m"));
    }

    // ----- the command -----

    [Fact]
    public void Request_errors()
    {
        Assert.Null(CrashFormat.RequestError(Request()));
        Assert.Null(CrashFormat.RequestError(Request("--since", "2h", "--all-apps")));
        Assert.Equal("--since 40d: write a duration such as 30m, 2h or 7d, at most 30d.", CrashFormat.RequestError(Request("--since", "40d")));
        Assert.NotNull(AgentRequest.Parse("crashes", ["--for", "2s"]).Error);
        Assert.NotNull(AgentRequest.Parse("crashes", ["extra"]).Error);
    }

    [Fact]
    public void Crashes_is_never_busy_and_never_opens_a_project()
    {
        Assert.False(CommandSpecs.All["crashes"].OneAtATime);
        Assert.False(CommandSpecs.All["crashes"].OpensProject);
        Assert.True(Request("--all-apps").Has(CrashFormat.AllAppsOption));
    }

    [Fact]
    public void Result_line_and_messages()
    {
        Assert.Equal("0 crash reports.", CrashFormat.Result(0));
        Assert.Equal("3 crash reports.", CrashFormat.Result(3));
        Assert.Equal("Run crashes in a project folder, give --project, or use --all-apps.", CrashFormat.NoAppText);
    }
}

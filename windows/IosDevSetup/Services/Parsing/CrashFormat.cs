using System.Globalization;
using System.Text;

namespace IosDevSetup.Services;

/// <summary>
/// The crashes command: its options, which reports it prints (newer than --since, oldest first) and how a report
/// is printed: a header line <c>&lt;time&gt; &lt;process&gt;: &lt;exception&gt; (&lt;signal&gt;) &lt;reason&gt;</c>, then
/// one line per frame of the app's own code where it crashed: <c>&lt;path&gt;:&lt;line&gt;:&lt;col&gt;: &lt;symbol&gt;</c> once
/// looked up in the build, else <c>&lt;image&gt; + 0x&lt;offset&gt;</c> (and the report's symbol, when it has one).
/// </summary>
public static class CrashFormat
{
    public const string SinceOption = "--since", AllAppsOption = "--all-apps";

    /// <summary>How far back crashes looks without --since and without a command-line run or launch in this session.</summary>
    public static readonly TimeSpan DefaultSince = TimeSpan.FromHours(24);

    /// <summary>What crashes says without a project and without --all-apps (exit 2).</summary>
    public const string NoAppText = "Run crashes in a project folder, give --project, or use --all-apps.";

    /// <summary>What's wrong with crashes' options (checked before the window starts, and again there); null when fine.</summary>
    public static string? RequestError(AgentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Value(SinceOption) is { } text && Durations.ParseSince(text) == null)
            return $"{SinceOption} {text}: write a duration such as 30m, 2h or 7d, at most {Durations.MaxSince.TotalDays:0}d.";
        return null;
    }

    /// <summary>The oldest time a report may have: --since before <paramref name="now"/>; without it, the last
    /// command-line run or launch of this window session, else <see cref="DefaultSince"/> before now.</summary>
    public static DateTimeOffset Since(AgentRequest request, DateTimeOffset now, DateTimeOffset? lastLaunch)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Value(SinceOption) is { } text && Durations.ParseSince(text) is { } back) return now - back;
        return lastLaunch ?? now - DefaultSince;
    }

    /// <summary>The reports at or after <paramref name="since"/>, oldest first (the newest last). A report's time is
    /// its own, else when its file was written.</summary>
    public static IReadOnlyList<CrashReport> Pick(IEnumerable<(CrashReport Report, DateTimeOffset Written)> reports, DateTimeOffset since) =>
        [.. reports.Select(r => (r.Report, Time: r.Report.Time ?? r.Written))
            .Where(r => r.Time >= since)
            .OrderBy(r => r.Time)
            .Select(r => r.Report)];

    /// <summary>The app's own frames where it crashed: those of the exception's backtrace when it has any (an
    /// uncaught exception: the crashed thread is abort()), else those of the crashed thread. These are the frames
    /// to look up in the build.</summary>
    public static IReadOnlyList<CrashFrame> Frames(CrashReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var thrown = report.LastExceptionBacktrace?.Where(f => f.IsAppImage).ToList();
        return thrown is { Count: > 0 } ? thrown : [.. report.CrashedThread.Where(f => f.IsAppImage)];
    }

    /// <summary>The report's lines: <see cref="Header"/>, then one per frame of <see cref="Frames"/>.</summary>
    /// <param name="mapPath">Turns a source path (lldb's, a WSL path) into the one to print (per --paths).</param>
    public static IEnumerable<string> Lines(CrashReport report, Func<string, string> mapPath)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(mapPath);
        yield return Header(report);
        foreach (var frame in Frames(report)) yield return Frame(frame, mapPath);
    }

    /// <summary><c>2026-12-10 08:56:59 MyApp: EXC_BREAKPOINT (SIGTRAP) reason</c>, leaving out what the report
    /// lacks. The time is the report's own clock (the device's).</summary>
    public static string Header(CrashReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var text = new StringBuilder();
        if (report.Time is { } time) text.Append(time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append(' ');
        text.Append(report.Process.Length > 0 ? report.Process : "Unknown");
        var what = new List<string>();
        if (report.ExceptionType != null) what.Add(report.ExceptionType);
        if (report.Signal != null) what.Add(report.ExceptionType != null ? $"({report.Signal})" : report.Signal);
        if (!string.IsNullOrWhiteSpace(report.Reason)) what.Add(OneLine(report.Reason));
        if (what.Count > 0) text.Append(": ").Append(string.Join(' ', what));
        return text.ToString();
    }

    private static string Frame(CrashFrame frame, Func<string, string> mapPath)
    {
        if (frame.File is { Length: > 0 } file && frame.Line is int line && line > 0)
        {
            var location = mapPath(file) + ":" + line.ToString(CultureInfo.InvariantCulture)
                + (frame.Column is int column && column > 0 ? ":" + column.ToString(CultureInfo.InvariantCulture) : "");
            return frame.Symbol is { } symbol ? $"{location}: {symbol}" : location;
        }
        var place = string.Create(CultureInfo.InvariantCulture, $"{frame.Image} + 0x{frame.ImageOffset:x}");
        return frame.Symbol is { } name ? $"{place}: {name}" : place;
    }

    private static string OneLine(string text) =>
        string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    /// <summary>crashes' result line.</summary>
    public static string Result(int count) => $"{count} crash reports.";
}

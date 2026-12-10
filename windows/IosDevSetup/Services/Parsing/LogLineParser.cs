using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

/// <summary>What <see cref="LogLineParser.Feed"/> did with a line.</summary>
public enum LogFeedKind
{
    /// <summary>Nothing to show: a blank line (kept back in case more of the message follows).</summary>
    None,
    /// <summary>The line started a new entry: add it to the buffer.</summary>
    New,
    /// <summary>The line was appended to an entry returned before, which is already in the buffer.</summary>
    Continued,
}

/// <summary>Result of <see cref="LogLineParser.Feed"/>: the entry the line went to, and how.</summary>
public readonly record struct LogFeedResult(LogEntry? Entry, LogFeedKind Kind)
{
    public bool IsNew => Kind == LogFeedKind.New;

    /// <summary>True when <see cref="Entry"/> was returned before and has grown (Message, Raw, LineCount).</summary>
    public bool IsContinuation => Kind == LogFeedKind.Continued;
}

/// <summary>
/// Parses the device log printed by either tool, telling them apart line by line:
/// <list type="bullet">
/// <item>pymobiledevice3 <c>syslog live</c>: <c>2026-12-10 09:38:14.748617 Process{Image}[pid] &lt;NOTICE&gt;: message</c>
/// (levels DEBUG, INFO, NOTICE, ERROR, FAULT, USER_ACTION; the braces are always there, even for the process's own code).</item>
/// <item>libimobiledevice <c>idevicesyslog --no-colors</c>: <c>Dec 10 09:38:14 Process(Image)[pid] &lt;Notice&gt;: message</c>
/// (no year, no fraction; parentheses left out when the image is the process, empty for <c>kernel()</c>; the device
/// name is only printed with its show-device-name option, and would then be read as part of the process name).</item>
/// </list>
/// A message with line breaks arrives as several lines: the ones that don't start like an entry belong to the
/// entry before. Use one parser per stream, from one thread at a time.
/// </summary>
public sealed partial class LogLineParser
{
    /// <summary>
    /// Past this many characters an entry stops growing and the next continuation line starts a new entry
    /// with the same header, so a runaway message can't turn every append into a huge copy.
    /// </summary>
    public const int MaxEntryLength = 64 * 1024;

    // 2026-12-10 09:38:14.748617 ScreenCastBroadcast{ReplayKit}[987] <NOTICE>:  [INFO] -[RP...]
    // Python prints no fraction when the microseconds are 0, and an offset for an aware time.
    [GeneratedRegex(@"^(?<time>[0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]+)?(?:Z|[+-][0-9]{2}:?[0-9]{2})?) (?<proc>[^\s{\[][^{\[]*?)(?:\{(?<sub>[^}]*)\})?\[(?<pid>[0-9]{1,9})\] <(?<level>[A-Za-z_]+)>:(?<msg>.*)$",
        RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant)]
    private static partial Regex Pymobiledevice3Regex();

    // Dec 10 09:38:14 ScreenCastBroadcast(ReplayKit)[987] <Notice>: ... / Dec  1 09:38:14 replayd[452] <Error>: ...
    [GeneratedRegex(@"^(?<time>[A-Z][a-z]{2} [ 0-9][0-9] [0-9]{2}:[0-9]{2}:[0-9]{2}) (?<proc>[^\s(\[][^(\[]*?)(?:\((?<sub>[^)]*)\))?\[(?<pid>[0-9]{1,9})\] <(?<level>[A-Za-z_]+)>:(?<msg>.*)$",
        RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant)]
    private static partial Regex IdevicesyslogRegex();

    // idevicesyslog's own status lines: "[connected:UDID]", "[disconnected]"... They stand alone.
    [GeneratedRegex(@"^\[(?:connected|disconnected|waiting)\b[^\]]*\]$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StatusRegex();

    [GeneratedRegex(@"\x1B\[[0-9;?]*[A-Za-z]")]
    private static partial Regex AnsiRegex();

    private const int MaxNames = 4096;

    // Process and image names repeat on almost every line: share one string per name.
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> _nameLookup;

    private LogEntry? _last;   // where continuation lines go; null after a status line or Reset
    private int _blankLines;   // blank lines after _last, added only if more text follows

    public LogLineParser() => _nameLookup = _names.GetAlternateLookup<ReadOnlySpan<char>>();

    /// <summary>
    /// Parses one line in either format, or returns null when it doesn't start like a log entry (a
    /// continuation line, a status line, a blank line). Trailing CR/LF and ANSI colours are removed first.
    /// Doesn't touch the state used by <see cref="Feed"/>.
    /// </summary>
    public LogEntry? Parse(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return ParseClean(Clean(line));
    }

    /// <summary>
    /// Reads the next line of a stream. A UI can show an entry as soon as its first line arrives:
    /// <list type="bullet">
    /// <item>A line that starts like an entry returns a new entry (<see cref="LogFeedKind.New"/>).</item>
    /// <item>A line that doesn't is a continuation: it is appended to the entry returned last, which changes
    /// its <see cref="LogEntry.Message"/>, <see cref="LogEntry.Raw"/> and <see cref="LogEntry.LineCount"/>, and
    /// that same entry is returned with <see cref="LogFeedKind.Continued"/> (call
    /// <see cref="LogBuffer.Changed"/>, or <see cref="LogBuffer.Apply"/> for both cases).</item>
    /// <item>Blank lines return <see cref="LogFeedKind.None"/>; they are added to the message only if text follows.</item>
    /// <item>idevicesyslog's "[connected]" and "[disconnected]" lines, and continuation lines with no entry
    /// before them (another tool's output, an error), become entries of their own with level
    /// <see cref="LogLevel.Unknown"/> and no process; lines that follow such an entry continue it, except
    /// after a status line.</item>
    /// </list>
    /// </summary>
    public LogFeedResult Feed(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        line = Clean(line);

        if (ParseClean(line) is { } entry)
        {
            _last = entry;
            _blankLines = 0;
            return new(entry, LogFeedKind.New);
        }

        if (string.IsNullOrWhiteSpace(line))
        {
            if (_last != null) _blankLines++;
            return default;
        }

        if (line[0] == '[' && StatusRegex().IsMatch(line))
        {
            _last = null;
            _blankLines = 0;
            return new(Standalone(line), LogFeedKind.New);
        }

        if (_last == null)
        {
            _last = Standalone(line);
            return new(_last, LogFeedKind.New);
        }

        if (_last.Raw.Length + line.Length > MaxEntryLength)
        {
            var more = new LogEntry(_last.Time, _last.Process, _last.Subsystem, _last.Pid, _last.Level, line);
            _last = more;
            _blankLines = 0;
            return new(more, LogFeedKind.New);
        }

        _last.Append(line, _blankLines);
        _blankLines = 0;
        return new(_last, LogFeedKind.Continued);
    }

    /// <summary>Forgets the last entry, so the next lines can't continue it (for example when the stream restarts).</summary>
    public void Reset()
    {
        _last = null;
        _blankLines = 0;
    }

    /// <summary>
    /// Maps a level as printed by either tool, in any case: DEBUG, INFO, NOTICE/DEFAULT/USER_ACTION,
    /// WARNING/ERROR, FAULT (and the syslog levels CRITICAL, ALERT, EMERGENCY). Anything else is Unknown.
    /// </summary>
    public static LogLevel ParseLevel(ReadOnlySpan<char> name)
    {
        if (Is(name, "NOTICE") || Is(name, "DEFAULT")) return LogLevel.Default;
        if (Is(name, "DEBUG")) return LogLevel.Debug;
        if (Is(name, "INFO")) return LogLevel.Info;
        if (Is(name, "ERROR") || Is(name, "WARNING")) return LogLevel.Error;
        if (Is(name, "FAULT") || Is(name, "CRITICAL") || Is(name, "ALERT") || Is(name, "EMERGENCY")) return LogLevel.Fault;
        if (Is(name, "USER_ACTION")) return LogLevel.Default;
        return LogLevel.Unknown;

        static bool Is(ReadOnlySpan<char> s, string value) => s.Equals(value, StringComparison.OrdinalIgnoreCase);
    }

    private LogEntry? ParseClean(string line)
    {
        Match m;
        if (LooksLikePymobiledevice3(line)) m = Pymobiledevice3Regex().Match(line);
        else if (LooksLikeIdevicesyslog(line)) m = IdevicesyslogRegex().Match(line);
        else return null;
        if (!m.Success) return null;

        var sub = m.Groups["sub"];
        return new LogEntry(
            time: m.Groups["time"].Value,
            process: Name(m.Groups["proc"].ValueSpan),
            subsystem: sub.Success && sub.Length > 0 ? Name(sub.ValueSpan) : null,
            pid: int.Parse(m.Groups["pid"].ValueSpan, provider: System.Globalization.CultureInfo.InvariantCulture),
            level: ParseLevel(m.Groups["level"].ValueSpan),
            message: m.Groups["msg"].ValueSpan.TrimStart().ToString(),
            raw: line);
    }

    // Cheap checks first, so continuation lines never reach a regex.
    // "2026-12-10 09:38:14 p[1] <X>:" is the shortest pymobiledevice3 line.
    private static bool LooksLikePymobiledevice3(string s) =>
        s.Length >= 29 && char.IsAsciiDigit(s[0]) && s[4] == '-' && s[7] == '-' && s[10] == ' ';

    // "Dec 10 09:38:14 p[1] <X>:", the same columns idevicesyslog checks.
    private static bool LooksLikeIdevicesyslog(string s) =>
        s.Length >= 25 && char.IsAsciiLetterUpper(s[0]) && s[3] == ' ' && s[6] == ' ' && s[15] == ' ';

    private static string Clean(string line)
    {
        if (line.Length > 0 && line[^1] is '\r' or '\n') line = line.TrimEnd('\r', '\n');
        if (line.Contains('\x1B')) line = AnsiRegex().Replace(line, "");
        return line;
    }

    private static LogEntry Standalone(string line) => new("", "", null, 0, LogLevel.Unknown, line);

    private string Name(ReadOnlySpan<char> name)
    {
        if (_nameLookup.TryGetValue(name, out var known)) return known;
        if (_names.Count >= MaxNames) _names.Clear();
        var s = name.ToString();
        _names[s] = s;
        return s;
    }
}

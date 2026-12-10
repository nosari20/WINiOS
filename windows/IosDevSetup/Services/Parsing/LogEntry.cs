namespace IosDevSetup.Services;

/// <summary>Severity of a device log entry, from least to most severe; <see cref="Unknown"/> comes last.</summary>
public enum LogLevel
{
    /// <summary>os_log debug (pymobiledevice3 DEBUG, idevicesyslog Debug).</summary>
    Debug,
    /// <summary>os_log info (INFO, Info).</summary>
    Info,
    /// <summary>os_log default: pymobiledevice3 prints NOTICE, idevicesyslog Notice.</summary>
    Default,
    /// <summary>os_log error, and idevicesyslog's Warning (os_log has no warning level).</summary>
    Error,
    /// <summary>os_log fault.</summary>
    Fault,
    /// <summary>A line that isn't a log entry (a tool's own output), or a level not recognised.</summary>
    Unknown,
}

/// <summary>
/// One entry of the device log: its first line, plus any continuation lines of a multi-line message.
/// Entries come from <see cref="LogLineParser"/> and are kept in a <see cref="LogBuffer"/>, which sets
/// <see cref="Id"/> and <see cref="Version"/>.
/// </summary>
/// <remarks>
/// Only <see cref="Message"/>, <see cref="Raw"/> and <see cref="LineCount"/> change, while
/// <see cref="LogLineParser.Feed"/> appends continuation lines to the newest entry. They are replaced as
/// whole strings, so a reader on another thread sees either the old or the new text.
/// </remarks>
public sealed class LogEntry
{
    public LogEntry(string time, string process, string? subsystem, int pid, LogLevel level, string message, string? raw = null)
    {
        Time = time;
        Process = process;
        Subsystem = string.IsNullOrEmpty(subsystem) ? null : subsystem;
        Pid = pid;
        Level = level;
        Message = message;
        Raw = raw ?? message;
    }

    /// <summary>Set by <see cref="LogBuffer.Add"/>: 1, 2, 3... in the order entries were added; 0 before.</summary>
    public long Id { get; internal set; }

    /// <summary>The <see cref="LogBuffer.Version"/> at which this entry was added or last grew.</summary>
    public long Version { get; internal set; }

    /// <summary>
    /// Time as printed: "2026-12-10 09:38:14.748617" (pymobiledevice3) or "Dec 10 09:38:14"
    /// (idevicesyslog). Empty for lines that aren't log entries.
    /// </summary>
    public string Time { get; }

    /// <summary>Process name ("replayd", "ScreenCastBroadcast"); empty for lines that aren't log entries.</summary>
    public string Process { get; }

    /// <summary>
    /// What both tools print in braces or parentheses after the process: the image (library, framework or
    /// executable) that logged the message, such as "ReplayKit" or "libxpc.dylib". Null when there is none:
    /// idevicesyslog leaves it out when it is the process itself, and prints "kernel()".
    /// </summary>
    public string? Subsystem { get; }

    public int Pid { get; }

    public LogLevel Level { get; }

    /// <summary>The message, without the space after "&lt;Level&gt;:"; continuation lines follow after "\n".</summary>
    public string Message { get; private set; }

    /// <summary>The full text as received (colours removed), continuation lines included, joined by "\n".</summary>
    public string Raw { get; private set; }

    /// <summary>Number of lines in <see cref="Raw"/>: 1, plus one per continuation line.</summary>
    public int LineCount { get; private set; } = 1;

    /// <summary>Appends a continuation line, after <paramref name="blankLines"/> empty lines.</summary>
    internal void Append(string line, int blankLines)
    {
        var separator = blankLines == 0 ? "\n" : new string('\n', blankLines + 1);
        Message = string.Concat(Message, separator, line);
        Raw = string.Concat(Raw, separator, line);
        LineCount += blankLines + 1;
    }

    public override string ToString() => Raw;
}

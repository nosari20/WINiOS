using System.Text;

namespace IosDevSetup.Services;

/// <summary>
/// The log command: its options, its filter (the app and its extensions, a minimum level, a text) and how an
/// entry is printed, one entry per line: <c>HH:mm:ss.fff LEVEL Process[pid] Subsystem: message</c>, continuation
/// lines of a multi-line message after it, indented by 4.
/// </summary>
public static class LogFormat
{
    public const string LevelOption = "--level", AllProcessesOption = "--all-processes", GrepOption = "--grep";

    /// <summary>How long log follows without --for or --until, when it had to start the stream (no history to print).</summary>
    public static readonly TimeSpan DefaultFollow = TimeSpan.FromSeconds(10);

    /// <summary>What log says without a project and without --all-processes (exit 2).</summary>
    public const string NoAppText = "Run log in a project folder, give --project, or use --all-processes.";

    private const string Indent = "    ";

    /// <summary>The --level values, from least to most severe.</summary>
    public static readonly IReadOnlyList<(string Name, LogLevel Level)> Levels =
    [
        ("debug", LogLevel.Debug), ("info", LogLevel.Info), ("notice", LogLevel.Default), ("error", LogLevel.Error), ("fault", LogLevel.Fault),
    ];

    /// <summary>The level of a --level value; null when it isn't one.</summary>
    public static LogLevel? Level(string name) =>
        Levels.FirstOrDefault(l => l.Name == name) is { Name: not null } found ? found.Level : null;

    /// <summary>The entry as the command prints it; continuation lines follow after "\n", indented by 4 (blank ones stay
    /// blank). An entry that isn't a log line (the tool's own output) is printed as it came.</summary>
    public static string Line(LogEntry e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var lines = e.Message.Split('\n');
        var text = new StringBuilder();
        if (e.Process.Length > 0)
        {
            text.Append(ShortTime(e.Time)).Append(' ').Append(LevelName(e.Level)).Append(' ')
                .Append(e.Process).Append('[').Append(e.Pid).Append("] ");
            if (e.Subsystem is { } sub && sub != e.Process) text.Append(sub).Append(": ");
        }
        text.Append(lines[0]);
        foreach (var line in lines.Skip(1))
        {
            text.Append('\n');
            if (line.Length > 0) text.Append(Indent).Append(line);
        }
        return text.ToString();
    }

    private static string LevelName(LogLevel level) => level switch
    {
        LogLevel.Debug => "DEBUG",
        LogLevel.Info => "INFO",
        LogLevel.Default => "NOTICE",
        LogLevel.Error => "ERROR",
        LogLevel.Fault => "FAULT",
        _ => "OTHER",
    };

    // "2026-12-10 09:38:14.748617" → "09:38:14.748"; "Dec 10 09:38:14" → "09:38:14".
    private static string ShortTime(string time)
    {
        var space = time.LastIndexOf(' ');
        var clock = space >= 0 ? time[(space + 1)..] : time;
        return clock.Length > 12 ? clock[..12] : clock;
    }

    /// <summary>The entries log prints: <paramref name="app"/> and its extensions (every process with
    /// <paramref name="allProcesses"/>), <paramref name="level"/> and above (default info: debug hidden), and, with
    /// <paramref name="grep"/>, those whose message, process or subsystem contains it (case-insensitive).</summary>
    public static LogFilter Filter(string? app, string? level, string? grep, bool allProcesses) =>
        new LogFilter
        {
            App = allProcesses ? null : app,
            Text = string.IsNullOrEmpty(grep) ? null : grep,
        }.WithMinimumLevel(level is { } name && Level(name) is { } min ? min : LogLevel.Info);

    /// <summary>What's wrong with log's options (checked before the window starts, and again there); null when fine.</summary>
    public static string? RequestError(AgentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Value(LevelOption) is { } level && Level(level) == null)
            return $"Unknown value for {LevelOption}: {level} ({string.Join(", ", Levels.Select(l => l.Name).SkipLast(1))} or {Levels[^1].Name}).";
        if (request.Value(GrepOption) is { Length: 0 }) return $"{GrepOption} needs a text.";
        if (request.Value(FollowLimit.ForOption) is { } text && Durations.Parse(text) == null) return FollowLimit.BadDuration(text);
        if (request.Value(FollowLimit.UntilOption) is { Length: 0 }) return $"{FollowLimit.UntilOption} needs a text.";
        foreach (var option in new[] { FollowLimit.ForOption, FollowLimit.UntilOption })
            if (request.Has(option) && !request.Wait) return $"{option} needs to wait: leave out {CommandSpecs.NoWaitOption}.";
        return null;
    }

    /// <summary>How long log follows new entries: --for and --until as given; without them, <see cref="DefaultFollow"/>
    /// when no stream ran for the request (log starts or widens it, see <see cref="Covers"/>), else not at all
    /// (null: print the buffer and end).</summary>
    public static FollowLimit? Follow(AgentRequest request, bool streamRunning)
    {
        ArgumentNullException.ThrowIfNull(request);
        var forDuration = request.Value(FollowLimit.ForOption) is { } text ? Durations.Parse(text) : null;
        var until = request.Value(FollowLimit.UntilOption);
        return forDuration == null && until == null && streamRunning ? null : new FollowLimit(forDuration, until, DefaultFollow);
    }

    /// <summary>The running stream reads what a log command asks for: all processes, or an app whose processes
    /// it streams (<paramref name="requestApp"/> starts with the stream's app; null: all processes). A stream that
    /// doesn't counts as not running: the command holds it for its own app and follows.</summary>
    public static bool Covers(bool streamRunning, string? streamApp, string? requestApp) =>
        streamRunning && (streamApp == null || (requestApp != null && requestApp.StartsWith(streamApp, StringComparison.Ordinal)));

    /// <summary>log's result line.</summary>
    public static string Result(int count) => $"{count} log lines.";
}

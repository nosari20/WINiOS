namespace IosDevSetup.Services;

/// <summary>A set of <see cref="LogLevel"/>s, one bit each.</summary>
[Flags]
public enum LogLevels
{
    None = 0,
    Debug = 1 << (int)LogLevel.Debug,
    Info = 1 << (int)LogLevel.Info,
    Default = 1 << (int)LogLevel.Default,
    Error = 1 << (int)LogLevel.Error,
    Fault = 1 << (int)LogLevel.Fault,
    Unknown = 1 << (int)LogLevel.Unknown,
}

/// <summary>
/// Which log entries to show. Immutable: change it with <c>with { ... }</c> or the With methods, and compare
/// two filters with ==. Every condition that is set must hold. The defaults suit following an app: everything
/// except Debug.
/// </summary>
public sealed record LogFilter
{
    /// <summary>Shows every entry.</summary>
    public static LogFilter All { get; } = new() { HiddenLevels = LogLevels.None };

    /// <summary>The default filter (Debug hidden), limited to <paramref name="app"/> and its extensions.</summary>
    public static LogFilter ForApp(string? app) => new() { App = app };

    /// <summary>Levels not shown. Default: Debug.</summary>
    public LogLevels HiddenLevels { get; init; } = LogLevels.Debug;

    /// <summary>
    /// Null or empty for all processes. Otherwise an app's process name: that process and the processes
    /// whose name starts with it, its extensions ("ScreenCast" also shows "ScreenCastBroadcast"). Case-sensitive,
    /// like process names. Lines that aren't log entries have no process, so this hides them.
    /// </summary>
    public string? App { get; init; }

    /// <summary>Null or empty for any; otherwise the entry's subsystem must contain it (case-insensitive).</summary>
    public string? Subsystem { get; init; }

    /// <summary>
    /// Null or empty for any; otherwise the message (continuation lines included), process or subsystem must
    /// contain it (case-insensitive), or must not when <see cref="ExcludeText"/> is set.
    /// </summary>
    public string? Text { get; init; }

    /// <summary>Show only entries that don't contain <see cref="Text"/>.</summary>
    public bool ExcludeText { get; init; }

    /// <summary>The search as typed: <see cref="Text"/>, with a leading "!" when it is excluded.</summary>
    public string Search => string.IsNullOrEmpty(Text) ? "" : ExcludeText ? "!" + Text : Text;

    public bool IsVisible(LogLevel level) => (HiddenLevels & Bit(level)) == 0;

    /// <summary>Shows or hides one level (a level chip).</summary>
    public LogFilter WithLevel(LogLevel level, bool visible) =>
        this with { HiddenLevels = visible ? HiddenLevels & ~Bit(level) : HiddenLevels | Bit(level) };

    /// <summary>Shows <paramref name="minimum"/> and the levels above it, hides the ones below. Unknown is left as it is.</summary>
    public LogFilter WithMinimumLevel(LogLevel minimum)
    {
        var hidden = HiddenLevels & LogLevels.Unknown;
        for (var level = LogLevel.Debug; level < minimum && level < LogLevel.Unknown; level++) hidden |= Bit(level);
        return this with { HiddenLevels = hidden };
    }

    /// <summary>
    /// Sets the text search from a search box: "timeout" shows entries containing it, "!timeout" entries that
    /// don't. Surrounding spaces are ignored; "" or "!" alone clears it.
    /// </summary>
    public LogFilter WithSearch(string? search)
    {
        var s = search.AsSpan().Trim();
        var exclude = s.StartsWith('!');
        if (exclude) s = s[1..].TrimStart();
        return s.IsEmpty
            ? this with { Text = null, ExcludeText = false }
            : this with { Text = s.ToString(), ExcludeText = exclude };
    }

    public bool Matches(LogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if ((HiddenLevels & Bit(entry.Level)) != 0) return false;
        if (!string.IsNullOrEmpty(App) && !entry.Process.StartsWith(App, StringComparison.Ordinal)) return false;
        if (!string.IsNullOrEmpty(Subsystem)
            && (entry.Subsystem == null || !entry.Subsystem.Contains(Subsystem, StringComparison.OrdinalIgnoreCase)))
            return false;
        if (!string.IsNullOrEmpty(Text))
        {
            var found = entry.Message.Contains(Text, StringComparison.OrdinalIgnoreCase)
                        || entry.Process.Contains(Text, StringComparison.OrdinalIgnoreCase)
                        || (entry.Subsystem?.Contains(Text, StringComparison.OrdinalIgnoreCase) ?? false);
            if (found == ExcludeText) return false;
        }
        return true;
    }

    private static LogLevels Bit(LogLevel level) => (LogLevels)(1 << (int)level);
}

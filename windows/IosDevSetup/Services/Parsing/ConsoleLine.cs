using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

public enum LineKind { Normal, Header, Command, Error, Warning, Success }

/// <summary>One line of an output console: its text, what kind of line it is, and the source
/// location it mentions (a compiler diagnostic, a crash frame...), mapped to a Windows path.</summary>
public sealed partial class ConsoleLine
{
    public required string Text { get; set; }
    public LineKind Kind { get; init; }
    public string? File { get; init; }
    public int Line { get; init; }
    public int Column { get; init; }
    public bool HasFile => File != null;

    // /mnt/c/x/File.swift:12:5, C:\x\File.swift:12, /home/u/p/File.swift:3 (a path, then :line[:col]).
    [GeneratedRegex(@"(?<path>(?:[A-Za-z]:[\\/]|/)[^\s:""'<>|*?]+\.[A-Za-z0-9]+):(?<line>\d+)(?::(?<col>\d+))?")]
    private static partial Regex LocationRegex();

    [GeneratedRegex(@"(^|\s)(error|fatal error):\s", RegexOptions.IgnoreCase)]
    private static partial Regex ErrorRegex();

    [GeneratedRegex(@"(^|\s)warning:\s", RegexOptions.IgnoreCase)]
    private static partial Regex WarningRegex();

    /// <summary>Reads a line; WSL paths become Windows paths (<paramref name="baseDir"/> for relative ones).</summary>
    public static ConsoleLine Parse(string text, string? baseDir = null, string distro = "Ubuntu")
    {
        var kind = text.StartsWith("=====", StringComparison.Ordinal) ? LineKind.Header
            : text.StartsWith("> ", StringComparison.Ordinal) ? LineKind.Command
            : ErrorRegex().IsMatch(text) || text.StartsWith("Error: ", StringComparison.Ordinal) ? LineKind.Error
            : WarningRegex().IsMatch(text) ? LineKind.Warning
            : text.StartsWith("Build complete", StringComparison.Ordinal) || text.StartsWith("Build of product", StringComparison.Ordinal) ? LineKind.Success
            : LineKind.Normal;
        string? file = null;
        int line = 0, column = 0;
        if (text.Length < 2000 && LocationRegex().Match(text) is { Success: true } m)
        {
            file = PathMap.ToWindows(m.Groups["path"].Value, baseDir, distro);
            line = int.TryParse(m.Groups["line"].Value, out var l) ? l : 0;
            column = m.Groups["col"].Success && int.TryParse(m.Groups["col"].Value, out var c) ? c : 0;
        }
        return new ConsoleLine { Text = text, Kind = kind, File = file, Line = line, Column = column };
    }

    /// <summary>Progress bars print many lines ("Installing 40%"): only the latest one is kept.</summary>
    public static bool IsProgress(string line) => line.Length < 240 && ProgressRegex().IsMatch(line);

    [GeneratedRegex(@"\d+(\.\d+)?\s?%")]
    private static partial Regex ProgressRegex();

    /// <summary>The new line replaces the previous one (same progress bar).</summary>
    public static bool Replaces(string previous, string line) =>
        IsProgress(line) && IsProgress(previous) && line.Length > 6 && previous.StartsWith(line[..6], StringComparison.Ordinal);
}

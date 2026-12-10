using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

public enum IssueSeverity { Error, Warning }

/// <summary>A compiler or tool diagnostic found in build output.</summary>
public sealed partial class Issue
{
    public IssueSeverity Severity { get; set; }
    public string Message { get; set; } = "";
    /// <summary>Windows path of the source file, or null when the diagnostic has no location.</summary>
    public string? File { get; set; }
    public int Line { get; set; }
    public int Column { get; set; }
    /// <summary>"note:" lines that follow it.</summary>
    public List<string> Notes { get; } = [];

    public bool IsError => Severity == IssueSeverity.Error;
    public string FileName => File == null ? "" : Path.GetFileName(File);

    /// <summary>"ContentView.swift:12:5", or "" without a location.</summary>
    public string Location => File == null ? ""
        : Column > 0 ? $"{FileName}:{Line}:{Column}"
        : Line > 0 ? $"{FileName}:{Line}" : FileName;

    /// <summary>Message, notes and the full path, for a tooltip or the clipboard.</summary>
    public string Details
    {
        get
        {
            var parts = new List<string> { Message };
            parts.AddRange(Notes.Select(n => "note: " + n));
            if (File != null) parts.Add(Column > 0 ? $"{File}:{Line}:{Column}" : Line > 0 ? $"{File}:{Line}" : File);
            return string.Join("\n", parts);
        }
    }
}

/// <summary>
/// Collects errors and warnings from build output, one line at a time. <see cref="Feed"/> may be
/// called from several threads (stdout and stderr are read in parallel).
/// </summary>
public sealed partial class IssueParser
{
    public const int MaxIssues = 2000;

    // /mnt/c/App/Sources/App/ContentView.swift:6:9: error: cannot find 'x' in scope
    [GeneratedRegex(@"^(?<file>[^\s:][^:]*?):(?<line>\d+)(?::(?<col>\d+))?: (?<sev>error|fatal error|warning|note): (?<msg>.+)$")]
    private static partial Regex LocatedRegex();

    // error: link command failed ... / ld: warning: ... / Error: (xtool)
    [GeneratedRegex(@"^(?:(?<tool>[\w.+-]+): )?(?<sev>error|fatal error|warning|Error): (?<msg>.+)$")]
    private static partial Regex GeneralRegex();

    // Summaries of errors already listed, and xtool's closing line.
    [GeneratedRegex(@"failed with a nonzero exit code|^Build failed$|^exited\(-?\d+\)$|^Build failed with \d+ error", RegexOptions.IgnoreCase)]
    private static partial Regex SummaryRegex();

    private readonly object _gate = new();
    private readonly List<Issue> _issues = [];
    private readonly HashSet<string> _seen = [];
    private Issue? _last;
    private int _version;

    /// <summary>Windows folder that relative paths start from (the project).</summary>
    public string? BaseDir { get; set; }

    /// <summary>WSL distribution, for Linux paths outside /mnt.</summary>
    public string Distro { get; set; } = "Ubuntu";

    /// <summary>Goes up each time the list changes (a cheap way to poll from the UI).</summary>
    public int Version => Volatile.Read(ref _version);

    public void Clear()
    {
        lock (_gate)
        {
            _issues.Clear();
            _seen.Clear();
            _last = null;
            _version++;
        }
    }

    public IReadOnlyList<Issue> Snapshot()
    {
        lock (_gate) return _issues.ToArray();
    }

    public (int Errors, int Warnings) Counts()
    {
        lock (_gate) return (_issues.Count(i => i.IsError), _issues.Count(i => !i.IsError));
    }

    /// <summary>Reads one output line (ANSI colours already removed). Returns the new issue, if any.</summary>
    public Issue? Feed(string line)
    {
        if (string.IsNullOrEmpty(line) || line.Length > 4000) return null;
        line = line.TrimEnd();

        var m = LocatedRegex().Match(line);
        if (m.Success)
        {
            var severity = m.Groups["sev"].Value;
            var message = m.Groups["msg"].Value.Trim();
            var file = PathMap.ToWindows(m.Groups["file"].Value, BaseDir, Distro);
            var lineNo = int.Parse(m.Groups["line"].Value);
            var col = m.Groups["col"].Success ? int.Parse(m.Groups["col"].Value) : 0;
            if (severity == "note")
            {
                lock (_gate)
                {
                    if (_last == null || _last.Notes.Count >= 20) return null;
                    _last.Notes.Add(file == null ? message : $"{message} ({Path.GetFileName(file)}:{lineNo})");
                    _version++;
                }
                return null;
            }
            return Add(new Issue
            {
                Severity = severity == "warning" ? IssueSeverity.Warning : IssueSeverity.Error,
                Message = message,
                File = file,
                Line = lineNo,
                Column = col,
            });
        }

        m = GeneralRegex().Match(line);
        if (!m.Success) return null;
        var text = m.Groups["msg"].Value.Trim();
        if (SummaryRegex().IsMatch(text)) return null;
        var tool = m.Groups["tool"].Success ? m.Groups["tool"].Value + ": " : "";
        return Add(new Issue
        {
            Severity = m.Groups["sev"].Value == "warning" ? IssueSeverity.Warning : IssueSeverity.Error,
            Message = tool + text,
        });
    }

    private Issue? Add(Issue issue)
    {
        var key = $"{issue.Severity}|{issue.File}|{issue.Line}|{issue.Column}|{issue.Message}";
        lock (_gate)
        {
            if (_issues.Count >= MaxIssues || !_seen.Add(key)) return null;
            _issues.Add(issue);
            _last = issue;
            _version++;
        }
        return issue;
    }
}

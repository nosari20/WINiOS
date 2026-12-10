using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

/// <summary>
/// Reads iOS crash and diagnostic reports (.ips): a one-line JSON header followed by a body that is
/// JSON (crashes, jetsam events) or text (resource reports, low battery logs). Never throws on
/// content: an unknown or damaged report gives <see cref="CrashKind.Other"/> with what the header says.
/// </summary>
public static partial class CrashReportParser
{
    private const int MaxReasonLength = 300;
    private const int MaxKillsShown = 3;

    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    // "LowBatteryLog-2026-11-17-090545.ips", "PerfPowerServices.cpu_resource-2026-11-22-150241.ips"
    [GeneratedRegex(@"^(?<name>.+?)-\d{4}-\d{2}-\d{2}-\d{2}")]
    private static partial Regex FileNameRegex();

    // "2026-11-22 14:50:28.23 +0100", "2026-11-22T14:50:28Z"
    [GeneratedRegex(@"^(?<date>\d{4}-\d{2}-\d{2})[ T](?<time>\d{2}:\d{2}:\d{2})(?<frac>\.\d+)?\s*(?:(?<sign>[+-])(?<oh>\d{2}):?(?<om>\d{2})|Z)?$")]
    private static partial Regex TimeRegex();

    // "Exception Type:  EXC_CRASH (SIGABRT)" in a text body.
    [GeneratedRegex(@"^(?<key>[A-Za-z][A-Za-z /]*?):[ \t]+(?<value>\S.*)$")]
    private static partial Regex TextFieldRegex();

    // "EXC_CRASH (SIGABRT)"
    [GeneratedRegex(@"^(?<type>\S+)(?: \((?<signal>SIG\w+)\))?")]
    private static partial Regex TextExceptionRegex();

    // Application Specific Information that says what went wrong, rather than "abort() called".
    [GeneratedRegex(@"Fatal error|Precondition failed|Assertion failed|Terminating app|reason:", RegexOptions.IgnoreCase)]
    private static partial Regex StrongAsiRegex();

    /// <summary>Reads an .ips file. I/O errors (missing or locked file) are thrown as usual.</summary>
    /// <param name="appName">The app's executable name, to mark its frames; null to guess from paths.</param>
    public static CrashReport ParseFile(string path, string? appName = null)
    {
        return Parse(File.ReadAllText(path), appName, path);
    }

    /// <summary>Reads the text of an .ips report.</summary>
    /// <param name="appName">The app's executable name, to mark its frames; null to guess from paths.</param>
    public static CrashReport Parse(string text, string? appName = null) => Parse(text, appName, null);

    private static CrashReport Parse(string? text, string? appName, string? filePath)
    {
        var report = new CrashReport { FilePath = filePath };
        text = (text ?? "").TrimStart((char)0xFEFF, ' ', '\t', '\r', '\n'); // a byte order mark, blank lines

        var header = new Fields();
        string bodyText;
        var newline = text.IndexOf('\n');
        var firstLine = newline < 0 ? text : text[..newline];
        if (TryReadObject(firstLine, header))
            bodyText = newline < 0 ? "" : text[(newline + 1)..];
        else
            bodyText = text; // no header line: maybe a single JSON object, maybe text

        report.BugType = header.String("bug_type") ?? "";
        report.OsVersion = header.String("os_version");
        report.BundleId = header.String("bundleID");
        report.AppVersion = VersionText(header.String("app_version"), header.String("build_version"));
        var headerName = header.String("app_name") ?? header.String("name");
        report.Time = ParseTime(header.String("timestamp")); // when the report was written; the body may know better

        var body = bodyText.TrimStart();
        var parsedJson = false;
        if (body.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(body, JsonOptions);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    parsedJson = true;
                    ReadJsonBody(report, doc.RootElement, appName);
                }
            }
            catch (JsonException) { }
        }
        if (!parsedJson) ReadTextBody(report, bodyText);

        if (report.Kind == CrashKind.Other)
            report.Kind = report.BugType switch
            {
                "309" or "109" => CrashKind.AppCrash,
                "298" => CrashKind.Jetsam,
                "145" or "202" => CrashKind.Resource,
                _ => (headerName ?? filePath ?? "").Contains("_resource", StringComparison.OrdinalIgnoreCase)
                    ? CrashKind.Resource : CrashKind.Other,
            };

        if (string.IsNullOrEmpty(report.Process))
            report.Process = headerName
                ?? (report.Kind == CrashKind.Jetsam ? "JetsamEvent" : null)
                ?? NameFromFile(filePath)
                ?? KnownName(report.BugType)
                ?? (report.BugType.Length > 0 ? "Report" : "Unknown");
        return report;
    }

    // ---- JSON bodies ----

    private static void ReadJsonBody(CrashReport report, JsonElement root, string? appName)
    {
        if (report.BugType.Length == 0) report.BugType = Str(root, "bug_type") ?? "";

        if (root.TryGetProperty("processes", out var processes) && processes.ValueKind == JsonValueKind.Array
            && (report.BugType == "298" || root.TryGetProperty("largestProcess", out _)))
        {
            ReadJetsam(report, root, processes);
            return;
        }

        var isCrash = report.BugType is "309" or "109"
            || (root.TryGetProperty("exception", out _) && root.TryGetProperty("threads", out _));
        if (!isCrash)
        {
            // Stackshots and others: the time and a reason, if they say.
            report.Time = ParseTime(Str(root, "captureTime") ?? Str(root, "date")) ?? report.Time;
            report.OsVersion ??= Str(root, "build");
            report.Reason = OneLine(Str(root, "reason"));
            return;
        }

        report.Kind = CrashKind.AppCrash;
        report.Process = Str(root, "procName") ?? "";
        report.Time = ParseTime(Str(root, "captureTime")) ?? report.Time;

        if (root.TryGetProperty("bundleInfo", out var bundle) && bundle.ValueKind == JsonValueKind.Object)
        {
            report.BundleId ??= Str(bundle, "CFBundleIdentifier");
            report.AppVersion ??= VersionText(Str(bundle, "CFBundleShortVersionString"), Str(bundle, "CFBundleVersion"));
        }
        if (report.OsVersion == null && root.TryGetProperty("osVersion", out var os) && os.ValueKind == JsonValueKind.Object)
        {
            var train = Str(os, "train");
            var build = Str(os, "build");
            report.OsVersion = train == null ? build : build == null ? train : $"{train} ({build})";
        }

        JsonElement exception = default;
        var hasException = root.TryGetProperty("exception", out exception) && exception.ValueKind == JsonValueKind.Object;
        if (hasException)
        {
            report.ExceptionType = Str(exception, "type");
            report.Signal = Str(exception, "signal");
        }

        var images = ReadImages(root, appName);

        if (root.TryGetProperty("threads", out var threads) && threads.ValueKind == JsonValueKind.Array)
        {
            var count = threads.GetArrayLength();
            var index = -1;
            if (U64(root, "faultingThread") is { } faulting && faulting < (ulong)count) index = (int)faulting;
            if (index < 0)
            {
                var i = 0;
                foreach (var thread in threads.EnumerateArray())
                {
                    if (thread.ValueKind == JsonValueKind.Object && Bool(thread, "triggered")) { index = i; break; }
                    i++;
                }
            }
            if (index >= 0)
            {
                var thread = threads[index];
                report.CrashedThreadIndex = index;
                if (thread.ValueKind == JsonValueKind.Object)
                {
                    report.CrashedThreadName = Str(thread, "name") ?? Str(thread, "queue");
                    if (thread.TryGetProperty("frames", out var frames)) report.CrashedThread = ReadFrames(frames, images);
                }
            }
        }

        if (root.TryGetProperty("lastExceptionBacktrace", out var leb) && leb.ValueKind == JsonValueKind.Array)
            report.LastExceptionBacktrace = ReadFrames(leb, images);

        report.Reason = CrashReason(root, exception, hasException);
    }

    private static void ReadJetsam(CrashReport report, JsonElement root, JsonElement processes)
    {
        report.Kind = CrashKind.Jetsam;
        report.Time = ParseTime(Str(root, "date")) ?? report.Time;
        report.OsVersion ??= Str(root, "build");

        var kills = new List<(string Name, string Reason)>();
        foreach (var process in processes.EnumerateArray())
        {
            if (process.ValueKind != JsonValueKind.Object) continue;
            var reason = Str(process, "reason");
            if (string.IsNullOrEmpty(reason)) continue;
            kills.Add((Str(process, "name") ?? "?", reason));
        }
        report.KilledProcesses = kills.Select(k => k.Name).ToList();

        var parts = new List<string>();
        if (kills.Count > 0)
        {
            var shown = string.Join(", ", kills.Take(MaxKillsShown).Select(k => $"{k.Name} ({k.Reason})"));
            if (kills.Count > MaxKillsShown) shown += $" and {kills.Count - MaxKillsShown} more";
            parts.Add("killed " + shown);
        }
        if (Str(root, "largestProcess") is { Length: > 0 } largest) parts.Add("largest process " + largest);
        report.Reason = parts.Count > 0 ? string.Join("; ", parts) : null;
    }

    private sealed record ImageInfo(string Name, string? Path, string? Uuid, ulong Base, bool IsApp);

    private static List<ImageInfo?> ReadImages(JsonElement root, string? appName)
    {
        var images = new List<ImageInfo?>();
        if (!root.TryGetProperty("usedImages", out var used) || used.ValueKind != JsonValueKind.Array) return images;
        foreach (var image in used.EnumerateArray())
        {
            if (image.ValueKind != JsonValueKind.Object) { images.Add(null); continue; }
            var path = Str(image, "path");
            var name = Str(image, "name") ?? (path != null ? CrashFrame.FileNameOf(path) : null) ?? "???";
            images.Add(new ImageInfo(name, path, Str(image, "uuid"), U64(image, "base") ?? 0,
                IsAppImage(name, path, appName)));
        }
        return images;
    }

    /// <summary>
    /// The app's own code: the named app's executable or anything inside its .app (extensions,
    /// frameworks). Without a name, any binary inside a .app that isn't a system app.
    /// </summary>
    private static bool IsAppImage(string name, string? path, string? appName)
    {
        if (!string.IsNullOrEmpty(appName))
            return string.Equals(name, appName, StringComparison.OrdinalIgnoreCase)
                || (path?.Contains("/" + appName + ".app/", StringComparison.OrdinalIgnoreCase) ?? false);
        return path != null && path.Contains(".app/", StringComparison.Ordinal)
            && !path.StartsWith("/System/", StringComparison.Ordinal)
            && !path.StartsWith("/Applications/", StringComparison.Ordinal)
            && !path.StartsWith("/usr/", StringComparison.Ordinal)
            && !path.StartsWith("/Developer/", StringComparison.Ordinal);
    }

    private static List<CrashFrame> ReadFrames(JsonElement frames, List<ImageInfo?> images)
    {
        var list = new List<CrashFrame>();
        if (frames.ValueKind != JsonValueKind.Array) return list;
        foreach (var f in frames.EnumerateArray())
        {
            if (f.ValueKind != JsonValueKind.Object) continue;
            var imageIndex = U64(f, "imageIndex");
            var image = imageIndex is { } ix && ix < (ulong)images.Count ? images[(int)ix] : null;
            var line = U64(f, "sourceLine");
            list.Add(new CrashFrame
            {
                Index = list.Count,
                Image = image?.Name ?? "???",
                ImagePath = image?.Path,
                ImageUuid = image?.Uuid,
                ImageBase = image?.Base ?? 0,
                ImageOffset = U64(f, "imageOffset") ?? 0,
                Symbol = NullIfEmpty(Str(f, "symbol")),
                SymbolOffset = U64(f, "symbolLocation"),
                File = NullIfEmpty(Str(f, "sourceFile")),
                Line = line is > 0 and <= int.MaxValue ? (int)line : null,
                IsAppImage = image?.IsApp ?? false,
            });
        }
        return list;
    }

    /// <summary>The most telling explanation the report has, as one line.</summary>
    private static string? CrashReason(JsonElement root, JsonElement exception, bool hasException)
    {
        var asi = new List<string>();
        if (root.TryGetProperty("asi", out var asiObj) && asiObj.ValueKind == JsonValueKind.Object)
            foreach (var entry in asiObj.EnumerateObject())
            {
                if (entry.Value.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in entry.Value.EnumerateArray())
                        if (item.ValueKind == JsonValueKind.String) asi.Add(item.GetString()!);
                }
                else if (entry.Value.ValueKind == JsonValueKind.String) asi.Add(entry.Value.GetString()!);
            }
        asi = asi.Select(OneLine).OfType<string>()
            .Where(s => !s.StartsWith("dyld4 config:", StringComparison.Ordinal) && !s.StartsWith("dyld config:", StringComparison.Ordinal))
            .ToList();

        // 1. A Swift fatal error or an uncaught exception's message.
        if (asi.FirstOrDefault(s => StrongAsiRegex().IsMatch(s)) is { } strong) return strong;

        JsonElement termination = default;
        var hasTermination = root.TryGetProperty("termination", out termination) && termination.ValueKind == JsonValueKind.Object;

        // 2. Why the system ended it: watchdog, dyld (missing library), code signing.
        if (hasTermination && termination.TryGetProperty("reasons", out var reasons) && reasons.ValueKind == JsonValueKind.Array)
            foreach (var item in reasons.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String && OneLine(Explanation(item.GetString()!)) is { } reason)
                    return reason;

        // 3. What the processor said: "KERN_INVALID_ADDRESS at 0x0000000000000010".
        if (hasException)
        {
            var subtype = OneLine(Str(exception, "subtype"));
            var message = OneLine(Str(exception, "message"));
            if (subtype != null || message != null)
                return subtype != null && message != null ? OneLine($"{subtype}: {message}") : subtype ?? message;
        }

        // 4. Other application specific information ("abort() called").
        if (asi.Count > 0) return asi[0];

        // 5. The signal's description ("Trace/BPT trap: 5").
        return hasTermination ? OneLine(Str(termination, "indicator")) : null;
    }

    // "<RBSTerminateContext| domain:10 code:0x8BADF00D explanation:scene-update watchdog transgression: ...>"
    private static string Explanation(string reason)
    {
        var at = reason.IndexOf("explanation:", StringComparison.Ordinal);
        if (at < 0) return reason;
        var explanation = reason[(at + "explanation:".Length)..].TrimEnd();
        return reason.StartsWith('<') && explanation.EndsWith('>') ? explanation[..^1] : explanation;
    }

    // ---- Text bodies ----

    private static void ReadTextBody(CrashReport report, string body)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? exceeding = null;
        foreach (var raw in body.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var match = TextFieldRegex().Match(line);
            if (!match.Success) continue;
            var key = match.Groups["key"].Value.Trim();
            var value = match.Groups["value"].Value.Trim();
            fields.TryAdd(key, value);
            if (exceeding == null && value.Contains("exceeding limit", StringComparison.Ordinal)) exceeding = value;
        }
        string? Field(string key) => fields.TryGetValue(key, out var v) && v.Length > 0 ? v : null;

        report.Time ??= ParseTime(Field("Date/Time") ?? Field("Date"));
        report.OsVersion ??= Field("OS Version");

        if (Field("Event") is { } resourceEvent)
        {
            // cpu_resource, diskwrites_resource, wakeups_resource
            report.Kind = CrashKind.Resource;
            report.Process = StripPid(Field("Command") ?? Field("Process")) ?? "";
            report.Reason = OneLine(exceeding != null ? $"{resourceEvent}, {exceeding}" : resourceEvent);
        }
        else if (Field("Exception Type") is { } exceptionType)
        {
            // The text crash format (bug_type 109).
            report.Kind = CrashKind.AppCrash;
            report.Process = StripPid(Field("Process")) ?? "";
            report.BundleId ??= Field("Identifier");
            report.AppVersion ??= Field("Version");
            var match = TextExceptionRegex().Match(exceptionType);
            report.ExceptionType = match.Success ? match.Groups["type"].Value : exceptionType;
            report.Signal = match.Success && match.Groups["signal"].Success ? match.Groups["signal"].Value : null;
            report.Reason = OneLine(Field("Exception Reason") ?? Field("Termination Reason") ?? Field("Exception Subtype"));
        }
    }

    // "MyApp [1234]" -> "MyApp"
    private static string? StripPid(string? value)
    {
        if (value == null) return null;
        var at = value.IndexOf(" [", StringComparison.Ordinal);
        return at > 0 ? value[..at] : value;
    }

    // ---- Small helpers ----

    /// <summary>Top-level string and number fields of a JSON object line.</summary>
    private sealed class Fields
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
        public void Set(string key, string value) => _values[key] = value;
        public string? String(string key) => _values.TryGetValue(key, out var v) && v.Length > 0 ? v : null;
    }

    private static bool TryReadObject(string line, Fields into)
    {
        line = line.Trim();
        if (!line.StartsWith('{') || !line.EndsWith('}')) return false;
        try
        {
            using var doc = JsonDocument.Parse(line, JsonOptions);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;
            foreach (var p in doc.RootElement.EnumerateObject())
                if (ScalarText(p.Value) is { } text) into.Set(p.Name, text);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? ScalarText(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => null,
    };

    private static string? Str(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var value) ? ScalarText(value) : null;

    private static bool Bool(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value)
        && (value.ValueKind == JsonValueKind.True
            || (value.ValueKind == JsonValueKind.String && string.Equals(value.GetString(), "true", StringComparison.OrdinalIgnoreCase)));

    /// <summary>A number, or a decimal or "0x" string; null otherwise.</summary>
    private static ulong? U64(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number)
        {
            if (value.TryGetUInt64(out var u)) return u;
            if (value.TryGetDouble(out var d) && d >= 0 && d < ulong.MaxValue) return (ulong)d;
            return null;
        }
        if (value.ValueKind != JsonValueKind.String) return null;
        var s = value.GetString()!.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return ulong.TryParse(s.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) ? hex : null;
        return ulong.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var dec) ? dec : null;
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    /// <summary>First non-empty line, spaces collapsed, cut to a sensible length.</summary>
    private static string? OneLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var line = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        if (line == null) return null;
        var sb = new StringBuilder(line.Length);
        var space = false;
        foreach (var c in line)
        {
            if (char.IsWhiteSpace(c)) { space = true; continue; }
            if (space && sb.Length > 0) sb.Append(' ');
            space = false;
            sb.Append(c);
        }
        var result = sb.ToString();
        return result.Length > MaxReasonLength ? result[..(MaxReasonLength - 1)] + "…" : result;
    }

    private static string? VersionText(string? version, string? build)
    {
        version = NullIfEmpty(version);
        build = NullIfEmpty(build);
        if (version == null) return build;
        return build == null || build == version ? version : $"{version} ({build})";
    }

    /// <summary>"2026-11-22 14:50:28.23 +0100" as written in reports; null when it isn't one.</summary>
    internal static DateTimeOffset? ParseTime(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = TimeRegex().Match(text.Trim());
        if (!m.Success) return null;
        if (!DateTime.TryParseExact(m.Groups["date"].Value + " " + m.Groups["time"].Value, "yyyy-MM-dd HH:mm:ss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            return null;
        if (m.Groups["frac"].Success)
        {
            var digits = m.Groups["frac"].Value[1..];
            digits = digits.Length > 7 ? digits[..7] : digits.PadRight(7, '0');
            local = local.AddTicks(long.Parse(digits, CultureInfo.InvariantCulture));
        }
        var offset = TimeSpan.Zero;
        if (m.Groups["sign"].Success)
        {
            offset = new TimeSpan(int.Parse(m.Groups["oh"].Value, CultureInfo.InvariantCulture),
                int.Parse(m.Groups["om"].Value, CultureInfo.InvariantCulture), 0);
            if (m.Groups["sign"].Value == "-") offset = -offset;
        }
        if (offset.Duration() > TimeSpan.FromHours(14)) return null;
        return new DateTimeOffset(local, offset);
    }

    private static string? NameFromFile(string? path)
    {
        if (path == null) return null;
        var m = FileNameRegex().Match(CrashFrame.FileNameOf(path));
        return m.Success ? m.Groups["name"].Value : null;
    }

    // Names for reports whose header doesn't name a process (seen on iOS 26-27 devices).
    private static string? KnownName(string bugType) => bugType switch
    {
        "120" => "LowBatteryLog",
        "183" => "OTAUpdate",
        "288" => "Stackshot",
        "298" => "JetsamEvent",
        "313" => "SiriSearchFeedback",
        _ => null,
    };
}

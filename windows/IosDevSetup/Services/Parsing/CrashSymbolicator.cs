using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

/// <summary>
/// Symbolicates a crash's app frames with lldb in WSL, as string work only: it builds the lldb
/// command line and reads lldb's output back onto the frames; running lldb is the caller's job.
/// <code>
/// var bin = CrashSymbolicator.AppBinaryPath("/mnt/c/Projects/Hello", "Hello");
/// var frames = report.AppFrames.ToList();
/// var command = CrashSymbolicator.BuildLldbCommand(bin, frames);   // null: nothing to look up
/// var result = await Wsl.CaptureAsync(distro, command);
/// CrashSymbolicator.ApplyLldbOutput(result.Output, frames);         // frames now have Symbol, File, Line
/// var problem = CrashSymbolicator.DescribeLldbError(result.Output); // wrong build, missing binary...
/// </code>
/// lldb loads the binary's __TEXT at the address the image had on the device (the report's
/// "base"), so the device addresses (base + imageOffset) are looked up as they are, whatever the
/// binary's own vmaddr. Frames other than frame 0 hold return addresses, so they are looked up one
/// byte earlier, in the call (as lldb's crashlog does). With the image's UUID from the report, lldb
/// refuses a binary from another build instead of giving wrong lines.
/// </summary>
public static partial class CrashSymbolicator
{
    // "(lldb) image lookup --verbose --address 0x104a411b0"
    [GeneratedRegex(@"^\(lldb\) image lookup\b.*?--address (?<addr>0x[0-9a-fA-F]+)")]
    private static partial Regex LookupEchoRegex();

    // "      Summary: CrashDemo`CrashDemo.ContentView.crash(at: Swift.Int) -> () + 40 at ContentView.swift:17:26"
    [GeneratedRegex(@"^\s*Summary: (?<entry>.+)$")]
    private static partial Regex SummaryRegex();

    // The next inlining levels of a Summary: "               CrashDemo`closure #1 ... + 20 at ContentView.swift:10:17"
    [GeneratedRegex(@"^\s{2,}(?<entry>[^\s`:]+`.+)$")]
    private static partial Regex ContinuationRegex();

    // "  CompileUnit: id = {0x00000000}, file = "/mnt/c/App/Sources/App/ContentView.swift", language = "swift""
    [GeneratedRegex(@"^\s*CompileUnit: .*?\bfile = ""(?<file>[^""]+)""")]
    private static partial Regex CompileUnitRegex();

    // "    LineEntry: [0x0000000104a411b0-0x0000000104a411e4): /mnt/c/App/Sources/App/ContentView.swift:17:26"
    [GeneratedRegex(@"^\s*LineEntry: \[[^)]*\): (?<file>.+?)(?::(?<line>\d+)(?::(?<col>\d+))?)?$")]
    private static partial Regex LineEntryRegex();

    // A Summary entry ending with its location (the last " at "): "... + 40 at ContentView.swift:17:26",
    // "... at <compiler-generated>", "... at <compiler-generated>:5:26"
    [GeneratedRegex(@"^(?<func>.*) at (?<file><compiler-generated>|[^:`]*?\.[A-Za-z0-9+]+)(?::(?<line>\d+)(?::(?<col>\d+))?)?$")]
    private static partial Regex EntryLocationRegex();

    // " + 40" at the end of a function name.
    [GeneratedRegex(@" \+ (?<offset>\d+)$")]
    private static partial Regex OffsetRegex();

    // "closure #1", "implicit closure #2", "helper #1" (a local function).
    [GeneratedRegex(@"^(?:implicit closure|closure|[A-Za-z_][A-Za-z0-9_]*) #\d+")]
    private static partial Regex ClosureRegex();

    // "default argument 0 of ", "generic specialization <...> of " is handled by hand.
    [GeneratedRegex(@"^default argument \d+ of ")]
    private static partial Regex DefaultArgumentRegex();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex IdentifierRegex();

    [GeneratedRegex(@"^(?<label>[A-Za-z_][A-Za-z0-9_]*): ")]
    private static partial Regex ParameterLabelRegex();

    [GeneratedRegex(@"^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}$")]
    private static partial Regex UuidRegex();

    /// <summary>Where xtool puts the app's executable: "&lt;project&gt;/xtool/&lt;App&gt;.app/&lt;App&gt;".</summary>
    /// <param name="projectWslPath">The project folder as a WSL path ("/mnt/c/Projects/Hello").</param>
    /// <param name="product">The app's product name (xtool.yml "product", else the package's library).</param>
    public static string AppBinaryPath(string projectWslPath, string product) =>
        $"{projectWslPath.TrimEnd('/')}/xtool/{product}.app/{product}";

    /// <summary>
    /// Arguments for lldb (after "lldb") that look up the frames of the binary at
    /// <paramref name="appBinaryWslPath"/>: those whose <see cref="CrashFrame.Image"/> is the
    /// binary's file name. An extension or framework of the app is another binary: call again
    /// with its path. Empty when no frame belongs to the binary.
    /// </summary>
    /// <param name="checkUuid">Make lldb refuse a binary whose UUID isn't the one in the report.</param>
    public static IReadOnlyList<string> BuildLldbArguments(string appBinaryWslPath, IEnumerable<CrashFrame> frames,
        bool checkUuid = true)
    {
        var name = PosixFileName(appBinaryWslPath);
        var mine = frames.Where(f => string.Equals(f.Image, name, StringComparison.Ordinal)).ToList();
        if (mine.Count == 0 || name.Length == 0) return [];

        var image = mine[0];
        var load = new StringBuilder("target modules load");
        if (checkUuid && image.ImageUuid != null && UuidRegex().IsMatch(image.ImageUuid))
            load.Append(" --uuid ").Append(image.ImageUuid);
        load.Append(" --file ").Append(LldbQuote(name))
            .Append(CultureInfo.InvariantCulture, $" __TEXT 0x{image.ImageBase:x}");

        var args = new List<string>
        {
            "--batch", "--no-lldbinit",
            "-o", "target create --arch arm64 " + LldbQuote(appBinaryWslPath),
            "-o", load.ToString(),
        };
        // lldb stops at the first command that fails, so only addresses of this image (inside its
        // __TEXT when the build is the right one) are looked up.
        foreach (var address in mine.Where(f => f.ImageBase == image.ImageBase).Select(LookupAddress).Distinct())
            args.AddRange(["-o", string.Create(CultureInfo.InvariantCulture, $"image lookup --verbose --address 0x{address:x}")]);
        return args;
    }

    /// <summary>
    /// The lldb command for a login bash in WSL ("lldb --batch ... 2>&amp;1"), or null when no frame
    /// belongs to the binary. Its output goes to <see cref="ApplyLldbOutput"/>.
    /// </summary>
    public static string? BuildLldbCommand(string appBinaryWslPath, IEnumerable<CrashFrame> frames, bool checkUuid = true)
    {
        var args = BuildLldbArguments(appBinaryWslPath, frames, checkUuid);
        if (args.Count == 0) return null;
        return "lldb " + string.Join(" ", args.Select(BashQuote)) + " 2>&1";
    }

    /// <summary>
    /// Reads lldb's <c>image lookup</c> output and sets <see cref="CrashFrame.Symbol"/>,
    /// <see cref="CrashFrame.File"/> (the full path of the build, a WSL path),
    /// <see cref="CrashFrame.Line"/> and <see cref="CrashFrame.Column"/> of the frames at the looked-up
    /// addresses. For inlined code it picks the level in the function's own source file, so the line
    /// is one of the app's. Returns how many frames changed.
    /// </summary>
    public static int ApplyLldbOutput(string lldbStdout, IList<CrashFrame> frames)
    {
        if (string.IsNullOrEmpty(lldbStdout) || frames.Count == 0) return 0;
        var changed = 0;
        Lookup? current = null;

        void Finish()
        {
            if (current == null) return;
            changed += Apply(current, frames);
            current = null;
        }

        foreach (var raw in lldbStdout.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("(lldb) ", StringComparison.Ordinal))
            {
                Finish();
                var echo = LookupEchoRegex().Match(line);
                if (echo.Success && ulong.TryParse(echo.Groups["addr"].Value.AsSpan(2), NumberStyles.HexNumber,
                        CultureInfo.InvariantCulture, out var address))
                    current = new Lookup(address);
                continue;
            }
            if (current == null) continue;

            Match m;
            if ((m = SummaryRegex().Match(line)).Success)
            {
                current.InSummary = current.Entries.Count == 0;
                if (current.InSummary && ParseEntry(m.Groups["entry"].Value) is { } entry) current.Entries.Add(entry);
            }
            else if (current.InSummary && (m = ContinuationRegex().Match(line)).Success)
            {
                if (ParseEntry(m.Groups["entry"].Value) is { } entry) current.Entries.Add(entry);
            }
            else
            {
                current.InSummary = false;
                if ((m = CompileUnitRegex().Match(line)).Success) current.CompileUnit ??= m.Groups["file"].Value;
                else if ((m = LineEntryRegex().Match(line)).Success) current.LineEntry ??= m.Groups["file"].Value;
            }
        }
        Finish();
        return changed;
    }

    /// <summary>
    /// A sentence for the first error in lldb's output (wrong build, missing binary), or null when
    /// there is none.
    /// </summary>
    public static string? DescribeLldbError(string lldbOutput)
    {
        var error = (lldbOutput ?? "").Split('\n').Select(l => l.Trim())
            .FirstOrDefault(l => l.StartsWith("error:", StringComparison.Ordinal));
        if (error == null) return null;
        if (error.Contains("no modules were found", StringComparison.Ordinal) && error.Contains("uuid=", StringComparison.Ordinal))
            return "The app binary is not the build that crashed (its UUID differs). Symbolicate with the same build, before rebuilding.";
        if (error.Contains("does not exist", StringComparison.Ordinal) || error.Contains("unable to find", StringComparison.Ordinal)
            || error.Contains("No such file", StringComparison.Ordinal))
            return "The app binary was not found. Build the app first. (" + error + ")";
        return error;
    }

    // ---- Reading lookups ----

    private sealed class Lookup(ulong address)
    {
        public ulong Address { get; } = address;
        public List<Entry> Entries { get; } = [];
        public bool InSummary { get; set; }
        public string? CompileUnit { get; set; }
        public string? LineEntry { get; set; }
    }

    /// <summary>One level of a Summary: the function and, when known, where in the source.</summary>
    private sealed record Entry(string Function, ulong? Offset, string? File, int? Line, int? Column);

    // "CrashDemo`closure #1 in ContentView.body.getter : some + 20 [inlined] CrashDemo.ContentView.crash(at: Swift.Int) -> () at ContentView.swift:17:26"
    private static Entry? ParseEntry(string text)
    {
        var tick = text.IndexOf('`');
        if (tick <= 0) return null;
        var rest = text[(tick + 1)..].Trim();

        string? file = null;
        int? line = null, column = null;
        var location = EntryLocationRegex().Match(rest);
        if (location.Success)
        {
            rest = location.Groups["func"].Value;
            var f = location.Groups["file"].Value;
            if (!IsGenerated(f))
            {
                file = f;
                if (location.Groups["line"].Success && int.TryParse(location.Groups["line"].Value, CultureInfo.InvariantCulture, out var l) && l > 0) line = l;
                if (location.Groups["col"].Success && int.TryParse(location.Groups["col"].Value, CultureInfo.InvariantCulture, out var c) && c > 0) column = c;
            }
        }

        // The inlined function is the one at this location; the offset belongs to the outer one.
        var inlined = rest.LastIndexOf(" [inlined] ", StringComparison.Ordinal);
        if (inlined >= 0) rest = rest[(inlined + " [inlined] ".Length)..];
        ulong? offset = null;
        var plus = OffsetRegex().Match(rest);
        if (plus.Success)
        {
            if (inlined < 0 && ulong.TryParse(plus.Groups["offset"].Value, CultureInfo.InvariantCulture, out var o)) offset = o;
            rest = rest[..plus.Index];
        }
        rest = rest.Trim();
        return rest.Length == 0 ? null : new Entry(rest, offset, file, line, column);
    }

    private static int Apply(Lookup lookup, IList<CrashFrame> frames)
    {
        if (lookup.Entries.Count == 0) return 0;
        // Innermost level in the function's own file, else the innermost with a source file.
        var cuName = lookup.CompileUnit != null ? CrashFrame.FileNameOf(lookup.CompileUnit) : null;
        var pick = lookup.Entries.FirstOrDefault(e => e.File != null && cuName != null && e.File == cuName)
            ?? lookup.Entries.FirstOrDefault(e => e.File != null)
            ?? lookup.Entries[0];

        var file = pick.File;
        if (file != null)
        {
            if (lookup.CompileUnit != null && file == cuName) file = lookup.CompileUnit;
            else if (lookup.LineEntry != null && !IsGenerated(lookup.LineEntry) && CrashFrame.FileNameOf(lookup.LineEntry) == file)
                file = lookup.LineEntry;
        }

        var changed = 0;
        foreach (var frame in frames)
        {
            if (LookupAddress(frame) != lookup.Address) continue;
            frame.Symbol = SimplifySymbol(pick.Function);
            frame.SymbolOffset = pick.Offset + (frame.Address - lookup.Address);
            if (file != null)
            {
                frame.File = file;
                frame.Line = pick.Line;
                frame.Column = pick.Column;
            }
            changed++;
        }
        return changed;
    }

    /// <summary>Frame 0 is where it stopped; the others return there, so look inside their call.</summary>
    private static ulong LookupAddress(CrashFrame frame) =>
        frame.Index > 0 && frame.Address > 0 ? frame.Address - 1 : frame.Address;

    private static bool IsGenerated(string file) =>
        file.Contains("<compiler-generated>", StringComparison.Ordinal)
        || CrashFrame.FileNameOf(file).StartsWith("@__swiftmacro_", StringComparison.Ordinal);

    // ---- Swift names ----

    private static readonly (string From, string To)[] Prefixes =
    [
        ("partial apply forwarder for ", "partial apply for "),
        ("partial apply for ", "partial apply for "),
        ("protocol witness for ", "protocol witness for "),
        ("specialized ", "specialized "),
        ("merged ", "merged "),
        ("static ", "static "),
        ("@objc ", "@objc "),
        ("thunk for ", "thunk for "),
    ];

    /// <summary>
    /// Shortens a fully qualified Swift name, as lldb prints it, to the form crash reports use:
    /// "CrashDemo.ContentView.crash(at: Swift.Int) -> ()" becomes "ContentView.crash(at:)", and
    /// "closure #1 () -> () in CrashDemo.ContentView.body.getter : some" becomes
    /// "closure #1 in ContentView.body.getter". Names it doesn't recognize (C, C++, Objective-C,
    /// compiler thunks) come back unchanged. Not for names that are already short: the first
    /// component of a dotted name is taken for the module.
    /// </summary>
    public static string SimplifySymbol(string name)
    {
        name = name.Trim();
        if (name.Length == 0 || name.StartsWith("-[", StringComparison.Ordinal) || name.StartsWith("+[", StringComparison.Ordinal)
            || name.Contains("::", StringComparison.Ordinal))
            return name;
        if (!name.Contains('.') && !name.Contains(" #", StringComparison.Ordinal)) return name;
        if (!IsBalanced(name)) return name;

        var output = new List<string>();
        foreach (var piece in SplitTopLevel(name, " in "))
        {
            if (piece.StartsWith("conformance ", StringComparison.Ordinal))
            {
                // "... in conformance CrashDemo.ContentView : SwiftUI.View in CrashDemo"
                var type = piece["conformance ".Length..];
                var colon = IndexOfTopLevel(type, " : ");
                if (colon >= 0) type = type[..colon];
                output.Add("conformance " + DropModule(type));
                break;
            }
            output.Add(SimplifyPiece(piece));
        }
        return string.Join(" in ", output);
    }

    private static string SimplifyPiece(string piece)
    {
        var prefix = new StringBuilder();
        for (var again = true; again;)
        {
            again = false;
            foreach (var (from, to) in Prefixes)
                if (piece.StartsWith(from, StringComparison.Ordinal))
                {
                    prefix.Append(to);
                    piece = piece[from.Length..];
                    again = true;
                    break;
                }
            if (again) continue;
            if (DefaultArgumentRegex().Match(piece) is { Success: true } m)
            {
                prefix.Append(m.Value);
                piece = piece[m.Length..];
                again = true;
            }
            else if (piece.StartsWith("generic specialization <", StringComparison.Ordinal))
            {
                var close = MatchingClose(piece, "generic specialization ".Length);
                if (close > 0 && piece.AsSpan(close + 1).StartsWith(" of ", StringComparison.Ordinal))
                {
                    prefix.Append("specialized ");
                    piece = piece[(close + 1 + " of ".Length)..];
                    again = true;
                }
            }
        }

        var closure = ClosureRegex().Match(piece);
        if (closure.Success) return prefix + closure.Value;
        return prefix + (SimplifyEntity(piece) ?? piece);
    }

    // "CrashDemo.ContentView.crash(at: Swift.Int) -> ()" -> "ContentView.crash(at:)"
    // "CrashDemo.ContentView.body.getter : some" -> "ContentView.body.getter"
    private static string? SimplifyEntity(string text)
    {
        if (text.StartsWith("(extension in ", StringComparison.Ordinal))
        {
            var close = text.IndexOf("):", StringComparison.Ordinal);
            if (close < 0) return null;
            text = text[(close + 2)..];
        }

        var depth = 0;
        var end = -1;
        var isFunction = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (depth == 0 && c == '(') { end = i; isFunction = true; break; }
            if (depth == 0 && string.CompareOrdinal(text, i, " : ", 0, 3) == 0) { end = i; break; }
            if (depth == 0 && c == ' ') return null; // "outlined copy of ...", "type metadata accessor for ..."
            depth += Delta(text, i);
        }
        var name = end < 0 ? text : text[..end];
        if (end < 0 && !name.EndsWith(".deinit", StringComparison.Ordinal) && !name.EndsWith(".__deallocating_deinit", StringComparison.Ordinal))
            return null; // a bare dotted name ("foo.cold.1") is not known to be Swift

        var result = DropModule(name);
        if (!isFunction) return result;

        var closeParen = MatchingClose(text, end);
        if (closeParen < 0) return null;
        var parameters = text[(end + 1)..closeParen];
        var labels = new StringBuilder();
        if (parameters.Trim().Length > 0)
            foreach (var parameter in SplitTopLevel(parameters, ", "))
            {
                var label = ParameterLabelRegex().Match(parameter.Trim());
                labels.Append(label.Success ? label.Groups["label"].Value : "_").Append(':');
            }
        return $"{result}({labels})";
    }

    // "CrashDemo.ContentView.body" -> "ContentView.body"; "main" stays.
    private static string DropModule(string name)
    {
        var parts = SplitTopLevel(name, ".");
        if (parts.Count >= 2 && IdentifierRegex().IsMatch(parts[0])) parts.RemoveAt(0);
        return string.Join(".", parts);
    }

    // Bracket depth change at i: ( [ < open, ) ] > close, but not the > of "->".
    private static int Delta(string s, int i) => s[i] switch
    {
        '(' or '[' or '<' => 1,
        ')' or ']' => -1,
        '>' => i > 0 && s[i - 1] == '-' ? 0 : -1,
        _ => 0,
    };

    private static bool IsBalanced(string s)
    {
        var depth = 0;
        for (var i = 0; i < s.Length; i++)
        {
            depth += Delta(s, i);
            if (depth < 0) return false;
        }
        return depth == 0;
    }

    private static int MatchingClose(string s, int open)
    {
        var depth = 0;
        for (var i = open; i < s.Length; i++)
        {
            depth += Delta(s, i);
            if (depth == 0) return i;
        }
        return -1;
    }

    private static int IndexOfTopLevel(string s, string separator)
    {
        var depth = 0;
        for (var i = 0; i < s.Length; i++)
        {
            if (depth == 0 && string.CompareOrdinal(s, i, separator, 0, separator.Length) == 0) return i;
            depth += Delta(s, i);
        }
        return -1;
    }

    private static List<string> SplitTopLevel(string s, string separator)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < s.Length; i++)
        {
            if (depth == 0 && string.CompareOrdinal(s, i, separator, 0, separator.Length) == 0)
            {
                parts.Add(s[start..i]);
                start = i + separator.Length;
                i = start - 1;
                continue;
            }
            depth += Delta(s, i);
        }
        parts.Add(s[start..]);
        return parts;
    }

    // ---- Quoting ----

    private static string PosixFileName(string path)
    {
        var trimmed = path.TrimEnd('/');
        var slash = trimmed.LastIndexOf('/');
        return slash < 0 ? trimmed : trimmed[(slash + 1)..];
    }

    /// <summary>A double-quoted argument for an lldb command.</summary>
    private static string LldbQuote(string value) =>
        "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    /// <summary>A single-quoted argument for bash.</summary>
    private static string BashQuote(string value) => "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
}

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

/// <summary>
/// Keys of xtool.yml, as xtool declares them (PackSchemaBase in xtool's Sources/PackLib/PackSchema.swift).
/// </summary>
public static class XtoolKeys
{
    /// <summary>Schema version; xtool only reads 1. Required.</summary>
    public const string Version = "version";
    /// <summary>Organization prefix: the bundle ID becomes orgID.product. Used when bundleID is absent.</summary>
    public const string OrgId = "orgID";
    /// <summary>The app's bundle identifier. bundleID or orgID is required.</summary>
    public const string BundleId = "bundleID";
    /// <summary>Library product in Package.swift that is the app; needed when there are several.</summary>
    public const string Product = "product";
    /// <summary>Info.plist whose keys are merged over the ones xtool generates.</summary>
    public const string InfoPath = "infoPath";
    /// <summary>Entitlements plist used when signing.</summary>
    public const string EntitlementsPath = "entitlementsPath";
    /// <summary>App icon, a .png file.</summary>
    public const string IconPath = "iconPath";
    /// <summary>Files or folders copied into the app bundle's root.</summary>
    public const string Resources = "resources";
    /// <summary>App extensions (each: product, infoPath, optional bundleID, resources, entitlementsPath).</summary>
    public const string Extensions = "extensions";
    /// <summary>true: don't create the editor (LSP) support file when it is missing.</summary>
    public const string SkipLsp = "skipLSP";

    /// <summary>Top-level keys in xtool's declaration order (new keys are placed in this order).</summary>
    public static IReadOnlyList<string> TopLevel { get; } =
        [Version, OrgId, BundleId, Product, InfoPath, EntitlementsPath, IconPath, Resources, Extensions, SkipLsp];

    /// <summary>Keys of one extensions entry.</summary>
    public static IReadOnlyList<string> Extension { get; } = [Product, BundleId, InfoPath, Resources, EntitlementsPath];
}

/// <summary>One entry of extensions: in xtool.yml (read-only).</summary>
public sealed class XtoolExtension
{
    internal XtoolExtension(int line, IReadOnlyDictionary<string, string?> values, IReadOnlyList<string> resources)
    {
        Line = line;
        Values = values;
        Resources = resources;
    }

    /// <summary>1-based line of the entry in xtool.yml.</summary>
    public int Line { get; }

    /// <summary>Every key of the entry that has a single value (unknown keys included).</summary>
    public IReadOnlyDictionary<string, string?> Values { get; }

    /// <summary>Library product built as the extension (required by xtool).</summary>
    public string? Product => Get(XtoolKeys.Product);
    public string? BundleId => Get(XtoolKeys.BundleId);
    /// <summary>The extension's Info.plist (required by xtool: it holds NSExtension).</summary>
    public string? InfoPath => Get(XtoolKeys.InfoPath);
    public string? EntitlementsPath => Get(XtoolKeys.EntitlementsPath);
    public IReadOnlyList<string> Resources { get; }

    public string? Get(string key) => Values.TryGetValue(key, out var value) ? value : null;

    /// <summary>What xtool uses: bundleID, else the app's bundle ID followed by "." and the product.</summary>
    public string? EffectiveBundleId(string? appBundleId) =>
        BundleId ?? (appBundleId != null && Product != null ? appBundleId + "." + Product : null);
}

/// <summary>
/// xtool.yml, read with a small YAML reader (block and flow collections, plain and quoted scalars,
/// comments) and edited line by line, so comments, key order, quoting and keys this class doesn't know
/// survive a save. Top-level keys can be changed; extensions are read-only. No YAML library, no reflection.
/// </summary>
public sealed partial class XtoolConfig
{
    private readonly List<string> _lines;
    private readonly string _newline;
    private readonly bool _finalNewline;
    private readonly bool _bom;
    private List<Entry> _entries = [];
    private MapNode _root = new(0);

    // A top-level key: its line, the column of its colon and the last line of its block value.
    private sealed record Entry(string Key, int Line, int Colon, int BodyEnd);

    private XtoolConfig(List<string> lines, string newline, bool finalNewline, bool bom)
    {
        _lines = lines;
        _newline = newline;
        _finalNewline = finalNewline;
        _bom = bom;
        Reparse();
    }

    /// <summary>Reads xtool.yml text. Never throws on odd YAML: what it can't read is kept as is.</summary>
    public static XtoolConfig Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bom = text.StartsWith('\uFEFF');
        if (bom) text = text[1..];
        var lines = text.Split('\n').ToList();
        for (var i = 0; i < lines.Count; i++)
            if (lines[i].EndsWith('\r')) lines[i] = lines[i][..^1];
        var finalNewline = text.Length == 0 || text.EndsWith('\n');
        if (finalNewline) lines.RemoveAt(lines.Count - 1);
        return new XtoolConfig(lines, text.Contains("\r\n") ? "\r\n" : "\n", finalNewline, bom);
    }

    /// <summary>A new xtool.yml: "version: 1" and, when given, the bundle ID.</summary>
    public static XtoolConfig Create(string? bundleId = null)
    {
        var config = Parse("version: 1\n");
        if (bundleId != null) config.BundleId = bundleId;
        return config;
    }

    /// <summary>The file's text, with its original line endings.</summary>
    public string ToText()
    {
        var sb = new StringBuilder();
        if (_bom) sb.Append('\uFEFF');
        sb.AppendJoin(_newline, _lines);
        if (_finalNewline && _lines.Count > 0) sb.Append(_newline);
        return sb.ToString();
    }

    public override string ToString() => ToText();

    public int? Version
    {
        get => int.TryParse(Get(XtoolKeys.Version), NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : null;
        set => SetEncoded(XtoolKeys.Version, value?.ToString(CultureInfo.InvariantCulture));
    }

    public string? OrgId { get => Get(XtoolKeys.OrgId); set => Set(XtoolKeys.OrgId, value); }
    public string? BundleId { get => Get(XtoolKeys.BundleId); set => Set(XtoolKeys.BundleId, value); }
    public string? Product { get => Get(XtoolKeys.Product); set => Set(XtoolKeys.Product, value); }
    public string? InfoPath { get => Get(XtoolKeys.InfoPath); set => Set(XtoolKeys.InfoPath, value); }
    public string? EntitlementsPath { get => Get(XtoolKeys.EntitlementsPath); set => Set(XtoolKeys.EntitlementsPath, value); }
    public string? IconPath { get => Get(XtoolKeys.IconPath); set => Set(XtoolKeys.IconPath, value); }

    public bool? SkipLsp
    {
        get => ParseBool(Get(XtoolKeys.SkipLsp));
        set => SetEncoded(XtoolKeys.SkipLsp, value switch { null => null, true => "true", false => "false" });
    }

    /// <summary>resources: (empty when absent). Change with <see cref="SetList"/>.</summary>
    public IReadOnlyList<string> Resources => GetList(XtoolKeys.Resources) ?? [];

    /// <summary>extensions: entries, read-only.</summary>
    public IReadOnlyList<XtoolExtension> Extensions { get; private set; } = [];

    /// <summary>Top-level keys in file order.</summary>
    public IReadOnlyList<string> Keys => _entries.Select(e => e.Key).ToList();

    public bool ContainsKey(string key) => FindEntry(key) != null;

    /// <summary>A top-level key's single value; null when absent, empty (null in YAML) or a list or map.</summary>
    public string? Get(string key) => _root.Get(key) is ScalarNode s ? s.Value : null;

    /// <summary>A top-level list of strings; empty for "key:" with no value, null when absent or not a list.</summary>
    public IReadOnlyList<string>? GetList(string key) => _root.Get(key) switch
    {
        SeqNode seq => ScalarValues(seq),
        ScalarNode { Value: null } => [],
        _ => null,
    };

    /// <summary>
    /// Sets a top-level key to a string (null removes it). An existing key keeps its line, quoting
    /// style and trailing comment; a new one is placed in xtool's key order. Quotes the value when YAML
    /// would otherwise read it as something else (a number, true, a comment...).
    /// </summary>
    public void Set(string key, string? value)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (value == null) { Remove(key); return; }
        // version is an integer and skipLSP a boolean in xtool: quoting them would break decoding.
        if ((key == XtoolKeys.Version && value.Length > 0 && value.All(char.IsAsciiDigit))
            || (key == XtoolKeys.SkipLsp && value is "true" or "false"))
        {
            SetEncoded(key, value);
            return;
        }
        SetEncoded(key, Encode(value, QuoteStyle(key)));
    }

    /// <summary>Sets a top-level list of strings (null removes the key, empty writes []).</summary>
    public void SetList(string key, IEnumerable<string>? items)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (items == null) { Remove(key); return; }
        var list = items.ToList();
        if (list.Count == 0) { SetEncoded(key, "[]"); return; }
        var entry = FindEntry(key);
        var prefix = SequencePrefix(entry);
        var newLines = list.Select(item => prefix + "- " + Encode(item, '\0')).ToList();
        if (entry == null)
        {
            newLines.Insert(0, EncodeKey(key) + ":");
            _lines.InsertRange(InsertionLine(key), newLines);
        }
        else
        {
            _lines[entry.Line] = KeyOnly(_lines[entry.Line], entry.Colon);
            RemoveBody(entry);
            _lines.InsertRange(entry.Line + 1, newLines);
        }
        Reparse();
    }

    /// <summary>Removes a top-level key and its value. Comments above it stay.</summary>
    public bool Remove(string key)
    {
        var entry = FindEntry(key);
        if (entry == null) return false;
        _lines.RemoveRange(entry.Line, entry.BodyEnd - entry.Line + 1);
        Reparse();
        return true;
    }

    /// <summary>The app's bundle ID as xtool forms it: bundleID, else orgID + "." + the app's product name.</summary>
    public string? EffectiveBundleId(string? productName) =>
        BundleId ?? (OrgId != null && productName != null ? OrgId + "." + productName : null);

    /// <summary>What xtool would reject when it reads this file (empty when fine).</summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        var version = Get(XtoolKeys.Version);
        if (version == null) problems.Add("version is missing (xtool needs \"version: 1\").");
        else if (version != "1") problems.Add($"version {version} isn't supported: xtool reads version 1.");
        if (BundleId == null && OrgId == null) problems.Add("Set bundleID (or orgID).");
        if (IconPath is { } icon && Path.GetExtension(icon) != ".png") problems.Add("iconPath must be a .png file.");
        if (_root.Get(XtoolKeys.Extensions) is not (null or SeqNode or ScalarNode { Value: null }))
            problems.Add("extensions must be a list.");
        for (var i = 0; i < Extensions.Count; i++)
        {
            var name = Extensions[i].Product ?? $"#{i + 1}";
            if (Extensions[i].Product == null) problems.Add($"Extension {name} (line {Extensions[i].Line}) has no product.");
            if (Extensions[i].InfoPath == null) problems.Add($"Extension {name} (line {Extensions[i].Line}) has no infoPath.");
        }
        return problems;
    }

    // ---- Editing ----

    private Entry? FindEntry(string key) => _entries.FirstOrDefault(e => e.Key == key);

    private void SetEncoded(string key, string? encoded)
    {
        if (encoded == null) { Remove(key); return; }
        var entry = FindEntry(key);
        if (entry == null)
        {
            _lines.Insert(InsertionLine(key), EncodeKey(key) + ": " + encoded);
        }
        else
        {
            _lines[entry.Line] = ReplaceValue(_lines[entry.Line], entry.Colon, encoded);
            RemoveBody(entry);
        }
        Reparse();
    }

    private void RemoveBody(Entry entry)
    {
        if (entry.BodyEnd > entry.Line) _lines.RemoveRange(entry.Line + 1, entry.BodyEnd - entry.Line);
    }

    // After the last key that comes before it in xtool's order; else above the first key (and the
    // comment lines right above it); else at the end.
    private int InsertionLine(string key)
    {
        var order = Order(key);
        Entry? before = null;
        foreach (var e in _entries)
            if (Order(e.Key) <= order) before = e;
        if (before != null) return before.BodyEnd + 1;
        if (_entries.Count == 0) return _lines.Count;
        var line = _entries[0].Line;
        while (line > 0 && _lines[line - 1].StartsWith('#')) line--;
        return line;
    }

    private static int Order(string key)
    {
        for (var i = 0; i < XtoolKeys.TopLevel.Count; i++)
            if (XtoolKeys.TopLevel[i] == key) return i;
        return int.MaxValue;
    }

    private char QuoteStyle(string key)
    {
        var entry = FindEntry(key);
        if (entry == null) return '\0';
        var line = _lines[entry.Line];
        var (start, end) = ValueSpan(line, entry.Colon);
        return start < end && line[start] is '"' or '\'' ? line[start] : '\0';
    }

    // Indentation of the list being replaced, else of another list in the file, else two spaces.
    private string SequencePrefix(Entry? entry)
    {
        var candidates = entry != null ? _entries.Prepend(entry) : _entries;
        foreach (var e in candidates)
        {
            for (var j = e.Line + 1; j <= e.BodyEnd; j++)
            {
                var text = _lines[j].TrimStart();
                if (text.Length == 0 || text[0] == '#') continue;
                if (IsSequenceItem(text)) return _lines[j][..(_lines[j].Length - text.Length)];
                break;
            }
        }
        return "  ";
    }

    private static string ReplaceValue(string line, int colon, string encoded)
    {
        var (start, end) = ValueSpan(line, colon);
        if (start < end) return line[..start] + encoded + line[end..];
        var comment = start < line.Length ? " " + line[start..] : "";
        return line[..(colon + 1)] + " " + encoded + comment;
    }

    // "key: value # note" -> "key: # note"
    private static string KeyOnly(string line, int colon)
    {
        var (start, end) = ValueSpan(line, colon);
        var comment = (start < end ? line[end..] : line[start..]).Trim();
        return line[..(colon + 1)] + (comment.Length > 0 ? " " + comment : "");
    }

    // Start and end of the value after "key:" on a line (start == end when there is none).
    private static (int Start, int End) ValueSpan(string line, int colon)
    {
        var i = colon + 1;
        while (i < line.Length && line[i] is ' ' or '\t') i++;
        if (i >= line.Length || line[i] == '#') return (i, i);
        int end;
        if (line[i] is '"' or '\'') end = QuotedEnd(line, i);
        else if (line[i] is '[' or '{') end = FlowEnd(line, i) is var close and >= 0 ? close : line.Length;
        else
        {
            var cut = CommentStart(line, i);
            end = cut >= 0 ? cut : line.Length;
        }
        while (end > i && line[end - 1] is ' ' or '\t') end--;
        return (i, end);
    }

    // ---- Scalars ----

    [GeneratedRegex("""^(?:"(?<dq>(?:[^"\\]|\\.)*)"|'(?<sq>(?:[^']|'')*)'|(?<plain>[^\s#'"\[\]{},&*!|>%@`?:-][^#]*?|-[^\s#][^#]*?))[ \t]*(?<colon>:)(?:[ \t]+(?<rest>.*))?$""")]
    private static partial Regex KeyRegex();

    [GeneratedRegex("^(?:~|null|Null|NULL|true|True|TRUE|false|False|FALSE|yes|Yes|YES|no|No|NO|on|On|ON|off|Off|OFF|y|Y|n|N|<<|=)$")]
    private static partial Regex ReservedRegex();

    // Numbers, YAML 1.1 sexagesimals and dates: plain, they would not be read as strings.
    [GeneratedRegex(@"^[-+]?(?:[0-9][0-9_]*(?:\.[0-9_]*)?|\.[0-9][0-9_]*)(?:[eE][-+]?[0-9]+)?$|^[-+]?0[xob][0-9a-fA-F_]+$|^[-+]?\.(?:inf|Inf|INF)$|^\.(?:nan|NaN|NAN)$|^[-+]?[0-9][0-9_]*(?::[0-5]?[0-9])+(?:\.[0-9_]*)?$|^[0-9]{4}-[0-9]{1,2}-[0-9]{1,2}")]
    private static partial Regex NumberLikeRegex();

    private static bool TryKey(string text, out string key, out string rest, out int colon)
    {
        var m = KeyRegex().Match(text);
        if (!m.Success)
        {
            key = rest = "";
            colon = -1;
            return false;
        }
        key = m.Groups["dq"].Success ? DecodeDoubleQuoted("\"" + m.Groups["dq"].Value + "\"")
            : m.Groups["sq"].Success ? m.Groups["sq"].Value.Replace("''", "'")
            : m.Groups["plain"].Value.TrimEnd();
        rest = m.Groups["rest"].Value;
        colon = m.Groups["colon"].Index;
        return true;
    }

    private static bool IsSequenceItem(string text) =>
        text == "-" || text.StartsWith("- ", StringComparison.Ordinal) || text.StartsWith("-\t", StringComparison.Ordinal);

    private static bool IsNull(string s) => s is "" or "~" or "null" or "Null" or "NULL";

    private static bool? ParseBool(string? s) => s switch
    {
        "true" or "True" or "TRUE" or "yes" or "Yes" or "YES" or "on" or "On" or "ON" or "y" or "Y" => true,
        "false" or "False" or "FALSE" or "no" or "No" or "NO" or "off" or "Off" or "OFF" or "n" or "N" => false,
        _ => null,
    };

    // A comment starts with # at the start or after whitespace.
    private static int CommentStart(string s, int from)
    {
        for (var i = from; i < s.Length; i++)
            if (s[i] == '#' && (i == from || s[i - 1] is ' ' or '\t')) return i;
        return -1;
    }

    // Index after the quoted scalar starting at p (or the end of s).
    private static int QuotedEnd(string s, int p)
    {
        var quote = s[p];
        for (var i = p + 1; i < s.Length; i++)
        {
            if (quote == '"' && s[i] == '\\') { i++; continue; }
            if (s[i] != quote) continue;
            if (quote == '\'' && i + 1 < s.Length && s[i + 1] == '\'') { i++; continue; }
            return i + 1;
        }
        return s.Length;
    }

    // Index after the flow collection starting at p, or -1 when it isn't closed.
    private static int FlowEnd(string s, int p)
    {
        var depth = 0;
        for (var i = p; i < s.Length; i++)
        {
            var c = s[i];
            if (c is '"' or '\'') { i = QuotedEnd(s, i) - 1; continue; }
            if (c is '[' or '{') depth++;
            else if (c is ']' or '}' && --depth == 0) return i + 1;
        }
        return -1;
    }

    private static string? DecodeScalar(string s)
    {
        s = s.Trim();
        if (s.Length == 0) return null;
        if (s[0] == '"') return DecodeDoubleQuoted(s);
        if (s[0] == '\'')
        {
            var end = QuotedEnd(s, 0);
            var inner = end > 1 && s[end - 1] == '\'' ? s[1..(end - 1)] : s[1..];
            return inner.Replace("''", "'");
        }
        var cut = CommentStart(s, 0);
        if (cut >= 0) s = s[..cut];
        s = s.TrimEnd();
        return IsNull(s) ? null : s;
    }

    private static string DecodeDoubleQuoted(string s)
    {
        var sb = new StringBuilder();
        for (var i = 1; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '"') break;
            if (c != '\\' || i + 1 >= s.Length) { sb.Append(c); continue; }
            var e = s[++i];
            switch (e)
            {
                case 'n': sb.Append('\n'); break;
                case 't': sb.Append('\t'); break;
                case 'r': sb.Append('\r'); break;
                case '0': sb.Append('\0'); break;
                case 'a': sb.Append('\a'); break;
                case 'b': sb.Append('\b'); break;
                case 'e': sb.Append('\u001b'); break;
                case 'f': sb.Append('\f'); break;
                case 'v': sb.Append('\v'); break;
                case 'N': sb.Append('\u0085'); break;
                case '_': sb.Append('\u00A0'); break;
                case 'x': i = AppendHex(sb, s, i, 2); break;
                case 'u': i = AppendHex(sb, s, i, 4); break;
                case 'U': i = AppendHex(sb, s, i, 8); break;
                default: sb.Append(e); break; // \" \\ \/ and escaped space
            }
        }
        return sb.ToString();
    }

    private static int AppendHex(StringBuilder sb, string s, int i, int digits)
    {
        if (i + digits < s.Length
            && int.TryParse(s.AsSpan(i + 1, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code)
            && code is >= 0 and <= 0x10FFFF && (digits < 8 || code is < 0xD800 or > 0xDFFF))
        {
            sb.Append(code <= 0xFFFF ? ((char)code).ToString() : char.ConvertFromUtf32(code));
            return i + digits;
        }
        sb.Append(s[i]);
        return i;
    }

    // Plain when that reads back as the same string, else in the existing quote style or double quotes.
    private static string Encode(string value, char style)
    {
        if (style == '\'' && value.All(c => c >= ' ' && c != '\u007f')) return "'" + value.Replace("'", "''") + "'";
        return style == '"' || !IsPlainSafe(value) ? DoubleQuote(value) : value;
    }

    private static string EncodeKey(string key) => IsPlainSafe(key) && !key.Contains(':') ? key : DoubleQuote(key);

    private static bool IsPlainSafe(string value)
    {
        if (value.Length == 0 || value != value.Trim()) return false;
        if ("-?:,[]{}#&*!|>'\"%@`".Contains(value[0])) return false;
        foreach (var c in value)
            if (c < ' ' || c is '\u007f' or '\u0085' or '\u2028' or '\u2029' or '\uFEFF') return false;
        if (value.Contains(": ", StringComparison.Ordinal) || value.Contains(" #", StringComparison.Ordinal) || value.EndsWith(':'))
            return false;
        return !ReservedRegex().IsMatch(value) && !NumberLikeRegex().IsMatch(value);
    }

    private static string DoubleQuote(string value)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in value)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < ' ' || c == '\u007f') sb.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        return sb.Append('"').ToString();
    }

    private static int IndentOf(string line)
    {
        var i = 0;
        while (i < line.Length && line[i] is ' ' or '\t') i++;
        return i;
    }

    private static List<string> ScalarValues(SeqNode seq) =>
        seq.Items.OfType<ScalarNode>().Select(n => n.Value).OfType<string>().ToList();

    // ---- Reading ----

    private void Reparse()
    {
        _entries = FindEntries();
        _root = new TreeReader(_lines).ReadRoot();
        Extensions = ReadExtensions();
    }

    private List<Entry> FindEntries()
    {
        var keyLines = new List<(int Line, string Key, int Colon)>();
        for (var i = 0; i < _lines.Count; i++)
        {
            var line = _lines[i];
            if (line.Length == 0 || line[0] is ' ' or '\t' or '#') continue;
            if (TryKey(line, out var key, out _, out var colon)) keyLines.Add((i, key, colon));
        }
        var entries = new List<Entry>();
        for (var k = 0; k < keyLines.Count; k++)
        {
            var (line, key, colon) = keyLines[k];
            var next = k + 1 < keyLines.Count ? keyLines[k + 1].Line : _lines.Count;
            // The value's block runs to its last indented or "- " line; blank lines and column-0
            // comments after that belong to the next key.
            var end = line;
            for (var j = line + 1; j < next; j++)
            {
                var l = _lines[j];
                if (l.Trim().Length == 0 || l[0] == '#') continue;
                end = j;
            }
            entries.Add(new Entry(key, line, colon, end));
        }
        return entries;
    }

    private List<XtoolExtension> ReadExtensions()
    {
        if (_root.Get(XtoolKeys.Extensions) is not SeqNode seq) return [];
        var list = new List<XtoolExtension>();
        foreach (var item in seq.Items)
        {
            if (item is not MapNode map) continue;
            var values = new Dictionary<string, string?>();
            foreach (var (key, value) in map.Entries)
                if (value is ScalarNode s) values.TryAdd(key, s.Value);
            var resources = map.Get(XtoolKeys.Resources) is SeqNode r ? ScalarValues(r) : [];
            list.Add(new XtoolExtension(map.Line + 1, values, resources));
        }
        return list;
    }

    private abstract class Node(int line)
    {
        public int Line { get; } = line; // 0-based
    }

    private sealed class ScalarNode(int line, string? value) : Node(line)
    {
        public string? Value { get; } = value;
    }

    private sealed class SeqNode(int line) : Node(line)
    {
        public List<Node> Items { get; } = [];
    }

    private sealed class MapNode(int line) : Node(line)
    {
        public List<KeyValuePair<string, Node>> Entries { get; } = [];

        public Node? Get(string key)
        {
            foreach (var e in Entries)
                if (e.Key == key) return e.Value;
            return null;
        }
    }

    /// <summary>Builds a tree from the lines: the YAML subset xtool.yml files use.</summary>
    private sealed class TreeReader
    {
        private readonly List<string> _raw;
        private readonly List<(int Index, int Indent, string Text)> _content = [];
        private int _pos;

        public TreeReader(List<string> raw)
        {
            _raw = raw;
            for (var i = 0; i < raw.Count; i++)
            {
                var text = raw[i].Trim();
                var indent = IndentOf(raw[i]);
                if (text.Length == 0 || text[0] == '#') continue;
                if (indent == 0 && (text[0] == '%' || text is "---" or "..." || text.StartsWith("--- ", StringComparison.Ordinal))) continue;
                _content.Add((i, indent, text));
            }
        }

        public MapNode ReadRoot()
        {
            var map = new MapNode(0);
            while (_pos < _content.Count)
            {
                var (index, indent, text) = _content[_pos++];
                if (indent == 0 && TryKey(text, out var key, out var rest, out _))
                    map.Entries.Add(new(key, ReadValue(rest, 0, index, sequenceAtSameIndent: true)));
            }
            return map;
        }

        private Node ReadValue(string rest, int indent, int line, bool sequenceAtSameIndent)
        {
            rest = StripProperties(rest.Trim());
            if (rest.Length == 0 || rest[0] == '#')
            {
                if (_pos < _content.Count)
                {
                    var next = _content[_pos];
                    if (next.Indent > indent) return ReadBlock(next.Indent);
                    // A list may sit at its key's indentation: "key:\n- a".
                    if (sequenceAtSameIndent && next.Indent == indent && IsSequenceItem(next.Text)) return ReadSequence(indent);
                }
                return new ScalarNode(line, null);
            }
            if (rest[0] is '|' or '>') return ReadBlockScalar(rest, indent, line);
            if (rest[0] is '[' or '{') return ReadFlow(rest, line);
            return new ScalarNode(line, DecodeScalar(rest));
        }

        // Anchors (&a) and tags (!!str) are skipped.
        private static string StripProperties(string rest)
        {
            while (rest.Length > 0 && rest[0] is '&' or '!')
            {
                var space = rest.IndexOfAny([' ', '\t']);
                rest = space < 0 ? "" : rest[space..].TrimStart();
            }
            return rest;
        }

        private Node ReadBlock(int indent)
        {
            var (index, _, text) = _content[_pos];
            if (IsSequenceItem(text)) return ReadSequence(indent);
            if (TryKey(text, out _, out _, out _)) return ReadMapping(indent, new MapNode(index));
            _pos++;
            return new ScalarNode(index, DecodeScalar(text));
        }

        private MapNode ReadMapping(int indent, MapNode map)
        {
            while (_pos < _content.Count)
            {
                var (index, lineIndent, text) = _content[_pos];
                if (lineIndent < indent) break;
                if (lineIndent > indent) { _pos++; continue; } // stray line
                if (!TryKey(text, out var key, out var rest, out _))
                {
                    if (IsSequenceItem(text)) break;
                    _pos++;
                    continue;
                }
                _pos++;
                map.Entries.Add(new(key, ReadValue(rest, indent, index, sequenceAtSameIndent: true)));
            }
            return map;
        }

        private SeqNode ReadSequence(int indent)
        {
            var seq = new SeqNode(_content[_pos].Index);
            while (_pos < _content.Count)
            {
                var (index, lineIndent, text) = _content[_pos];
                if (lineIndent != indent || !IsSequenceItem(text)) break;
                _pos++;
                var after = text[1..];
                var item = after.TrimStart();
                var itemIndent = indent + 1 + (after.Length - item.Length);
                if (item.Length == 0 || item[0] == '#')
                {
                    seq.Items.Add(_pos < _content.Count && _content[_pos].Indent > indent
                        ? ReadBlock(_content[_pos].Indent) : new ScalarNode(index, null));
                }
                else if (!IsSequenceItem(item) && TryKey(item, out var key, out var rest, out _))
                {
                    // "- key: value" starts a mapping whose other keys line up with "key".
                    var map = new MapNode(index);
                    map.Entries.Add(new(key, ReadValue(rest, itemIndent, index, sequenceAtSameIndent: true)));
                    seq.Items.Add(ReadMapping(itemIndent, map));
                }
                else
                {
                    seq.Items.Add(ReadValue(item, indent, index, sequenceAtSameIndent: false));
                }
            }
            return seq;
        }

        // | and > scalars: the more indented lines that follow.
        private ScalarNode ReadBlockScalar(string header, int indent, int line)
        {
            var parts = new List<string>();
            int? blockIndent = null;
            var i = line + 1;
            for (; i < _raw.Count; i++)
            {
                var l = _raw[i];
                if (l.Trim().Length == 0) { parts.Add(""); continue; }
                var lineIndent = IndentOf(l);
                if (lineIndent <= indent) break;
                blockIndent ??= lineIndent;
                parts.Add(l[Math.Min(blockIndent.Value, lineIndent)..]);
            }
            while (_pos < _content.Count && _content[_pos].Index < i) _pos++;
            var trailing = 0;
            while (parts.Count > 0 && parts[^1].Length == 0) { parts.RemoveAt(parts.Count - 1); trailing++; }
            var body = string.Join(header[0] == '|' ? "\n" : " ", parts);
            if (header.Contains('-') || parts.Count == 0) return new ScalarNode(line, body);
            return new ScalarNode(line, body + "\n" + (header.Contains('+') ? new string('\n', trailing) : ""));
        }

        private Node ReadFlow(string text, int line)
        {
            // A collection may continue on the next lines.
            while (FlowEnd(text, 0) < 0 && _pos < _content.Count)
                text += " " + _content[_pos++].Text;
            var p = 0;
            return ReadFlowNode(text, ref p, line);
        }

        private static Node ReadFlowNode(string s, ref int p, int line)
        {
            SkipSpaces(s, ref p);
            if (p >= s.Length) return new ScalarNode(line, null);
            if (s[p] == '[')
            {
                p++;
                var seq = new SeqNode(line);
                while (true)
                {
                    SkipSpaces(s, ref p);
                    if (p >= s.Length) break;
                    if (s[p] == ']') { p++; break; }
                    if (s[p] == ',') { p++; continue; }
                    var before = p;
                    seq.Items.Add(ReadFlowNode(s, ref p, line));
                    if (p == before) p++;
                }
                return seq;
            }
            if (s[p] == '{')
            {
                p++;
                var map = new MapNode(line);
                while (true)
                {
                    SkipSpaces(s, ref p);
                    if (p >= s.Length) break;
                    if (s[p] == '}') { p++; break; }
                    if (s[p] == ',') { p++; continue; }
                    var before = p;
                    var key = ReadFlowScalar(s, ref p, isKey: true) ?? "";
                    SkipSpaces(s, ref p);
                    Node value = new ScalarNode(line, null);
                    if (p < s.Length && s[p] == ':')
                    {
                        p++;
                        value = ReadFlowNode(s, ref p, line);
                    }
                    map.Entries.Add(new(key, value));
                    if (p == before) p++;
                }
                return map;
            }
            return new ScalarNode(line, ReadFlowScalar(s, ref p, isKey: false));
        }

        private static string? ReadFlowScalar(string s, ref int p, bool isKey)
        {
            SkipSpaces(s, ref p);
            if (p < s.Length && s[p] is '"' or '\'')
            {
                var close = QuotedEnd(s, p);
                var value = DecodeScalar(s[p..close]);
                p = close;
                return value;
            }
            var start = p;
            var end = -1;
            for (; p < s.Length; p++)
            {
                var c = s[p];
                if (c is ',' or ']' or '}') break;
                if (isKey && c == ':' && (p + 1 >= s.Length || s[p + 1] is ' ' or '\t' or ',' or ']' or '}')) break;
                if (c == '#' && p > start && s[p - 1] is ' ' or '\t') { end = p; p = s.Length; break; }
            }
            var text = s[start..(end >= 0 ? end : p)].Trim();
            return IsNull(text) ? null : text;
        }

        private static void SkipSpaces(string s, ref int p)
        {
            while (p < s.Length && s[p] is ' ' or '\t') p++;
        }
    }
}

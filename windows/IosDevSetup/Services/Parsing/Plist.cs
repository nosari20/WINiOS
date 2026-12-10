using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace IosDevSetup.Services;

/// <summary>Type of a property list value.</summary>
public enum PlistKind { String, Integer, Real, Boolean, Date, Data, Array, Dictionary, Unknown }

/// <summary>
/// An XML property list whose top level is a dictionary (Info.plist, entitlements). Keys, order,
/// comments and values of any type are kept; output is in Apple's layout (tabs, the standard DOCTYPE),
/// so a file Xcode wrote comes back unchanged when nothing was edited.
/// </summary>
public sealed class Plist
{
    public const string DocTypePublicId = "-//Apple//DTD PLIST 1.0//EN";
    public const string DocTypeSystemId = "http://www.apple.com/DTDs/PropertyList-1.0.dtd";

    private readonly XDocument _doc;
    private readonly string _newline;

    private Plist(XDocument doc, string newline)
    {
        _doc = doc;
        _newline = newline;
        Root = new PlistDict(doc.Root!.Elements().First());
    }

    /// <summary>The top-level dictionary.</summary>
    public PlistDict Root { get; }

    /// <summary>An empty property list (a dictionary with no keys).</summary>
    public static Plist Create() => new(
        new XDocument(new XElement("plist", new XAttribute("version", "1.0"), new XElement("dict"))), "\n");

    /// <summary>Reads an XML property list. Throws <see cref="FormatException"/> when it isn't one or its top level isn't a dictionary.</summary>
    public static Plist Parse(string xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        if (xml.StartsWith("bplist", StringComparison.Ordinal))
            throw new FormatException("This is a binary property list; only XML property lists can be edited.");
        XDocument doc;
        try
        {
            // The DOCTYPE is skipped (never fetched) and written back as Apple's standard one.
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException ex)
        {
            throw new FormatException("Not a valid XML property list: " + ex.Message, ex);
        }
        if (doc.Root is not { Name.LocalName: "plist" } root)
            throw new FormatException("Not a property list: the root element isn't <plist>.");
        var top = root.Elements().ToList();
        if (top.Count != 1 || top[0].Name.LocalName != "dict")
            throw new FormatException("The property list's top level isn't a dictionary.");
        return new Plist(doc, xml.Contains("\r\n") ? "\r\n" : "\n");
    }

    /// <summary>The XML text (UTF-8 declaration, Apple DOCTYPE, tab indentation, original line endings).</summary>
    public string ToXml()
    {
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>").Append(_newline);
        sb.Append("<!DOCTYPE plist PUBLIC \"").Append(DocTypePublicId).Append("\" \"").Append(DocTypeSystemId).Append("\">").Append(_newline);
        foreach (var node in _doc.Nodes())
        {
            if (node is XElement element) WriteElement(sb, element, 0);
            else if (node is XComment comment) sb.Append("<!--").Append(Lines(comment.Value)).Append("-->").Append(_newline);
        }
        return sb.ToString();
    }

    // XML reads line breaks as \n; a CRLF file gets them back as CRLF.
    private string Lines(string text) => _newline == "\n" ? text : text.Replace("\n", _newline);

    public override string ToString() => ToXml();

    private void WriteElement(StringBuilder sb, XElement e, int depth)
    {
        var name = e.Name.LocalName;
        var indent = new string('\t', depth);
        sb.Append(indent).Append('<').Append(name);
        foreach (var a in e.Attributes())
            sb.Append(' ').Append(a.Name.LocalName).Append("=\"").Append(Escape(a.Value, attribute: true)).Append('"');

        var isContainer = name is "plist" or "dict" or "array" || e.HasElements;
        if (!isContainer)
        {
            if (name is "true" or "false") sb.Append("/>");
            else sb.Append('>').Append(Lines(Escape(e.Value, attribute: false))).Append("</").Append(name).Append('>');
        }
        else if (!e.Nodes().Any(n => n is XElement or XComment))
        {
            sb.Append("/>");
        }
        else
        {
            sb.Append('>').Append(_newline);
            // Apple doesn't indent the top-level value inside <plist>.
            var childDepth = name == "plist" ? depth : depth + 1;
            foreach (var node in e.Nodes())
            {
                if (node is XElement child) WriteElement(sb, child, childDepth);
                else if (node is XComment comment)
                    sb.Append('\t', childDepth).Append("<!--").Append(Lines(comment.Value)).Append("-->").Append(_newline);
            }
            sb.Append(indent).Append("</").Append(name).Append('>');
        }
        sb.Append(_newline);
    }

    private static string Escape(string text, bool attribute)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            switch (c)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"' when attribute: sb.Append("&quot;"); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }

    internal static PlistKind KindOf(XElement value) => value.Name.LocalName switch
    {
        "string" => PlistKind.String,
        "integer" => PlistKind.Integer,
        "real" => PlistKind.Real,
        "true" or "false" => PlistKind.Boolean,
        "date" => PlistKind.Date,
        "data" => PlistKind.Data,
        "array" => PlistKind.Array,
        "dict" => PlistKind.Dictionary,
        _ => PlistKind.Unknown,
    };

    internal static bool TryInteger(XElement? value, out long result)
    {
        result = 0;
        return value is { Name.LocalName: "integer" }
            && long.TryParse(value.Value.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result);
    }
}

/// <summary>A &lt;dict&gt; of a <see cref="Plist"/>. Edits change the document in place.</summary>
public sealed class PlistDict
{
    internal PlistDict(XElement element) => Element = element;

    internal XElement Element { get; }

    /// <summary>Keys in file order.</summary>
    public IReadOnlyList<string> Keys => Element.Elements("key").Select(k => k.Value).ToList();

    public int Count => Element.Elements("key").Count();

    public bool ContainsKey(string key) => KeyElement(key) != null;

    /// <summary>Type of the key's value, or null when the key is absent.</summary>
    public PlistKind? KindOf(string key) => ValueElement(key) is { } v ? Plist.KindOf(v) : null;

    public string? GetString(string key) => ValueElement(key) is { Name.LocalName: "string" } v ? v.Value : null;

    public bool? GetBool(string key) => ValueElement(key)?.Name.LocalName switch
    {
        "true" => true,
        "false" => false,
        _ => null,
    };

    public long? GetInteger(string key) => Plist.TryInteger(ValueElement(key), out var n) ? n : null;

    /// <summary>The strings of an array value (other items are skipped), or null when it isn't an array.</summary>
    public IReadOnlyList<string>? GetStringArray(string key) =>
        ValueElement(key) is { Name.LocalName: "array" } v ? v.Elements("string").Select(s => s.Value).ToList() : null;

    public PlistDict? GetDict(string key) => ValueElement(key) is { Name.LocalName: "dict" } v ? new PlistDict(v) : null;

    public PlistArray? GetArray(string key) => ValueElement(key) is { Name.LocalName: "array" } v ? new PlistArray(v) : null;

    public void SetString(string key, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        SetValue(key, new XElement("string", value));
    }

    public void SetBool(string key, bool value) => SetValue(key, new XElement(value ? "true" : "false"));

    public void SetInteger(string key, long value) =>
        SetValue(key, new XElement("integer", value.ToString(CultureInfo.InvariantCulture)));

    public void SetStringArray(string key, IEnumerable<string> values) =>
        SetValue(key, new XElement("array", values.Select(v => new XElement("string", v))));

    /// <summary>Replaces the key's value with an empty dictionary and returns it.</summary>
    public PlistDict SetDict(string key)
    {
        var e = new XElement("dict");
        SetValue(key, e);
        return new PlistDict(e);
    }

    /// <summary>Replaces the key's value with an empty array and returns it.</summary>
    public PlistArray SetArray(string key)
    {
        var e = new XElement("array");
        SetValue(key, e);
        return new PlistArray(e);
    }

    public PlistDict GetOrAddDict(string key) => GetDict(key) ?? SetDict(key);

    public PlistArray GetOrAddArray(string key) => GetArray(key) ?? SetArray(key);

    /// <summary>Removes the key and its value; comments stay.</summary>
    public bool Remove(string key)
    {
        var k = KeyElement(key);
        if (k == null) return false;
        ValueAfter(k)?.Remove();
        k.Remove();
        return true;
    }

    private XElement? KeyElement(string key) => Element.Elements("key").FirstOrDefault(k => k.Value == key);

    private XElement? ValueElement(string key) => KeyElement(key) is { } k ? ValueAfter(k) : null;

    private static XElement? ValueAfter(XElement key) =>
        key.ElementsAfterSelf().FirstOrDefault() is { } v && v.Name.LocalName != "key" ? v : null;

    // An existing key keeps its place. A new key goes in sorted place when the keys are sorted (as
    // Xcode writes them), else at the end.
    private void SetValue(string key, XElement value)
    {
        ArgumentNullException.ThrowIfNull(key);
        var k = KeyElement(key);
        if (k != null)
        {
            if (ValueAfter(k) is { } old) old.ReplaceWith(value);
            else k.AddAfterSelf(value);
            return;
        }
        var newKey = new XElement("key", key);
        var keys = Element.Elements("key").ToList();
        var sorted = keys.Zip(keys.Skip(1)).All(p => string.CompareOrdinal(p.First.Value, p.Second.Value) <= 0);
        var next = sorted ? keys.FirstOrDefault(e => string.CompareOrdinal(e.Value, key) > 0) : null;
        if (next != null) CommentsAbove(next).AddBeforeSelf(newKey, value);
        else Element.Add(newKey, value);
    }

    // The first of the comments right above a key (they describe it), or the key itself.
    private static XNode CommentsAbove(XElement key)
    {
        XNode first = key;
        for (var p = key.PreviousNode; p != null; p = p.PreviousNode)
        {
            if (p is XComment) first = p;
            else if (p is not XText t || !string.IsNullOrWhiteSpace(t.Value)) break;
        }
        return first;
    }
}

/// <summary>An &lt;array&gt; of a <see cref="Plist"/>. Edits change the document in place.</summary>
public sealed class PlistArray
{
    internal PlistArray(XElement element) => Element = element;

    internal XElement Element { get; }

    public int Count => Element.Elements().Count();

    public PlistKind KindAt(int index) => Plist.KindOf(At(index));

    public string? GetString(int index) => At(index) is { Name.LocalName: "string" } v ? v.Value : null;

    public PlistDict? GetDict(int index) => At(index) is { Name.LocalName: "dict" } v ? new PlistDict(v) : null;

    /// <summary>The string items (others skipped).</summary>
    public IReadOnlyList<string> Strings => Element.Elements("string").Select(s => s.Value).ToList();

    /// <summary>The dictionary items (others skipped).</summary>
    public IReadOnlyList<PlistDict> Dicts => Element.Elements("dict").Select(d => new PlistDict(d)).ToList();

    public void AddString(string value) => Element.Add(new XElement("string", value));

    public PlistDict AddDict()
    {
        var e = new XElement("dict");
        Element.Add(e);
        return new PlistDict(e);
    }

    public void RemoveAt(int index) => At(index).Remove();

    /// <summary>Removes a dictionary item of this array.</summary>
    public bool Remove(PlistDict item)
    {
        if (item.Element.Parent != Element) return false;
        item.Element.Remove();
        return true;
    }

    private XElement At(int index) =>
        Element.Elements().ElementAtOrDefault(index) ?? throw new ArgumentOutOfRangeException(nameof(index));
}

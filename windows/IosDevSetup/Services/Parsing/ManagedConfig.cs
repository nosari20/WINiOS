using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace IosDevSetup.Services;

/// <summary>
/// A managed app configuration (the XML plist an MDM pushes) passed as a launch argument instead:
/// iOS reads <c>-com.apple.configuration.managed &lt;plist&gt;</c> into the app's argument domain, where
/// <c>UserDefaults.standard.dictionary(forKey: "com.apple.configuration.managed")</c> finds it with the same
/// types an MDM delivers. The value goes on one line: launch-app.sh and pymobiledevice3 quote and split it.
/// </summary>
public static class ManagedConfig
{
    public const string Key = "com.apple.configuration.managed";

    /// <summary>Longest argument passed: Windows limits a whole command line to 32,767 characters.</summary>
    public const int MaxLength = 30_000;

    private static readonly HashSet<string> TextValues = ["key", "string", "integer", "real", "date", "data"];
    private static readonly HashSet<string> Allowed = ["plist", "dict", "array", "true", "false", .. TextValues];

    /// <summary>The plist on one line: comments and the layout between elements dropped, text kept exactly
    /// (line breaks and tabs as character references). Throws <see cref="FormatException"/> for anything iOS
    /// wouldn't read as a property list whose top level is a dictionary.</summary>
    public static string Compact(string xml)
    {
        Plist.Parse(xml);   // XML, a <plist> root, a dictionary at the top
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(xml), settings);
        var root = XDocument.Load(reader, LoadOptions.PreserveWhitespace).Root!;
        var sb = new StringBuilder("<plist version=\"1.0\">");
        Write(sb, root.Elements().Single());
        return sb.Append("</plist>").ToString();
    }

    /// <summary>The launch argument, quoted for bash: <c>-com.apple.configuration.managed '&lt;plist ...&gt;'</c>.</summary>
    public static string Argument(string xml)
    {
        var argument = "-" + Key + " '" + Compact(xml).Replace("'", "'\\''", StringComparison.Ordinal) + "'";
        if (argument.Length > MaxLength)
            throw new FormatException(
                $"On one line it is {argument.Length.ToString("N0", CultureInfo.InvariantCulture)} characters; " +
                $"at most {MaxLength.ToString("N0", CultureInfo.InvariantCulture)} fit on the command line.");
        return argument;
    }

    /// <summary>The file's full path: <paramref name="stored"/> as is when absolute, else from the project folder.</summary>
    public static string ResolvePath(string projectDir, string stored)
    {
        var path = stored.Trim();
        return Path.GetFullPath(Path.IsPathFullyQualified(path) ? path : Path.Combine(projectDir, path));
    }

    /// <summary>What to remember for a chosen file: relative inside the project folder (it moves with it), else absolute.</summary>
    public static string StoredPath(string projectDir, string chosen)
    {
        var full = Path.GetFullPath(chosen);
        var relative = Path.GetRelativePath(projectDir, full);
        var outside = relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                      || Path.IsPathRooted(relative);
        return outside ? full : relative;
    }

    /// <summary>The top dictionary's keys, in file order. Throws <see cref="FormatException"/> like <see cref="Compact"/>.</summary>
    public static IReadOnlyList<string> TopKeys(string xml)
    {
        Compact(xml);
        return Plist.Parse(xml).Root.Keys;
    }

    private static void Write(StringBuilder sb, XElement element)
    {
        var name = element.Name.LocalName;
        if (!Allowed.Contains(name) || name == "plist")
            throw new FormatException($"<{name}> isn't a property list value (dict, array, string, integer, real, true, false, date or data).");

        if (name is "dict" or "array")
        {
            var children = Children(element);
            if (children.Count == 0) { sb.Append('<').Append(name).Append("/>"); return; }
            sb.Append('<').Append(name).Append('>');
            if (name == "dict")
            {
                for (var i = 0; i < children.Count; i += 2)
                {
                    var key = children[i];
                    if (key.Name.LocalName != "key")
                        throw new FormatException($"In a <dict>, <{key.Name.LocalName}> comes where a <key> should.");
                    if (i + 1 >= children.Count)
                        throw new FormatException($"In a <dict>, the <key> \"{key.Value}\" has no value after it.");
                    if (children[i + 1].Name.LocalName == "key")
                        throw new FormatException($"In a <dict>, the <key> \"{key.Value}\" is followed by another <key> instead of a value.");
                    Write(sb, key);
                    Write(sb, children[i + 1]);
                }
            }
            else
            {
                foreach (var child in children)
                {
                    if (child.Name.LocalName == "key") throw new FormatException("A <key> can only be in a <dict>, not in an <array>.");
                    Write(sb, child);
                }
            }
            sb.Append("</").Append(name).Append('>');
            return;
        }

        if (element.Elements().FirstOrDefault() is { } inner)
            throw new FormatException($"<{name}> holds <{inner.Name.LocalName}>; it can only hold text.");
        var text = string.Concat(element.Nodes().OfType<XText>().Select(t => t.Value));
        if (name is "true" or "false")
        {
            if (text.Trim().Length > 0) throw new FormatException($"<{name}> holds text; write it as <{name}/>.");
            sb.Append('<').Append(name).Append("/>");
            return;
        }
        if (text.Length == 0) { sb.Append('<').Append(name).Append("/>"); return; }
        sb.Append('<').Append(name).Append('>');
        Escape(sb, text);
        sb.Append("</").Append(name).Append('>');
    }

    /// <summary>A dict's or array's elements; comments and layout are skipped, other text is refused.</summary>
    private static List<XElement> Children(XElement container)
    {
        foreach (var text in container.Nodes().OfType<XText>())
            if (text.Value.Trim().Length > 0)
                throw new FormatException($"A <{container.Name.LocalName}> holds text outside a value: \"{text.Value.Trim()}\".");
        return container.Elements().ToList();
    }

    private static void Escape(StringBuilder sb, string text)
    {
        foreach (var c in text)
        {
            sb.Append(c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '\n' => "&#10;",
                '\r' => "&#13;",
                '\t' => "&#9;",
                _ => null,
            } ?? c.ToString());
        }
    }
}

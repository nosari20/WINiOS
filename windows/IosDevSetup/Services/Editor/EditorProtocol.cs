using System.Buffers;
using System.Text;
using System.Text.Json;

namespace IosDevSetup.Services;

/// <summary>What the editor page tells the app.</summary>
public abstract record EditorEvent
{
    /// <summary>The page loaded Monaco and can take messages.</summary>
    public sealed record Ready : EditorEvent;
    /// <summary>A tab's text now differs (or no longer differs) from the last save.</summary>
    public sealed record Changed(string Id, bool Dirty) : EditorEvent;
    /// <summary>Ctrl+S in the page: save this text.</summary>
    public sealed record Save(string Id, string Text) : EditorEvent;
    /// <summary>The answer to <see cref="EditorProtocol.RequestTexts"/>.</summary>
    public sealed record Texts(int RequestId, IReadOnlyDictionary<string, string> ById) : EditorEvent;
    /// <summary>An app shortcut pressed in the page.</summary>
    public sealed record Key(string Command) : EditorEvent;
    public sealed record Cursor(string Id, int Line, int Column) : EditorEvent;
    /// <summary>Ctrl+wheel or Ctrl+= in the page changed the font size.</summary>
    public sealed record FontSizeChanged(int Size) : EditorEvent;
    public sealed record CompareClosed(string Id) : EditorEvent;
}

/// <summary>
/// The JSON messages between the app and the editor page (editor.js), both ways:
/// <c>{"type":"&lt;name&gt;", ...fields}</c>. Written and read by hand, without serializer reflection, so
/// trimming keeps working; anything the page sends that doesn't fit is ignored.
/// </summary>
public static class EditorProtocol
{
    private const int MaxMessageChars = 8 * 1024 * 1024;

    public const int DefaultFontSize = 14, MinFontSize = 8, MaxFontSize = 32;

    public static int ClampFontSize(int size) => Math.Clamp(size, MinFontSize, MaxFontSize);

    public static string Init(string theme, int fontSize, IReadOnlyList<(DomChord Chord, string Command)> keys) => Write("init", w =>
    {
        w.WriteString("theme", theme);
        w.WriteNumber("fontSize", fontSize);
        WriteKeys(w, keys);
    });

    /// <summary>The app's shortcuts changed (keybindings.json): the page passes these to the app from now on.</summary>
    public static string Keys(IReadOnlyList<(DomChord Chord, string Command)> keys) => Write("keys", w => WriteKeys(w, keys));

    private static void WriteKeys(Utf8JsonWriter w, IReadOnlyList<(DomChord Chord, string Command)> keys)
    {
        w.WriteStartArray("keys");
        foreach (var (chord, command) in keys)
        {
            w.WriteStartObject();
            w.WriteString("key", chord.Key);
            w.WriteString("code", chord.Code);
            w.WriteBoolean("ctrl", chord.Ctrl);
            w.WriteBoolean("shift", chord.Shift);
            w.WriteBoolean("alt", chord.Alt);
            w.WriteString("command", command);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    public static string Open(string id, string text, string language, bool readOnly, int line, int column) => Write("open", w =>
    {
        w.WriteString("id", id);
        w.WriteString("text", text);
        w.WriteString("language", language);
        w.WriteBoolean("readOnly", readOnly);
        w.WriteNumber("line", line);
        w.WriteNumber("column", column);
    });

    public static string Show(string id, int line, int column) => Write("show", w =>
    {
        w.WriteString("id", id);
        w.WriteNumber("line", line);
        w.WriteNumber("column", column);
    });

    public static string Close(string id) => Write("close", w => w.WriteString("id", id));

    /// <summary>Replace a tab's text with the file's (after it changed on disk); the tab is no longer dirty.
    /// Without <paramref name="force"/>, a tab the user has typed in keeps its text: the page answers
    /// <see cref="EditorEvent.Changed"/> with Dirty true (refused) or false (reloaded).</summary>
    public static string Reload(string id, string text, bool force = false) => Write("reload", w =>
    {
        w.WriteString("id", id);
        w.WriteString("text", text);
        w.WriteBoolean("force", force);
    });

    /// <summary>The tab's text is now what is on disk: no longer dirty.</summary>
    public static string Saved(string id) => Write("saved", w => w.WriteString("id", id));

    public static string Markers(string id, IReadOnlyList<EditorMarker> markers) => Write("markers", w =>
    {
        w.WriteString("id", id);
        w.WriteStartArray("markers");
        foreach (var m in markers)
        {
            w.WriteStartObject();
            w.WriteNumber("severity", m.Severity);
            w.WriteNumber("line", m.Line);
            w.WriteNumber("column", m.Column);
            w.WriteNumber("endColumn", m.EndColumn);
            w.WriteString("message", m.Message);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    });

    /// <summary>"vs" or "vs-dark".</summary>
    public static string Theme(string theme) => Write("theme", w => w.WriteString("theme", theme));

    public static string FontSize(int size) => Write("fontSize", w => w.WriteNumber("size", size));

    /// <summary>Put the caret back in the editor (after the app moved the focus to the page).</summary>
    public static string Focus() => Write("focus", _ => { });

    /// <summary>Show the tab's text side by side with the file's text on disk.</summary>
    public static string Compare(string id, string diskText) => Write("compare", w =>
    {
        w.WriteString("id", id);
        w.WriteString("diskText", diskText);
    });

    /// <summary>Ask for the current text of some tabs; the page answers with <see cref="EditorEvent.Texts"/>.</summary>
    public static string RequestTexts(int requestId, IReadOnlyList<string> ids) => Write("requestTexts", w =>
    {
        w.WriteNumber("requestId", requestId);
        w.WriteStartArray("ids");
        foreach (var id in ids) w.WriteStringValue(id);
        w.WriteEndArray();
    });

    private static string Write(string type, Action<Utf8JsonWriter> fields)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("type", type);
            fields(w);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>A message from the page, or null when it isn't one the app knows.</summary>
    public static EditorEvent? Parse(string json)
    {
        if (string.IsNullOrEmpty(json) || json.Length > MaxMessageChars) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object || !TryString(r, "type", out var type)) return null;
            return type switch
            {
                "ready" => new EditorEvent.Ready(),
                "changed" when TryString(r, "id", out var id) && TryBool(r, "dirty", out var dirty) => new EditorEvent.Changed(id, dirty),
                "save" when TryString(r, "id", out var id) && TryString(r, "text", out var text) => new EditorEvent.Save(id, text),
                "texts" when TryInt(r, "requestId", out var request) && TryTexts(r, out var byId) => new EditorEvent.Texts(request, byId),
                "key" when TryString(r, "command", out var command) => new EditorEvent.Key(command),
                "cursor" when TryString(r, "id", out var id) && TryInt(r, "line", out var line) && TryInt(r, "column", out var column)
                    => new EditorEvent.Cursor(id, line, column),
                "fontSizeChanged" when TryInt(r, "size", out var size) => new EditorEvent.FontSizeChanged(size),
                "compareClosed" when TryString(r, "id", out var id) => new EditorEvent.CompareClosed(id),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryString(JsonElement e, string name, out string value)
    {
        value = "";
        if (!e.TryGetProperty(name, out var p) || p.ValueKind != JsonValueKind.String) return false;
        value = p.GetString()!;
        return true;
    }

    private static bool TryInt(JsonElement e, string name, out int value)
    {
        value = 0;
        return e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out value);
    }

    private static bool TryBool(JsonElement e, string name, out bool value)
    {
        value = false;
        if (!e.TryGetProperty(name, out var p) || p.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return false;
        value = p.GetBoolean();
        return true;
    }

    private static bool TryTexts(JsonElement e, out IReadOnlyDictionary<string, string> byId)
    {
        var result = new Dictionary<string, string>();
        byId = result;
        if (!e.TryGetProperty("byId", out var p) || p.ValueKind != JsonValueKind.Object) return false;
        foreach (var item in p.EnumerateObject())
        {
            if (item.Value.ValueKind != JsonValueKind.String) return false;
            result[item.Name] = item.Value.GetString()!;
        }
        return true;
    }

    /// <summary>Monaco's language id for a file, by its extension.</summary>
    public static string LanguageFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".swift" => "swift",
        ".yml" or ".yaml" => "yaml",
        ".plist" or ".entitlements" or ".xml" or ".storyboard" or ".xib" => "xml",
        ".md" => "markdown",
        ".json" or ".resolved" => "json",
        ".sh" => "shell",
        ".c" or ".h" or ".m" => "c",
        ".cpp" or ".hpp" or ".mm" => "cpp",
        _ => "plaintext",
    };
}

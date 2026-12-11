using System.Buffers;
using System.Text;
using System.Text.Json;

namespace IosDevSetup.Services.Terminal;

/// <summary>What the terminal page tells the app.</summary>
public abstract record TerminalEvent
{
    /// <summary>The page loaded xterm.js and can take messages.</summary>
    public sealed record Ready : TerminalEvent;
    /// <summary>Keystrokes or pasted text for a terminal's shell.</summary>
    public sealed record Input(string Id, string Data) : TerminalEvent;
    /// <summary>The visible terminal's size in cells changed.</summary>
    public sealed record Size(string Id, int Cols, int Rows) : TerminalEvent;
    /// <summary>An app shortcut pressed in the page.</summary>
    public sealed record Command(string Name) : TerminalEvent;
    /// <summary>Text selected in the page, to put on the clipboard.</summary>
    public sealed record Copy(string Text) : TerminalEvent;
    /// <summary>The page wants the clipboard text pasted into this terminal.</summary>
    public sealed record PasteRequest(string Id) : TerminalEvent;
    /// <summary>Flow control: the terminal has written this many more chars of its output (counted in UTF-16 units,
    /// like the host counts what it sends).</summary>
    public sealed record Ack(string Id, int Chars) : TerminalEvent;
}

/// <summary>
/// The JSON messages between the app and the terminal page (terminal.js), both ways:
/// <c>{"t":"&lt;name&gt;", ...fields}</c>. Written and read by hand, like <see cref="EditorProtocol"/>;
/// anything the page sends that doesn't fit is ignored.
/// </summary>
public static class TerminalProtocol
{
    private const int MaxMessageChars = 8 * 1024 * 1024;

    /// <summary>The largest <c>ack</c> the app takes: far more than the page is ever sent at once (see
    /// <see cref="TerminalPump"/>), so a bigger count is not an acknowledgement.</summary>
    public const int MaxAckChars = 16 * 1024 * 1024;

    public static string Init(string theme, int fontSize, IReadOnlyList<(DomChord Chord, string Command)> keys) => Write("init", w =>
    {
        w.WriteString("theme", theme);
        w.WriteNumber("fontSize", fontSize);
        w.WriteStartArray("keys");
        foreach (var (chord, command) in keys)
        {
            w.WriteStartObject();
            w.WriteNumber("keyCode", chord.KeyCode);
            w.WriteBoolean("ctrl", chord.Ctrl);
            w.WriteBoolean("shift", chord.Shift);
            w.WriteBoolean("alt", chord.Alt);
            w.WriteString("command", command);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    });

    public static string Open(string id, string name) => Write("open", w => { w.WriteString("id", id); w.WriteString("name", name); });
    public static string Show(string id) => Write("show", w => w.WriteString("id", id));
    public static string Out(string id, string data) => Write("out", w => { w.WriteString("id", id); w.WriteString("data", Clean(data)); });
    public static string Close(string id) => Write("close", w => w.WriteString("id", id));
    public static string Clear(string id) => Write("clear", w => w.WriteString("id", id));
    public static string Paste(string id, string text) => Write("paste", w => { w.WriteString("id", id); w.WriteString("text", Clean(text)); });
    public static string Theme(string theme) => Write("theme", w => w.WriteString("theme", theme));
    public static string Focus() => Write("focus", _ => { });

    /// <summary>Utf8JsonWriter refuses a lone UTF-16 surrogate (clipboard text can hold one): it becomes U+FFFD.</summary>
    private static string Clean(string s)
    {
        StringBuilder? b = null;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                b?.Append(c).Append(s[++i]);
                i += b == null ? 1 : 0;
            }
            else if (char.IsSurrogate(c)) (b ??= new StringBuilder(s, 0, i, s.Length)).Append('�');
            else b?.Append(c);
        }
        return b?.ToString() ?? s;
    }

    private static string Write(string type, Action<Utf8JsonWriter> fields)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("t", type);
            fields(w);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>A message from the page, or null when it isn't one the app knows.</summary>
    public static TerminalEvent? Parse(string json)
    {
        if (string.IsNullOrEmpty(json) || json.Length > MaxMessageChars) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object || !TryString(r, "t", out var type)) return null;
            return type switch
            {
                "ready" => new TerminalEvent.Ready(),
                "in" when TryString(r, "id", out var id) && TryString(r, "data", out var data) => new TerminalEvent.Input(id, data),
                "size" when TryString(r, "id", out var id) && TryInt(r, "cols", out var cols) && TryInt(r, "rows", out var rows)
                    => new TerminalEvent.Size(id, cols, rows),
                "cmd" when TryString(r, "command", out var command) => new TerminalEvent.Command(command),
                "copy" when TryString(r, "text", out var text) => new TerminalEvent.Copy(text),
                "pasteRequest" when TryString(r, "id", out var id) => new TerminalEvent.PasteRequest(id),
                "ack" when TryString(r, "id", out var id) && TryInt(r, "chars", out var chars) && chars is >= 0 and <= MaxAckChars
                    => new TerminalEvent.Ack(id, chars),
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
}

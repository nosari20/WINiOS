using System.Buffers;
using System.Text;
using System.Text.Json;

namespace IosDevSetup.Services.Screen;

/// <summary>What the screen page tells the app.</summary>
public abstract record ScreenEvent
{
    /// <summary>The page loaded and can take messages.</summary>
    public sealed record Ready : ScreenEvent;
    /// <summary>The stream's state: starting, playing, offline, error or unsupported.</summary>
    public sealed record StateChanged(string Kind, string? Text) : ScreenEvent;
    /// <summary>The on-screen keyboard of the device appeared or went away.</summary>
    public sealed record KeyboardChanged(bool On) : ScreenEvent;
    /// <summary>The answer to <see cref="ScreenProtocol.Screenshot"/>: a PNG.</summary>
    public sealed record Shot(byte[] Png) : ScreenEvent;
    /// <summary>An app shortcut pressed in the page.</summary>
    public sealed record Key(string Command) : ScreenEvent;
}

/// <summary>
/// The JSON messages between the app and the screen page, both ways: <c>{"type":"&lt;name&gt;", ...fields}</c>.
/// Written and read by hand, like <see cref="EditorProtocol"/>; anything the page sends that doesn't fit is ignored.
/// </summary>
public static class ScreenProtocol
{
    /// <summary>Room for a 32 MB shot as base64 (44,739,244 chars) plus its JSON.</summary>
    private const int MaxMessageChars = 48 * 1024 * 1024;
    private const long MaxShotBytes = 32L * 1024 * 1024;

    private static readonly HashSet<string> States = ["starting", "playing", "offline", "error", "unsupported"];

    /// <summary>Everything the page needs to start: the server's password, "light" or "dark", and the app's shortcuts.</summary>
    public static string Init(string password, string theme, IReadOnlyList<(DomChord Chord, string Command)> keys) => Write("init", w =>
    {
        w.WriteString("password", password);
        w.WriteString("theme", theme);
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

    /// <summary>Press a hardware button of the device: "home" or "lock".</summary>
    public static string Button(string name) => Write("button", w => w.WriteString("name", name));

    /// <summary>Ask for a picture of the screen; the page answers with <see cref="ScreenEvent.Shot"/>.</summary>
    public static string Screenshot() => Write("screenshot", _ => { });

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

    /// <summary>A message from the page, or null when it isn't one the app knows. Never throws.</summary>
    public static ScreenEvent? Parse(string json)
    {
        if (string.IsNullOrEmpty(json) || json.Length > MaxMessageChars) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object || !TryString(r, "type", out var type)) return null;
            switch (type)
            {
                case "ready":
                    return new ScreenEvent.Ready();
                case "state" when TryString(r, "kind", out var kind) && States.Contains(kind):
                    string? text = null;
                    if (r.TryGetProperty("text", out var t))
                    {
                        if (t.ValueKind == JsonValueKind.String) text = t.GetString();
                        else if (t.ValueKind != JsonValueKind.Null) return null;
                    }
                    return new ScreenEvent.StateChanged(kind, text);
                case "keyboard" when r.TryGetProperty("on", out var on) && on.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    return new ScreenEvent.KeyboardChanged(r.GetProperty("on").GetBoolean());
                case "key" when TryString(r, "command", out var command):
                    return new ScreenEvent.Key(command);
                case "shot" when TryString(r, "png", out var b64):
                    return ParseShot(b64);
                default:
                    return null;
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static ScreenEvent.Shot? ParseShot(string b64)
    {
        // Base64 is 4 characters per 3 bytes: refuse before decoding anything.
        var padding = b64.EndsWith("==", StringComparison.Ordinal) ? 2 : b64.EndsWith('=') ? 1 : 0;
        if ((long)b64.Length / 4 * 3 - padding > MaxShotBytes) return null;
        var bytes = new byte[b64.Length / 4 * 3 + 3];
        if (!Convert.TryFromBase64String(b64, bytes, out var written) || written > MaxShotBytes) return null;
        return new ScreenEvent.Shot(bytes.AsSpan(0, written).ToArray());
    }

    private static bool TryString(JsonElement e, string name, out string value)
    {
        value = "";
        if (!e.TryGetProperty(name, out var p) || p.ValueKind != JsonValueKind.String) return false;
        value = p.GetString()!;
        return true;
    }
}

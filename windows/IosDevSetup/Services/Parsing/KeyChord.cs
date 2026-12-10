using System.Text;
using System.Text.Json;

namespace IosDevSetup.Services;

/// <summary>A shortcut as a browser keydown event shows it: <see cref="Key"/> compares with event.key
/// (lowercase for letters), <see cref="Code"/> with event.code; one of them is set.</summary>
public sealed record DomChord(string? Key, string? Code, bool Ctrl, bool Shift, bool Alt);

/// <summary>Modifier keys of a shortcut (values match Windows.System.VirtualKeyModifiers).</summary>
[Flags]
public enum KeyMods { None = 0, Ctrl = 1, Alt = 2, Shift = 4 }

/// <summary>A keyboard shortcut: a Windows virtual-key code plus modifiers, written like "Ctrl+Shift+B".</summary>
public readonly record struct KeyChord(int Key, KeyMods Mods)
{
    private static readonly Dictionary<string, int> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Enter"] = 0x0D, ["Esc"] = 0x1B, ["Escape"] = 0x1B, ["Space"] = 0x20, ["Tab"] = 0x09,
        ["Backspace"] = 0x08, ["Delete"] = 0x2E, ["Del"] = 0x2E, ["Insert"] = 0x2D, ["Home"] = 0x24, ["End"] = 0x23,
        ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["Up"] = 0x26, ["Down"] = 0x28, ["Left"] = 0x25, ["Right"] = 0x27,
        [","] = 0xBC, ["."] = 0xBE, ["/"] = 0xBF, ["`"] = 0xC0, [";"] = 0xBA, ["="] = 0xBB, ["-"] = 0xBD,
        ["["] = 0xDB, ["]"] = 0xDD, ["\\"] = 0xDC, ["'"] = 0xDE,
    };

    /// <summary>Parses "Ctrl+Shift+B", "F5", "Ctrl+,", "Shift+F8" (case-insensitive). Null when invalid.</summary>
    public static KeyChord? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var mods = KeyMods.None;
        var rest = text.Trim();
        while (true)
        {
            if (rest.Length < 2) break;
            var plus = rest.IndexOf('+', 1);  // a key of "+" itself isn't supported; "Ctrl++" isn't either
            if (plus < 0) break;
            var part = rest[..plus].Trim();
            var mod = part.ToLowerInvariant() switch
            {
                "ctrl" or "control" => KeyMods.Ctrl,
                "shift" => KeyMods.Shift,
                "alt" => KeyMods.Alt,
                _ => (KeyMods?)null,
            };
            if (mod == null) return null;
            mods |= mod.Value;
            rest = rest[(plus + 1)..].Trim();
        }
        var key = KeyCode(rest);
        return key == null ? null : new KeyChord(key.Value, mods);
    }

    private static int? KeyCode(string name)
    {
        if (name.Length == 1 && char.IsAsciiLetter(name[0])) return char.ToUpperInvariant(name[0]);
        if (name.Length == 1 && char.IsAsciiDigit(name[0])) return name[0];
        if (name.Length is 2 or 3 && (name[0] is 'F' or 'f') && int.TryParse(name[1..], out var f) && f is >= 1 and <= 24)
            return 0x70 + f - 1;
        return Named.TryGetValue(name, out var code) ? code : null;
    }

    private static readonly Dictionary<int, string> DomNames = new()
    {
        [0x0D] = "Enter", [0x1B] = "Escape", [0x09] = "Tab", [0x2E] = "Delete", [0x24] = "Home", [0x23] = "End",
        [0x21] = "PageUp", [0x22] = "PageDown", [0x26] = "ArrowUp", [0x28] = "ArrowDown", [0x25] = "ArrowLeft",
        [0x27] = "ArrowRight", [0xBC] = ",", [0xBE] = ".", [0xBF] = "/", [0xBA] = ";",
    };

    /// <summary>
    /// The chord as the editor page sees it in a keydown event, or null when it can't be told there. Letters
    /// match the typed character (event.key) and digits the physical key (event.code), like WinUI's keyboard
    /// accelerators, so the same shortcut works in the editor on any keyboard layout.
    /// </summary>
    public DomChord? ToDom()
    {
        var (ctrl, shift, alt) = (Mods.HasFlag(KeyMods.Ctrl), Mods.HasFlag(KeyMods.Shift), Mods.HasFlag(KeyMods.Alt));
        return Key switch
        {
            >= 'A' and <= 'Z' => new DomChord(char.ToLowerInvariant((char)Key).ToString(), null, ctrl, shift, alt),
            >= '0' and <= '9' => new DomChord(null, "Digit" + (char)Key, ctrl, shift, alt),
            >= 0x70 and <= 0x87 => new DomChord("F" + (Key - 0x70 + 1), null, ctrl, shift, alt),
            _ => DomNames.TryGetValue(Key, out var name) ? new DomChord(name, null, ctrl, shift, alt) : null,
        };
    }

    public override string ToString()
    {
        var text = new StringBuilder();
        if (Mods.HasFlag(KeyMods.Ctrl)) text.Append("Ctrl+");
        if (Mods.HasFlag(KeyMods.Alt)) text.Append("Alt+");
        if (Mods.HasFlag(KeyMods.Shift)) text.Append("Shift+");
        var key = Key;
        text.Append(key switch
        {
            >= 'A' and <= 'Z' or >= '0' and <= '9' => ((char)key).ToString(),
            >= 0x70 and <= 0x87 => "F" + (key - 0x70 + 1),
            _ => Named.FirstOrDefault(kv => kv.Value == key && kv.Key.Length <= 9 && kv.Key != "Escape" && kv.Key != "Del").Key ?? $"#{key}",
        });
        return text.ToString();
    }
}

/// <summary>The keyboard shortcuts: built-in ones, changed by the user's keybindings.json
/// (a JSON array of { "key": "Ctrl+R", "command": "run" }; an empty command removes a built-in key).</summary>
public sealed class Keybindings
{
    public static readonly (string Key, string Command)[] Defaults =
    [
        ("F5", "run"), ("Ctrl+R", "run"),
        ("Shift+F5", "stop"), ("Ctrl+.", "stop"),
        ("Ctrl+B", "build"), ("Ctrl+Shift+B", "build"),
        ("Ctrl+U", "test"),
        ("Ctrl+Shift+K", "clean"),
        ("F8", "next-issue"), ("Shift+F8", "prev-issue"),
        ("Ctrl+Shift+N", "new-project"), ("Ctrl+O", "open-folder"), ("Ctrl+Shift+O", "editor"),
        ("Ctrl+Shift+P", "palette"), ("F1", "palette"),
        ("Ctrl+Shift+E", "toggle-explorer"), ("Ctrl+J", "toggle-panel"),
        ("Ctrl+Shift+U", "show-output"), ("Ctrl+Shift+M", "show-issues"), ("Ctrl+Shift+Y", "show-log"),
        ("Ctrl+Shift+C", "show-console"),
        ("Ctrl+,", "view:settings"),
        ("Ctrl+1", "view:project"), ("Ctrl+2", "view:screen"), ("Ctrl+3", "view:device"), ("Ctrl+4", "view:environment"),
        ("Ctrl+5", "view:code"),
        ("Ctrl+S", "save"), ("Ctrl+Shift+S", "save-all"), ("Ctrl+W", "close-tab"), ("Alt+Shift+O", "open-external"),
        ("F6", "focus-next-area"),
    ];

    /// <summary>Commands the editor page handles itself rather than passing on.</summary>
    private static readonly HashSet<string> EditorOwn = ["save"];

    /// <summary>Key to command, in the order to show them.</summary>
    public List<(KeyChord Key, string Command)> Bindings { get; } = [];

    /// <summary>Lines of keybindings.json that couldn't be used, for a notice.</summary>
    public List<string> Problems { get; } = [];

    public static Keybindings Create(string? userJson)
    {
        var result = new Keybindings();
        foreach (var (key, command) in Defaults) result.Set(KeyChord.Parse(key)!.Value, command);
        if (string.IsNullOrWhiteSpace(userJson)) return result;
        try
        {
            using var doc = JsonDocument.Parse(userJson, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind != JsonValueKind.Array) { result.Problems.Add("keybindings.json must be a JSON array."); return result; }
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var key = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("key", out var k) ? k.GetString() : null;
                var command = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("command", out var c) ? c.GetString() : null;
                if (KeyChord.Parse(key) is not { } chord || command == null)
                {
                    result.Problems.Add($"Not a valid entry: {item.GetRawText()}");
                    continue;
                }
                result.Set(chord, command.Trim());
            }
        }
        catch (JsonException ex)
        {
            result.Problems.Add("keybindings.json isn't valid JSON: " + ex.Message);
        }
        return result;
    }

    private void Set(KeyChord key, string command)
    {
        Bindings.RemoveAll(b => b.Key == key);
        if (command.Length > 0) Bindings.Add((key, command));
    }

    /// <summary>The shortcuts the editor page passes on to the app while it has the keyboard focus: all of
    /// them, the user's included, except the ones the page handles itself (Ctrl+S).</summary>
    public IReadOnlyList<(DomChord Chord, string Command)> ForEditor() =>
        Bindings.Where(b => !EditorOwn.Contains(b.Command))
            .Select(b => (Chord: b.Key.ToDom(), b.Command))
            .Where(b => b.Chord != null)
            .Select(b => (b.Chord!, b.Command))
            .ToList();

    /// <summary>The first shortcut of a command, for menus and the palette.</summary>
    public string? ShortcutFor(string command) =>
        Bindings.FirstOrDefault(b => b.Command == command) is { Command: not null } b ? b.Key.ToString() : null;

    /// <summary>All shortcuts of a command, e.g. "F5, Ctrl+R".</summary>
    public string AllShortcutsFor(string command) =>
        string.Join(", ", Bindings.Where(b => b.Command == command).Select(b => b.Key.ToString()));

    /// <summary>A starting keybindings.json: the built-in shortcuts, to edit.</summary>
    public static string Template()
    {
        var lines = Defaults.Select(d => $"  {{ \"key\": \"{d.Key}\", \"command\": \"{d.Command}\" }}");
        return "// Keyboard shortcuts of iOS Dev Setup. Change a key, add one, or set \"command\": \"\" to remove a built-in key.\n" +
               "// Saved changes apply when the window is next activated.\n[\n" + string.Join(",\n", lines) + "\n]\n";
    }
}

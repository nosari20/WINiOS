using System.Text;
using System.Text.Json;

namespace IosDevSetup.Services;

/// <summary>A shortcut as the editor page matches it in a keydown event: <see cref="KeyCode"/> is the Windows
/// virtual key, which Chromium on Windows reports as event.keyCode.</summary>
public sealed record DomChord(int KeyCode, bool Ctrl, bool Shift, bool Alt);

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

    /// <summary>
    /// The chord as the editor page matches it: by virtual key, like WinUI's keyboard accelerators, so a
    /// shortcut does in the editor what it does in the rest of the app on any keyboard layout (a Russian
    /// keyboard's B key types "и" but is still VK_B; AZERTY's Ctrl+. is its ";" key, VK_OEM_PERIOD).
    /// </summary>
    public DomChord ToDom() =>
        new(Key, Mods.HasFlag(KeyMods.Ctrl), Mods.HasFlag(KeyMods.Shift), Mods.HasFlag(KeyMods.Alt));

    /// <summary>Whether the app keeps this key while a terminal has the focus (rule A): F-keys with any
    /// modifiers, every Ctrl+Shift and Alt+Shift chord, Ctrl+Tab, Ctrl+J, Ctrl+`, Ctrl+top-row digit, Ctrl+, and
    /// Ctrl+. Everything else goes to the shell, Ctrl+Alt (AltGr) keys included.</summary>
    public static bool StaysWithAppInTerminal(KeyChord key)
    {
        if (key.Key is >= 0x70 and <= 0x87) return true;
        var ctrl = key.Mods.HasFlag(KeyMods.Ctrl);
        var alt = key.Mods.HasFlag(KeyMods.Alt);
        var shift = key.Mods.HasFlag(KeyMods.Shift);
        if (ctrl && alt) return false;
        if (shift) return ctrl || alt;
        if (!ctrl) return false;
        return key.Key is 0x09 or 'J' or 0xC0 or 0xBC or 0xBE or (>= '0' and <= '9');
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
        ("Ctrl+Shift+E", "toggle-explorer"), ("Ctrl+J", "toggle-panel"), ("Ctrl+`", "toggle-terminal"), ("Ctrl+Shift+D", "toggle-device"),
        ("Ctrl+Shift+U", "show-output"), ("Ctrl+Shift+M", "show-issues"), ("Ctrl+Shift+Y", "show-log"),
        ("Ctrl+Shift+C", "show-console"),
        ("Ctrl+,", "view:settings"),
        ("Ctrl+1", "view:project"), ("Ctrl+2", "view:screen"), ("Ctrl+3", "view:device"), ("Ctrl+4", "view:environment"),
        ("Ctrl+5", "view:code"),
        ("Ctrl+S", "save"), ("Ctrl+Shift+S", "save-all"), ("Ctrl+W", "close-tab"), ("Alt+Shift+O", "open-external"),
        ("F6", "focus-next-area"),
        ("Ctrl+P", "go-to-file"), ("Ctrl+Tab", "next-tab"), ("Ctrl+Shift+Tab", "prev-tab"),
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
            .Select(b => (b.Key.ToDom(), b.Command))
            .ToList();

    /// <summary>The shortcuts the screen page passes on to the app while it has the keyboard focus: all of
    /// them, the user's included, <c>save</c> too (the page has no editor behaviour of its own).</summary>
    public IReadOnlyList<(DomChord Chord, string Command)> ForScreen() =>
        Bindings.Select(b => (b.Key.ToDom(), b.Command)).ToList();

    /// <summary>The shortcuts the terminal page passes on to the app while it has the keyboard focus: the
    /// bindings, the user's included, whose key stays with the app (<see cref="KeyChord.StaysWithAppInTerminal"/>);
    /// every other key belongs to the shell.</summary>
    public IReadOnlyList<(DomChord Chord, string Command)> ForTerminal() =>
        Bindings.Where(b => KeyChord.StaysWithAppInTerminal(b.Key))
            .Select(b => (b.Key.ToDom(), b.Command))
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

using System.Globalization;
using System.Text;

namespace IosDevSetup.Services;

/// <summary>
/// What type and press send to the screen server's /key: HID keyboard usages (page 7) of a US layout, Shift
/// (<see cref="Shift"/>) first for capitals and shifted symbols. The same usages as screen-core.js's key table.
/// </summary>
public static class HidText
{
    public const int Shift = 0xE1, Return = 0x28, Escape = 0x29, Delete = 0x2A, Tab = 0x2B, Space = 0x2C;

    // The US keys of the symbols: unshifted, then shifted, on the same usage.
    private static readonly Dictionary<char, int[]> Symbols = Build();

    private static Dictionary<char, int[]> Build()
    {
        var map = new Dictionary<char, int[]> { [' '] = [Space], ['\n'] = [Return], ['\t'] = [Tab] };
        for (var i = 0; i < 26; i++)
        {
            map[(char)('a' + i)] = [0x04 + i];
            map[(char)('A' + i)] = [Shift, 0x04 + i];
        }
        // 1..9 are 0x1E..0x26, 0 is 0x27; their shifted symbols on a US keyboard.
        const string digits = "1234567890", shifted = "!@#$%^&*()";
        for (var i = 0; i < 10; i++)
        {
            map[digits[i]] = [0x1E + i];
            map[shifted[i]] = [Shift, 0x1E + i];
        }
        foreach (var (plain, upper, usage) in new[]
        {
            ('-', '_', 0x2D), ('=', '+', 0x2E), ('[', '{', 0x2F), (']', '}', 0x30), ('\\', '|', 0x31),
            (';', ':', 0x33), ('\'', '"', 0x34), ('`', '~', 0x35), (',', '<', 0x36), ('.', '>', 0x37), ('/', '?', 0x38),
        })
        {
            map[plain] = [usage];
            map[upper] = [Shift, usage];
        }
        return map;
    }

    /// <summary>
    /// One chord (the usages held together) per character; a line break (\n, \r\n or \r) presses Return, a tab Tab.
    /// Null, with <paramref name="error"/> naming the first character it can't type, for anything outside printable
    /// ASCII.
    /// </summary>
    public static IReadOnlyList<int[]>? Chords(string text, out string? error)
    {
        ArgumentNullException.ThrowIfNull(text);
        var chords = new List<int[]>();
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                chords.Add([Return]);
                continue;
            }
            if (Symbols.TryGetValue(c, out var usages))
            {
                chords.Add(usages);
                continue;
            }
            // Name the whole character (an emoji is two chars), and its code for the invisible ones.
            Rune.DecodeFromUtf16(text.AsSpan(i), out var rune, out _);   // a lone surrogate gives U+FFFD
            var shown = Rune.IsControl(rune) ? "" : $"\"{rune}\" ";
            error = $"type can't type {shown}(U+{rune.Value.ToString("X4", CultureInfo.InvariantCulture)}): only printable ASCII "
                + "(a US keyboard), line breaks and tabs.";
            return null;
        }
        error = null;
        return chords;
    }

    /// <summary>
    /// The usage sets to post to /key, in order, for one chord (a pause after each): the key down, then all up. A
    /// shifted chord presses Shift alone first and lets go of the key before Shift: iOS ignores a Shift that arrives
    /// in the same report as its key (seen on a device).
    /// </summary>
    public static IReadOnlyList<int[]> Steps(int[] chord)
    {
        ArgumentNullException.ThrowIfNull(chord);
        return chord.Length > 1 && chord[0] == Shift ? [[Shift], chord, [Shift], []] : [chord, []];
    }

    /// <summary>The keys press sends as keyboard usages (home and lock are buttons, not keys).</summary>
    public static readonly IReadOnlyDictionary<string, int> Keys = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["return"] = Return,
        ["delete"] = Delete,
        ["tab"] = Tab,
        ["escape"] = Escape,
        ["up"] = 0x52,
        ["down"] = 0x51,
        ["left"] = 0x50,
        ["right"] = 0x4F,
    };

    /// <summary>The chord of a key press names (<see cref="Keys"/>); null for another name.</summary>
    public static int[]? Named(string name) => Keys.TryGetValue(name, out var usage) ? [usage] : null;
}

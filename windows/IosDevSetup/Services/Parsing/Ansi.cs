using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

/// <summary>Removes terminal escape sequences from tool output.</summary>
public static partial class Ansi
{
    // CSI (colors, cursor: ESC [ ... final), OSC (hyperlinks, titles: ESC ] ... BEL or ESC \),
    // and character set switches (ESC ( B).
    [GeneratedRegex(@"\x1B\[[0-9;?]*[ -/]*[@-~]|\x1B\][^\x07\x1B]*(?:\x07|\x1B\\)|\x1B[()][A-Z0-9]")]
    private static partial Regex EscapeRegex();

    /// <summary>The text without escape sequences or NUL characters; the same string when there are none.</summary>
    public static string Strip(string text)
    {
        if (text.IndexOfAny(['\x1B', '\0']) < 0) return text;
        return EscapeRegex().Replace(text, string.Empty).Replace("\0", string.Empty);
    }
}

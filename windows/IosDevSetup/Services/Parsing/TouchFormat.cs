using System.Globalization;

namespace IosDevSetup.Services;

/// <summary>
/// The touch commands (tap, swipe, type, press): their arguments, their refusals and their result lines. Positions
/// are pixels of the device's last screenshot; the window checks them against it (<see cref="ScreenGeometry.PixelError"/>),
/// the command line only checks that they are whole numbers.
/// </summary>
public static class TouchFormat
{
    public const string MsOption = "--ms";
    public const int DefaultSwipeMs = 300, MinSwipeMs = 50, MaxSwipeMs = 5000;

    /// <summary>The names press takes: the two buttons, then the keys (<see cref="HidText.Keys"/>).</summary>
    public static readonly IReadOnlyList<string> PressNames = ["home", "lock", .. HidText.Keys.Keys];

    /// <summary>The buttons press sends to /button rather than /key.</summary>
    public static bool IsButton(string name) => name is "home" or "lock";

    public const string SettingOff = "The command line may not touch the device (Settings > Run).";
    public const string OldIos = "Touch needs iOS 27 or later; screenshot works on this device.";
    public const string NoScreenshot = "Take a screenshot first: tap positions are its pixels.";
    public const string Turned = "The screen turned since the last screenshot: take a new one.";

    /// <summary>What's wrong with a touch command's arguments (checked before the window starts, and again there);
    /// null when fine.</summary>
    public static string? RequestError(AgentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        switch (request.Command)
        {
            case "tap" or "swipe":
                foreach (var value in request.Positional)
                    if (Pixel(value) == null)
                        return $"{request.Command}: {Shown(value)} isn't a pixel position: write whole numbers, such as {request.Command} 120 640.";
                if (request.Value(MsOption) is { } ms && Ms(ms) == null)
                    return $"{MsOption} {ms}: write a whole number of milliseconds from {MinSwipeMs} to {MaxSwipeMs}.";
                return null;
            case "type":
                var text = request.Positional.Count > 0 ? request.Positional[0] : "";
                if (text.Length == 0) return "type needs some text: type \"hello\".";
                HidText.Chords(text, out var error);
                return error;
            case "press":
                return PressError(request.Positional.Count > 0 ? request.Positional[0] : "");
            default:
                return null;
        }
    }

    /// <summary>Why press can't press this name (listing the names it can); null when it can.</summary>
    public static string? PressError(string name) =>
        PressNames.Contains(name) ? null : $"press can't press {Shown(name)}: press {string.Join(", ", PressNames)}.";

    private static string Shown(string value) => value.Length == 0 ? "\"\"" : value;

    /// <summary>A pixel coordinate: a whole number (negative ones too: the window says they are outside).</summary>
    public static int? Pixel(string text) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static int? Ms(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= MinSwipeMs and <= MaxSwipeMs ? n : null;

    /// <summary>How long a swipe lasts: --ms, else <see cref="DefaultSwipeMs"/>.</summary>
    public static int SwipeMs(AgentRequest request) =>
        request.Value(MsOption) is { } text && Ms(text) is { } ms ? ms : DefaultSwipeMs;

    // The screen server's request bodies (the page's screen.js sends the same).

    /// <summary>POST /touch: type contact or release, at a native panel point (0..65535).</summary>
    public static string TouchBody(string type, int x, int y) =>
        string.Create(CultureInfo.InvariantCulture, $"{{\"type\":\"{type}\",\"x\":{x},\"y\":{y}}}");

    /// <summary>POST /key: the usages held now (none: every key up).</summary>
    public static string KeyBody(IEnumerable<int> usages) =>
        "{\"usages\":[" + string.Join(",", usages.Select(u => u.ToString(CultureInfo.InvariantCulture))) + "]}";

    /// <summary>POST /button: a press of home or lock.</summary>
    public static string ButtonBody(string name) => $"{{\"name\":\"{name}\",\"state\":\"press\"}}";

    /// <summary>A refused request: the path, the status and what the server said (on one line, cut to 200
    /// characters).</summary>
    public static string Answered(string path, int status, string? body)
    {
        var text = string.Join(' ', (body ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length > 200) text = text[..200] + "...";
        if (text.Length == 0) return $"{path} answered {status}.";
        return $"{path} answered {status}: {text}" + (text[^1] is '.' or '!' or '?' ? "" : ".");
    }

    public static string Tapped(int x, int y) => $"Tapped {x},{y}.";

    public static string Swiped(int x1, int y1, int x2, int y2) => $"Swiped {x1},{y1} to {x2},{y2}.";

    public static string Typed(int count) => count == 1 ? "Typed 1 character." : $"Typed {count} characters.";

    public static string Pressed(string name) => $"Pressed {name}.";
}

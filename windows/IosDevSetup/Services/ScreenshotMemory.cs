namespace IosDevSetup.Services;

/// <summary>
/// The size of the last screenshot of each device (by UDID), since the window started: the touch
/// commands take positions in those pixels. The UDID is a key only; it is never printed or logged.
/// </summary>
public static class ScreenshotMemory
{
    private static readonly Dictionary<string, (int W, int H)> Shots = new(StringComparer.Ordinal);

    public static void Remember(string udid, int width, int height)
    {
        lock (Shots) Shots[udid] = (width, height);
    }

    /// <summary>The last screenshot's size for this device; null when none was taken (or no device).</summary>
    public static (int W, int H)? Last(string? udid)
    {
        if (udid == null) return null;
        lock (Shots) return Shots.TryGetValue(udid, out var size) ? size : null;
    }
}

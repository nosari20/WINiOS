using System.Buffers.Binary;
using System.Globalization;

namespace IosDevSetup.Services;

/// <summary>What the screenshot command reads from the picture, and where it saves it.</summary>
public static class ScreenGeometry
{
    /// <summary>The option that names the file (client and window check it: <see cref="OutError"/>).</summary>
    public const string OutOption = "--out";

    private static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Pixel size from a PNG's IHDR chunk (the first 24 bytes); null when it isn't a PNG.</summary>
    public static (int Width, int Height)? PngSize(ReadOnlySpan<byte> header)
    {
        if (header.Length < 24 || !header[..8].SequenceEqual(Signature) || !header.Slice(12, 4).SequenceEqual("IHDR"u8))
            return null;
        var width = BinaryPrimitives.ReadUInt32BigEndian(header[16..]);
        var height = BinaryPrimitives.ReadUInt32BigEndian(header[20..]);
        return width is 0 or > int.MaxValue || height is 0 or > int.MaxValue ? null : ((int)width, (int)height);
    }

    /// <summary>"portrait" when the picture is at least as tall as wide, else "landscape".</summary>
    public static string Orientation(int width, int height) => height >= width ? "portrait" : "landscape";

    /// <summary>A screenshot's file name: yyyyMMdd-HHmmss.png.</summary>
    public static string ShotFileName(DateTime now) => now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".png";

    /// <summary>Where a screenshot goes by default: &lt;project&gt;\xtool\screenshots\yyyyMMdd-HHmmss.png.</summary>
    public static string DefaultShotPath(string projectFolder, DateTime now) =>
        Path.Combine(projectFolder, "xtool", "screenshots", ShotFileName(now));

    /// <summary>The command's result line.</summary>
    public static string ResultLine(string path, int width, int height) =>
        $"Screenshot: {path} ({width} × {height} px, {Orientation(width, height)})";

    /// <summary>Why --out can't be used (it must be a full path to a .png in an existing folder); null when it can.</summary>
    public static string? OutError(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return $"{OutOption} needs a file name ending in .png.";
        if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return $"{OutOption} must name a .png file: {path}";
        if (!Path.IsPathFullyQualified(path)) return $"{OutOption} must be a full path: {path}";
        return Path.GetDirectoryName(path) is { Length: > 0 } folder && Directory.Exists(folder) ? null
            : $"The folder for {OutOption} doesn't exist: {path}";
    }

    // ------------------------------------------------------------------ touch: screenshot pixels to the panel

    /// <summary>Degrees in 0..359: -90 is 270 (as screen-core.js normalises them).</summary>
    public static int Normalise(int rotation) => ((rotation % 360) + 360) % 360;

    /// <summary>Why a position can't be touched (outside the last screenshot, <paramref name="width"/> ×
    /// <paramref name="height"/>); null when it is inside.</summary>
    public static string? PixelError(int x, int y, int width, int height) =>
        x >= 0 && y >= 0 && x < width && y < height ? null
            : $"{x},{y} is outside the screenshot ({width} × {height}): positions are its pixels, from 0,0 at the top left.";

    /// <summary>A screenshot pixel as upright fractions of the screen, at the pixel's centre.</summary>
    public static (double Fx, double Fy) Fraction(double x, double y, int width, int height) =>
        ((x + 0.5) / width, (y + 0.5) / height);

    /// <summary>
    /// An upright point (fractions) on the native portrait panel, 0..65535; a point outside is held at the edge.
    /// <paramref name="rotation"/>: degrees clockwise that turn the native picture upright (/codec's display.rotation).
    /// The C# twin of screen-core.js toNative (same cases in the tests), rounding halves up like Math.round.
    /// </summary>
    public static (int X, int Y) ToNative(double fx, double fy, int rotation)
    {
        fx = Math.Clamp(fx, 0, 1);
        fy = Math.Clamp(fy, 0, 1);
        var (x, y) = Normalise(rotation) switch
        {
            270 => (1 - fy, fx),
            90 => (fy, 1 - fx),
            180 => (1 - fx, 1 - fy),
            _ => (fx, fy),
        };
        return ((int)Math.Floor(x * 65535 + 0.5), (int)Math.Floor(y * 65535 + 0.5));
    }

    /// <summary>True when the screen, upright now (the panel's size turned by its rotation), has the size of the
    /// remembered screenshot: false once the device has turned a quarter since.</summary>
    public static bool SameUpright((int W, int H) shot, (int W, int H, int Rotation) panel)
    {
        var quarter = Normalise(panel.Rotation) is 90 or 270;
        var upright = quarter ? (panel.H, panel.W) : (panel.W, panel.H);
        return upright == shot;
    }

    /// <summary>How often a swipe moves its finger.</summary>
    public const int SwipeStepMs = 16;

    /// <summary>How long to wait before sending point <paramref name="index"/> of a swipe, <paramref name="elapsed"/>
    /// after its first: until index × <see cref="SwipeStepMs"/>, nothing when behind (the swipe lasts about --ms
    /// however slow the requests).</summary>
    public static TimeSpan WaitBeforePoint(int index, TimeSpan elapsed)
    {
        var due = TimeSpan.FromMilliseconds(index * SwipeStepMs) - elapsed;
        return due > TimeSpan.Zero ? due : TimeSpan.Zero;
    }

    /// <summary>A swipe's points, in pixels: the start, then one per <see cref="SwipeStepMs"/> over
    /// <paramref name="ms"/> (at least one step) along a straight line, the end last.</summary>
    public static IReadOnlyList<(double X, double Y)> SwipePoints((double X, double Y) from, (double X, double Y) to, int ms)
    {
        var steps = Math.Max(1, (int)Math.Round(ms / (double)SwipeStepMs, MidpointRounding.AwayFromZero));
        var points = new List<(double, double)>(steps + 1);
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (double)steps;
            points.Add((from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * t));
        }
        return points;
    }
}

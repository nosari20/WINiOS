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
}

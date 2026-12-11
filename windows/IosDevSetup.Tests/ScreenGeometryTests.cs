using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>What the screenshot command reads from the PNG and where it puts it.</summary>
public class ScreenGeometryTests
{
    // The 8-byte signature, then the IHDR chunk: length 13, "IHDR", width, height (big endian).
    private static byte[] Png(int width, int height)
    {
        var bytes = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' };
        bytes.AddRange(BigEndian((uint)width));
        bytes.AddRange(BigEndian((uint)height));
        bytes.AddRange(new byte[] { 8, 6, 0, 0, 0 });
        return [.. bytes];
    }

    private static byte[] BigEndian(uint value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

    [Fact]
    public void Png_size_is_read_from_ihdr() => Assert.Equal((2, 3), ScreenGeometry.PngSize(Png(2, 3)));

    [Fact]
    public void Png_size_reads_large_screens() => Assert.Equal((2360, 1640), ScreenGeometry.PngSize(Png(2360, 1640)));

    [Fact]
    public void Not_a_png_gives_null()
    {
        Assert.Null(ScreenGeometry.PngSize("not a picture at all, just text"u8));
        Assert.Null(ScreenGeometry.PngSize([]));
        Assert.Null(ScreenGeometry.PngSize(Png(2, 3).AsSpan(0, 20)));   // cut off
        var noIhdr = Png(2, 3);
        noIhdr[12] = (byte)'X';
        Assert.Null(ScreenGeometry.PngSize(noIhdr));
        Assert.Null(ScreenGeometry.PngSize(Png(0, 3)));                  // a picture has size
    }

    [Fact]
    public void Orientation_from_size()
    {
        Assert.Equal("landscape", ScreenGeometry.Orientation(2360, 1640));
        Assert.Equal("portrait", ScreenGeometry.Orientation(1640, 2360));
        Assert.Equal("portrait", ScreenGeometry.Orientation(100, 100));
    }

    [Fact]
    public void Default_path_is_in_the_xtool_folder() =>
        Assert.Equal(@"C:\src\MyApp\xtool\screenshots\20261211-213105.png",
            ScreenGeometry.DefaultShotPath(@"C:\src\MyApp", new DateTime(2026, 12, 11, 21, 31, 5)));

    [Fact]
    public void Result_line_names_path_size_and_orientation() =>
        Assert.Equal("Screenshot: C:\\a\\b.png (2360 × 1640 px, landscape)", ScreenGeometry.ResultLine(@"C:\a\b.png", 2360, 1640));

    [Fact]
    public void Out_path_must_be_a_png_in_an_existing_folder()
    {
        var folder = Path.GetTempPath();
        Assert.Null(ScreenGeometry.OutError(Path.Combine(folder, "shot.png")));
        Assert.Null(ScreenGeometry.OutError(Path.Combine(folder, "SHOT.PNG")));
        Assert.NotNull(ScreenGeometry.OutError(Path.Combine(folder, "shot.jpg")));
        Assert.NotNull(ScreenGeometry.OutError(Path.Combine(folder, "no-such-folder-3f9a", "shot.png")));
        Assert.NotNull(ScreenGeometry.OutError(@"shot.png"));   // not absolute
        Assert.NotNull(ScreenGeometry.OutError(""));
    }

    [Fact]
    public void Memory_keeps_the_last_size_per_device()
    {
        Assert.Null(ScreenshotMemory.Last("device-a"));
        ScreenshotMemory.Remember("device-a", 1640, 2360);
        ScreenshotMemory.Remember("device-b", 100, 200);
        ScreenshotMemory.Remember("device-a", 2360, 1640);
        Assert.Equal((2360, 1640), ScreenshotMemory.Last("device-a"));
        Assert.Equal((100, 200), ScreenshotMemory.Last("device-b"));
        Assert.Null(ScreenshotMemory.Last(null));
    }
}

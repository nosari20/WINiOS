using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>The build tools and the iOS SDK go into Ubuntu's disk, a file on a Windows drive.</summary>
public class InstallSpaceTests
{
    private const long Gb = 1L << 30;

    [Fact]
    public void Enough_room_says_nothing()
    {
        Assert.Null(InstallSpace.Problem("The iOS SDK", InstallSpace.SdkBytes, 200 * Gb, @"C:\"));
    }

    [Fact]
    public void Too_little_room_says_how_much_is_needed_and_free_and_where()
    {
        var problem = InstallSpace.Problem("The iOS SDK", InstallSpace.SdkBytes, 3 * Gb + Gb / 2, @"D:\");

        Assert.NotNull(problem);
        Assert.Contains("The iOS SDK needs about 15 GB", problem);
        Assert.Contains("3.5 GB", problem);
        Assert.Contains(@"D:\", problem);
    }

    [Fact]
    public void The_needs_match_what_was_measured_with_room_to_spare()
    {
        // Measured: Swift toolchain 3.6 GB + pymobiledevice3 0.35 GB + xtool; the SDK 7.0 GB once installed.
        Assert.Equal(6 * Gb, InstallSpace.ToolchainBytes);
        Assert.Equal(15 * Gb, InstallSpace.SdkBytes);
    }

    [Theory]
    [InlineData(@"C:\Users\me\AppData\Local\Packages\Canonical\LocalState", @"C:\")]
    [InlineData(@"\\?\D:\WSL\Ubuntu", @"D:\")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_drive_comes_from_the_distros_folder(string? basePath, string? drive)
    {
        Assert.Equal(drive, InstallSpace.DriveOf(basePath));
    }
}

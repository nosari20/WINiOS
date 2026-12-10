using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class PathMapTests
{
    [Theory]
    [InlineData("/mnt/c/Projects/Hello/A.swift", @"C:\Projects\Hello\A.swift")]
    [InlineData("/mnt/d/x", @"D:\x")]
    [InlineData("/mnt/c", @"C:\")]
    [InlineData("/mnt/c/Projects/Hello/xtool/../Sources/A.swift", @"C:\Projects\Hello\Sources\A.swift")]
    [InlineData("/mnt/c/My Projects/Hello World/A.swift", @"C:\My Projects\Hello World\A.swift")]
    public void Drive_paths(string wsl, string windows)
    {
        Assert.Equal(windows, PathMap.ToWindows(wsl, null, "Ubuntu"));
    }

    [Fact]
    public void Linux_paths_go_through_the_distro_share()
    {
        Assert.Equal(@"\\wsl.localhost\Ubuntu\root\.swiftpm\x.swift", PathMap.ToWindows("/root/.swiftpm/x.swift", null, "Ubuntu"));
    }

    [Fact]
    public void Mnt_without_a_drive_letter_is_a_linux_path()
    {
        Assert.Equal(@"\\wsl.localhost\Ubuntu\mnt\wsl\x", PathMap.ToWindows("/mnt/wsl/x", null, "Ubuntu"));
    }

    // Build output, test output and debug info can name any path. Probing a share ("\\host\share")
    // sends the user's Windows credentials to that host, so only local paths and WSL's own share pass.
    [Theory]
    [InlineData(@"\\host\share\A.swift")]
    [InlineData(@"\\?\UNC\host\share\A.swift")]
    [InlineData(@"\\.\pipe\x")]
    [InlineData(@"\A.swift")]
    [InlineData("/../../host/share/A.swift")]
    public void Shares_and_device_paths_are_refused(string printed)
    {
        var result = PathMap.ToWindows(printed, @"C:\Projects\Hello", "Ubuntu");
        Assert.True(result == null || result.StartsWith(@"\\wsl.localhost\Ubuntu\", StringComparison.OrdinalIgnoreCase)
                    || (result.Length > 2 && result[1] == ':' && result[2] == '\\'), result);
        Assert.False(result?.StartsWith(@"\\host", StringComparison.OrdinalIgnoreCase) == true);
    }

    [Fact]
    public void A_distro_name_cant_point_elsewhere()
    {
        Assert.Null(PathMap.ToWindows("/root/x.swift", null, @"..\..\host\share"));
    }

    [Fact]
    public void Relative_paths_need_a_base()
    {
        Assert.Equal(@"C:\Projects\Hello\Sources\A.swift", PathMap.ToWindows("Sources/A.swift", @"C:\Projects\Hello", "Ubuntu"));
        Assert.Null(PathMap.ToWindows("Sources/A.swift", null, "Ubuntu"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_is_null(string path)
    {
        Assert.Null(PathMap.ToWindows(path, @"C:\x", "Ubuntu"));
    }

    [Fact]
    public void Windows_paths_stay()
    {
        Assert.Equal(@"C:\x\y.swift", PathMap.ToWindows(@"C:\x\y.swift", null, "Ubuntu"));
    }
}

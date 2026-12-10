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

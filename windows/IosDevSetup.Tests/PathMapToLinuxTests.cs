using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>Windows paths as WSL sees them (the reverse of PathMap.ToWindows).</summary>
public class PathMapToLinuxTests
{
    [Theory]
    [InlineData(@"C:\Projects\Hello", "/mnt/c/Projects/Hello")]
    [InlineData(@"D:\My Projects\Hello World\A.swift", "/mnt/d/My Projects/Hello World/A.swift")]
    [InlineData(@"C:\", "/mnt/c/")]
    [InlineData(@"c:\x\..\y", "/mnt/c/y")]
    public void Drive_paths_go_through_mnt(string windows, string linux)
    {
        Assert.Equal(linux, PathMap.ToLinux(windows, "Ubuntu"));
    }

    [Theory]
    [InlineData(@"\\wsl.localhost\Ubuntu\home\me\Hello", "/home/me/Hello")]
    [InlineData(@"\\wsl$\Ubuntu\home\me\Hello", "/home/me/Hello")]
    [InlineData(@"\\WSL.LOCALHOST\ubuntu\root\A.swift", "/root/A.swift")]
    [InlineData(@"\\wsl.localhost\Ubuntu\", "/")]
    [InlineData(@"\\wsl.localhost\Ubuntu", "/")]
    public void The_distros_own_share_is_its_linux_path(string windows, string linux)
    {
        Assert.Equal(linux, PathMap.ToLinux(windows, "Ubuntu"));
    }

    [Theory]
    [InlineData(@"\\wsl.localhost\Debian\home\me\Hello")]   // another distro: not reachable from Ubuntu this way
    [InlineData(@"\\server\share\Hello")]                    // a network share
    [InlineData(@"\\?\C:\x")]
    [InlineData("")]
    public void Other_places_have_no_linux_path(string windows)
    {
        Assert.Null(PathMap.ToLinux(windows, "Ubuntu"));
    }

    [Fact]
    public void Without_a_distro_only_drive_paths_map()
    {
        Assert.Equal("/mnt/c/x", PathMap.ToLinux(@"C:\x", ""));
        Assert.Null(PathMap.ToLinux(@"\\wsl.localhost\Ubuntu\x", ""));
    }

    [Theory]
    [InlineData(@"C:\Projects\Hello", false)]
    [InlineData(@"\\wsl.localhost\Ubuntu\home\me\Hello", true)]
    [InlineData(@"\\wsl$\Ubuntu\home\me", true)]
    [InlineData(@"\\server\share", false)]
    public void Tells_a_path_on_the_wsl_share(string windows, bool onShare)
    {
        Assert.Equal(onShare, PathMap.IsOnWslShare(windows));
    }
}

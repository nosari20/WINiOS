using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public sealed class LocalPathTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "LocalPathTests-" + Guid.NewGuid().ToString("N"));

    public LocalPathTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Theory]
    [InlineData(@"\\host\share\A.swift")]
    [InlineData(@"\\?\UNC\host\share\A.swift")]
    [InlineData(@"\\.\pipe\x")]
    [InlineData(@"\\wsl.localhost\..\host\x")]
    [InlineData("")]
    [InlineData(null)]
    public void Shares_and_device_paths_are_refused(string? path) => Assert.False(LocalPath.IsSafe(path));

    [Theory]
    [InlineData(@"\\wsl.localhost\Ubuntu\root\x.swift")]
    [InlineData(@"\\wsl$\Ubuntu\home\me\x.swift")]
    public void WSL_share_is_local(string path) => Assert.True(LocalPath.IsSafe(path));

    [Fact]
    public void Local_files_and_missing_ones_are_safe()
    {
        var file = Path.Combine(_dir, "A.swift");
        File.WriteAllText(file, "");
        Assert.True(LocalPath.IsSafe(file));
        Assert.True(LocalPath.IsSafe(Path.Combine(_dir, "Missing", "B.swift")));
    }

    [Fact]
    public void A_link_to_a_share_is_refused_without_following_it()
    {
        var link = Path.Combine(_dir, "Sources");
        if (!TryLink(() => Directory.CreateSymbolicLink(link, @"\\host.invalid\share"))) return;  // needs Developer Mode
        Assert.False(LocalPath.IsSafe(Path.Combine(link, "A.swift")));
        Assert.False(LocalPath.IsSafe(link));
    }

    [Fact]
    public void A_link_to_a_local_folder_is_followed_and_checked()
    {
        var real = Directory.CreateDirectory(Path.Combine(_dir, "Real")).FullName;
        File.WriteAllText(Path.Combine(real, "A.swift"), "");
        var link = Path.Combine(_dir, "Sources");
        if (!TryLink(() => Directory.CreateSymbolicLink(link, "Real"))) return;
        Assert.True(LocalPath.IsSafe(Path.Combine(link, "A.swift")));

        var inner = Path.Combine(real, "Shared");
        if (!TryLink(() => Directory.CreateSymbolicLink(inner, @"\\host.invalid\share"))) return;
        Assert.False(LocalPath.IsSafe(Path.Combine(link, "Shared", "B.swift")));
    }

    // Link targets as stored in the reparse point: only plain drive paths and real relative paths are
    // followed; NT paths that can reach the network (Mup, GLOBALROOT, UNC) or anything unclear are refused.
    [Theory]
    [InlineData(@"\??\UNC\host\share")]
    [InlineData(@"\??\GLOBALROOT\Device\Mup\host\share")]
    [InlineData(@"\Device\Mup\host\share")]
    [InlineData(@"\??\Volume{01234567-89ab-cdef-0123-456789abcdef}\x")]
    [InlineData(@"\\?\UNC\host\share")]
    [InlineData(@"\\?\GLOBALROOT\Device\Mup\host")]
    [InlineData(@"\\.\pipe\x")]
    [InlineData(@"\\host\share")]
    [InlineData(@"//host/share")]
    [InlineData(@"\x")]
    [InlineData(@"C:x")]
    [InlineData(@"x:stream")]
    [InlineData("")]
    // Windows doesn't drop trailing dots and spaces or resolve "." and ".." in NT paths as Path does:
    // the folder checked could differ from the one followed.
    [InlineData(@"\??\C:\Projects\Sources.\x")]
    [InlineData(@"\??\C:\Projects\Sources \x")]
    [InlineData(@"\??\C:\Projects\a\..\b")]
    [InlineData(@"\\?\C:\Projects\.\b")]
    [InlineData(@"C:\Projects\a\..\b")]
    [InlineData(@"Sources.\x")]
    [InlineData(@"Sources \x")]
    public void Link_targets_that_could_leave_the_computer_are_refused(string target) =>
        Assert.Null(LocalPath.ResolveLinkTarget(target, @"C:\Projects\Hello"));

    [Theory]
    [InlineData(@"\??\C:\Real", @"C:\Real")]
    [InlineData(@"\\?\D:\Real\x", @"D:\Real\x")]
    [InlineData(@"E:\Real", @"E:\Real")]
    [InlineData(@"..\Real", @"C:\Projects\Real")]
    [InlineData(@"Real\Sub", @"C:\Projects\Hello\Real\Sub")]
    public void Drive_and_relative_link_targets_are_followed(string target, string expected) =>
        Assert.Equal(expected, LocalPath.ResolveLinkTarget(target, @"C:\Projects\Hello"));

    private static bool TryLink(Action create)
    {
        try { create(); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}

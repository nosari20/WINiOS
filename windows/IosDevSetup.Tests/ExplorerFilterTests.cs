using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class ExplorerFilterTests
{
    [Theory]
    [InlineData(".build")]
    [InlineData(".swiftpm")]
    [InlineData(".git")]
    [InlineData(".bsp")]
    [InlineData(".DS_Store")]
    [InlineData("xtool")]
    [InlineData("DerivedData")]
    [InlineData("Packages")]
    public void Build_and_tool_folders_of_the_project_are_left_out(string name) =>
        Assert.True(ExplorerFilter.IsHidden(name, atRoot: true));

    [Theory]
    [InlineData("Packages")]
    [InlineData("xtool")]
    [InlineData("DerivedData")]
    [InlineData(".bsp")]
    public void Source_folders_with_those_names_deeper_down_are_shown(string name) =>
        Assert.False(ExplorerFilter.IsHidden(name, atRoot: false));

    [Theory]
    [InlineData(".build")]
    [InlineData(".swiftpm")]
    [InlineData(".git")]
    [InlineData(".DS_Store")]
    public void Build_output_of_a_nested_package_is_left_out(string name) =>
        Assert.True(ExplorerFilter.IsHidden(name, atRoot: false));

    [Theory]
    [InlineData("Sources/App.swift", false)]
    [InlineData("xtool/Demo.app/Info.plist", true)]
    [InlineData("Sources/Packages/Feed.swift", false)]
    [InlineData("Sources/xtool/Tool.swift", false)]
    [InlineData("LocalPackage/.build/debug.yaml", true)]
    public void Changes_under_a_left_out_folder_are_ignored(string relative, bool hidden) =>
        Assert.Equal(hidden, ExplorerFilter.IsHiddenPath(relative.Replace('/', Path.DirectorySeparatorChar)));
}

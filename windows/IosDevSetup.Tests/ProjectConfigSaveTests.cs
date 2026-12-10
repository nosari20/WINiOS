using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>The Project page saves over files read when it opened: a change made on disk since then
/// (in the Code view or another program) must not be lost.</summary>
public sealed class ProjectConfigSaveTests : IDisposable
{
    private const string Manifest = """
        // swift-tools-version: 6.0
        import PackageDescription

        let package = Package(
            name: "Demo",
            platforms: [
                .iOS(.v17),
            ],
            products: [
                .library(name: "Demo", targets: ["Demo"]),
            ],
            targets: [
                .target(name: "Demo"),
            ]
        )
        """;

    private readonly string _dir = Directory.CreateTempSubdirectory("project-config-").FullName;

    public ProjectConfigSaveTests()
    {
        Write("Package.swift", Manifest);
        Write("xtool.yml", "version: 1\nbundleID: com.example.demo\n");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Write(string name, string text) => File.WriteAllText(Path.Combine(_dir, name), text);
    private string Read(string name) => File.ReadAllText(Path.Combine(_dir, name));

    [Fact]
    public void Saves_over_files_unchanged_since_they_were_read()
    {
        var config = ProjectConfig.Load(_dir);
        config.Xtool.BundleId = "com.example.saved";

        Assert.Equal(["xtool.yml"], config.Save());
        Assert.Contains("bundleID: com.example.saved", Read("xtool.yml"));
    }

    [Fact]
    public void A_file_changed_on_disk_after_reading_is_not_overwritten()
    {
        var config = ProjectConfig.Load(_dir);
        const string outside = "version: 1\n# edited in the Code view\nbundleID: com.example.outside\n";
        Write("xtool.yml", outside);
        config.Xtool.BundleId = "com.example.page";

        var ex = Assert.Throws<ProjectFileChangedException>(() => config.Save());

        Assert.Equal(["xtool.yml"], ex.Files);
        Assert.Contains("xtool.yml changed on disk", ex.Message);
        Assert.Equal(outside, Read("xtool.yml"));
    }

    [Fact]
    public void Nothing_is_written_when_one_of_the_files_changed()
    {
        var config = ProjectConfig.Load(_dir);
        var outside = Manifest.Replace(".v17", ".v18");
        Write("Package.swift", outside);
        config.Xtool.BundleId = "com.example.page";
        config.NewIosTarget = "16.0";

        var ex = Assert.Throws<ProjectFileChangedException>(() => config.Save());

        Assert.Equal(["Package.swift"], ex.Files);
        Assert.Equal(outside, Read("Package.swift"));
        Assert.Contains("bundleID: com.example.demo", Read("xtool.yml"));
    }

    [Fact]
    public void Outside_changes_to_files_the_save_leaves_alone_are_kept()
    {
        var config = ProjectConfig.Load(_dir);
        var outside = Manifest.Replace(".v17", ".v18");
        Write("Package.swift", outside);
        config.Xtool.BundleId = "com.example.page";

        Assert.Equal(["xtool.yml"], config.Save());
        Assert.Equal(outside, Read("Package.swift"));
    }

    [Fact]
    public void A_file_created_on_disk_after_reading_is_not_overwritten()
    {
        var config = ProjectConfig.Load(_dir);
        InfoPlistKeys.SetDisplayName(config.EnsureInfo(), "From the page");   // no Info.plist yet: the save would create it
        const string outside = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<plist version=\"1.0\">\n<dict/>\n</plist>\n";
        Write(ProjectConfig.DefaultInfoFile, outside);

        var ex = Assert.Throws<ProjectFileChangedException>(() => config.Save());

        Assert.Equal([ProjectConfig.DefaultInfoFile], ex.Files);
        Assert.Equal(outside, Read(ProjectConfig.DefaultInfoFile));
    }
}

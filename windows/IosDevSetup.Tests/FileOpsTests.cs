using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>New file, new folder and rename in the explorer.</summary>
public sealed class FileOpsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "fileops-tests-" + Guid.NewGuid().ToString("N"));

    public FileOpsTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string[] Names() => Directory.GetFileSystemEntries(_dir).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray()!;

    [Theory]
    [InlineData("Model.swift")]
    [InlineData("Views")]
    [InlineData(".env")]
    [InlineData("My File.swift")]
    public void Ordinary_names_are_fine(string name)
    {
        Assert.Null(FileOps.NameProblem(name));
    }

    [Theory]
    [InlineData("", "Type a name.")]
    [InlineData("   ", "Type a name.")]
    [InlineData("a/b.swift", "can't contain")]
    [InlineData(@"a\b.swift", "can't contain")]
    [InlineData("what?.swift", "can't contain")]
    [InlineData(".", "isn't a name")]
    [InlineData("..", "isn't a name")]
    [InlineData("Model.", "can't end with a dot or a space")]
    [InlineData("Model ", "can't end with a dot or a space")]
    [InlineData("CON", "reserved by Windows")]
    [InlineData("nul.swift", "reserved by Windows")]
    [InlineData("COM1", "reserved by Windows")]
    public void Names_windows_refuses_are_explained(string name, string part)
    {
        Assert.Contains(part, FileOps.NameProblem(name));
    }

    [Fact]
    public void A_new_swift_file_starts_with_an_import()
    {
        var path = FileOps.CreateFile(_dir, "Model.swift");

        Assert.Equal(Path.Combine(_dir, "Model.swift"), path);
        Assert.Equal("import Foundation\n\n", File.ReadAllText(path));
    }

    [Fact]
    public void Other_new_files_are_empty()
    {
        Assert.Equal("", File.ReadAllText(FileOps.CreateFile(_dir, "notes.md")));
    }

    [Fact]
    public void A_new_file_never_replaces_one_that_exists()
    {
        File.WriteAllText(Path.Combine(_dir, "Model.swift"), "keep me");

        var ex = Assert.Throws<IOException>(() => FileOps.CreateFile(_dir, "model.swift"));
        Assert.Contains("already exists", ex.Message);
        Assert.Equal("keep me", File.ReadAllText(Path.Combine(_dir, "Model.swift")));
    }

    [Fact]
    public void A_new_folder_is_made_once()
    {
        Assert.True(Directory.Exists(FileOps.CreateFolder(_dir, "Views")));
        Assert.Throws<IOException>(() => FileOps.CreateFolder(_dir, "Views"));
    }

    [Fact]
    public void Files_and_folders_are_renamed()
    {
        var file = FileOps.CreateFile(_dir, "A.swift");
        var folder = FileOps.CreateFolder(_dir, "Old");

        Assert.Equal(Path.Combine(_dir, "B.swift"), FileOps.Rename(file, "B.swift"));
        Assert.Equal(Path.Combine(_dir, "New"), FileOps.Rename(folder, "New"));
        Assert.Equal(["B.swift", "New"], Names());
    }

    [Fact]
    public void Changing_only_the_case_renames_too()
    {
        var file = FileOps.CreateFile(_dir, "model.swift");
        var folder = FileOps.CreateFolder(_dir, "views");

        FileOps.Rename(file, "Model.swift");
        FileOps.Rename(folder, "Views");

        Assert.Equal(["Model.swift", "Views"], Names());
    }

    [Fact]
    public void Renaming_onto_another_item_is_refused()
    {
        var a = FileOps.CreateFile(_dir, "A.swift");
        File.WriteAllText(Path.Combine(_dir, "B.swift"), "keep me");

        Assert.Throws<IOException>(() => FileOps.Rename(a, "B.swift"));
        Assert.Equal("keep me", File.ReadAllText(Path.Combine(_dir, "B.swift")));
        Assert.True(File.Exists(a));
    }

    // A folder where case matters, as inside Ubuntu (\\wsl.localhost\...). False where Windows can't make one.
    private bool MakeCaseSensitive()
    {
        try
        {
            using var fsutil = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                "fsutil.exe", ["file", "setCaseSensitiveInfo", _dir, "enable"])
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
            fsutil.WaitForExit();
            return fsutil.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    [Fact]
    public void A_change_of_case_never_replaces_an_item_whose_name_differs_only_in_case()
    {
        if (!MakeCaseSensitive()) return;
        var lower = Path.Combine(_dir, "readme.md");
        File.WriteAllText(lower, "lower");
        File.WriteAllText(Path.Combine(_dir, "README.md"), "upper");

        var ex = Assert.Throws<IOException>(() => FileOps.Rename(lower, "README.md"));

        Assert.Contains("already exists", ex.Message);
        Assert.Equal(["README.md", "readme.md"], Names());
        Assert.Equal("lower", File.ReadAllText(lower));
        Assert.Equal("upper", File.ReadAllText(Path.Combine(_dir, "README.md")));
    }

    [Fact]
    public void A_change_of_case_renames_where_case_matters_too()
    {
        if (!MakeCaseSensitive()) return;
        FileOps.Rename(FileOps.CreateFolder(_dir, "models"), "Models");
        FileOps.Rename(FileOps.CreateFile(_dir, "a.swift"), "A.swift");

        Assert.Equal(["A.swift", "Models"], Names());
    }

    [Theory]
    [InlineData("sub/B.swift")]
    [InlineData("..")]
    [InlineData("CON")]
    public void A_rename_to_a_name_windows_refuses_does_nothing(string name)
    {
        var a = FileOps.CreateFile(_dir, "A.swift");

        Assert.Throws<IOException>(() => FileOps.Rename(a, name));
        Assert.Equal(["A.swift"], Names());
    }

    [Fact]
    public void Renaming_to_the_same_name_does_nothing()
    {
        var a = FileOps.CreateFile(_dir, "A.swift");
        Assert.Equal(a, FileOps.Rename(a, "A.swift"));
    }

    [Theory]
    [InlineData(@"C:\P\Sources\A.swift", @"C:\P\Sources\A.swift", true)]
    [InlineData(@"C:\P\Sources\A.swift", @"C:\P\Sources", true)]
    [InlineData(@"C:\P\sources\a.swift", @"C:\P\Sources\", true)]
    [InlineData(@"C:\P\SourcesX\A.swift", @"C:\P\Sources", false)]
    [InlineData(@"C:\P\Other.swift", @"C:\P\Sources", false)]
    public void Tells_whether_a_file_is_the_item_or_inside_it(string file, string item, bool inside)
    {
        Assert.Equal(inside, FileOps.IsSameOrInside(file, item));
    }
}

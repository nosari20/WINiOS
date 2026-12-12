using System.Text;
using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>init's copy of xtool's project into the user's folder, and putting the folder back when it fails.</summary>
public sealed class ProjectCopyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "projectcopy-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _from, _to;
    private readonly List<string> _log = [];

    public ProjectCopyTests()
    {
        _from = Directory.CreateDirectory(Path.Combine(_root, "new", "MyApp")).FullName;
        _to = Directory.CreateDirectory(Path.Combine(_root, "clone")).FullName;
        // xtool's project, as init copies it.
        Write(_from, ".gitignore", ".build/\nxtool/\n");
        Write(_from, "Package.swift", "// swift-tools-version: 6.0\n");
        Write(_from, "xtool.yml", "bundleID: com.example.myapp\n");
        Write(_from, @"Sources\MyApp\MyAppApp.swift", "import SwiftUI\n");
        Write(_from, @"Sources\MyApp\ContentView.swift", "import SwiftUI\n");
        // A fresh clone: README, a .gitignore and docs stay as they are.
        Write(_to, "README.md", "# My app\n");
        Write(_to, ".gitignore", "*.log\r\n");
        Write(_to, @"docs\notes.md", "notes\n");
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    private static void Write(string folder, string relative, string text)
    {
        var path = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private string[] Tree(string folder) =>
        [.. Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)
            .Select(e => Path.GetRelativePath(folder, e)).Order(StringComparer.OrdinalIgnoreCase)];

    [Fact]
    public void Copies_what_is_missing_and_keeps_what_is_there()
    {
        var copy = new ProjectCopy();
        copy.CopyInto(_from, _to, _log.Add);
        Assert.Equal([".gitignore", "docs", @"docs\notes.md", "Package.swift", "README.md", "Sources", @"Sources\MyApp",
            @"Sources\MyApp\ContentView.swift", @"Sources\MyApp\MyAppApp.swift", "xtool.yml"], Tree(_to));
        Assert.Equal("*.log\r\n.build/\r\nxtool/\r\n", File.ReadAllText(Path.Combine(_to, ".gitignore")));
        Assert.Equal("# My app\n", File.ReadAllText(Path.Combine(_to, "README.md")));
        Assert.Contains("Added xtool's missing lines to your .gitignore.", _log);
    }

    [Fact]
    public void Undo_removes_exactly_what_it_created_and_restores_the_gitignore()
    {
        var before = Tree(_to);
        var gitignore = File.ReadAllBytes(Path.Combine(_to, ".gitignore"));
        var copy = new ProjectCopy();
        copy.CopyInto(_from, _to, _log.Add);
        copy.MergeGitignore(Path.Combine(_to, ".gitignore"), "DerivedData/\n");
        Write(_to, @"Sources\MyApp\Mine.swift", "// someone else's, meanwhile\n");

        copy.Undo(_log.Add);

        // Sources\MyApp holds a file init didn't make: it stays, with its folders.
        Assert.Equal(before.Concat(["Sources", @"Sources\MyApp", @"Sources\MyApp\Mine.swift"]).Order(StringComparer.OrdinalIgnoreCase), Tree(_to));
        Assert.Equal(gitignore, File.ReadAllBytes(Path.Combine(_to, ".gitignore")));
    }

    [Fact]
    public void A_copy_that_fails_half_way_leaves_the_folder_as_it_was()
    {
        var before = Tree(_to);
        var gitignore = File.ReadAllBytes(Path.Combine(_to, ".gitignore"));
        var copy = new ProjectCopy();
        // A file that can't be read (another program has it open) after some were copied.
        using (new FileStream(Path.Combine(_from, @"Sources\MyApp\MyAppApp.swift"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => copy.CopyInto(_from, _to, _log.Add));
        Assert.Contains("Package.swift", Tree(_to));   // copied before the failure

        copy.Undo(_log.Add);

        Assert.Equal(before, Tree(_to));
        Assert.Equal(gitignore, File.ReadAllBytes(Path.Combine(_to, ".gitignore")));
        Assert.Equal("# My app\n", File.ReadAllText(Path.Combine(_to, "README.md")));
    }

    [Fact]
    public void Never_overwrites_a_file_that_appears_meanwhile()
    {
        var copy = new ProjectCopy(beforeCopy: target =>
        {
            // Someone writes the file between the check and the copy.
            if (Path.GetFileName(target) == "xtool.yml") File.WriteAllText(target, "theirs\n");
        });
        Assert.ThrowsAny<IOException>(() => copy.CopyInto(_from, _to, _log.Add));
        copy.Undo(_log.Add);
        Assert.Equal("theirs\n", File.ReadAllText(Path.Combine(_to, "xtool.yml")));
        Assert.DoesNotContain("Package.swift", Tree(_to));
    }

    [Fact]
    public void A_gitignore_it_made_is_removed_by_undo()
    {
        File.Delete(Path.Combine(_to, ".gitignore"));
        File.Delete(Path.Combine(_from, ".gitignore"));
        var copy = new ProjectCopy();
        copy.MergeGitignore(Path.Combine(_to, ".gitignore"), ".build/\n");
        Assert.True(File.Exists(Path.Combine(_to, ".gitignore")));
        copy.Undo(_log.Add);
        Assert.False(File.Exists(Path.Combine(_to, ".gitignore")));
    }

    [Fact]
    public void Undo_after_a_merge_into_a_gitignore_it_copied_deletes_it()
    {
        File.Delete(Path.Combine(_to, ".gitignore"));
        var copy = new ProjectCopy();
        copy.CopyInto(_from, _to, _log.Add);
        copy.MergeGitignore(Path.Combine(_to, ".gitignore"), "DerivedData/\n");
        Assert.Contains("DerivedData/", File.ReadAllText(Path.Combine(_to, ".gitignore"), Encoding.UTF8));
        copy.Undo(_log.Add);
        Assert.False(File.Exists(Path.Combine(_to, ".gitignore")));
    }

    // A cloned repository chooses its .gitignore: a link could lead outside the folder, or to a share where
    // Windows signs in with the user's credentials. init never reads or writes through one.
    [Theory]
    [InlineData(false, true, null)]
    [InlineData(true, true, "The folder's .gitignore is a link: init won't follow it.")]
    [InlineData(true, false, "The folder's .gitignore is a link: init won't follow it.")]
    [InlineData(false, false, "The folder's .gitignore isn't on this computer: init won't use it.")]
    public void Refuses_a_link_or_a_path_off_this_computer(bool isLink, bool isSafe, string? expected)
    {
        Assert.Equal(expected, ProjectCopy.Refusal(".gitignore", isLink, isSafe));
    }

    [Fact]
    public void A_plain_folder_has_no_problem()
    {
        Assert.Null(ProjectCopy.FolderProblem(_to));
    }

    private static bool TryLink(Action create)
    {
        try { create(); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }   // needs Developer Mode or admin
    }

    [Fact]
    public void A_gitignore_that_is_a_link_is_refused_and_left_alone()
    {
        var outside = Path.Combine(_root, "outside.txt");
        File.WriteAllText(outside, "secret\n");
        var gitignore = Path.Combine(_to, ".gitignore");
        File.Delete(gitignore);
        if (!TryLink(() => File.CreateSymbolicLink(gitignore, outside))) return;

        Assert.Equal("The folder's .gitignore is a link: init won't follow it.", ProjectCopy.FolderProblem(_to));
        var copy = new ProjectCopy();
        var refused = Assert.Throws<ProjectCopy.RefusedException>(() => copy.CopyInto(_from, _to, _log.Add));
        Assert.Contains("is a link", refused.Message);
        Assert.Throws<ProjectCopy.RefusedException>(() => copy.MergeGitignore(gitignore, ".build/\n"));
        copy.Undo(_log.Add);
        Assert.Equal("secret\n", File.ReadAllText(outside));
        Assert.True(File.GetAttributes(gitignore).HasFlag(FileAttributes.ReparsePoint));   // the link itself stays too
    }

    [Fact]
    public void A_dangling_link_where_a_file_goes_is_not_written_through()
    {
        var outside = Path.Combine(_root, "made-outside.swift");
        var target = Path.Combine(_to, "Package.swift");
        if (!TryLink(() => File.CreateSymbolicLink(target, outside))) return;

        var copy = new ProjectCopy();
        Assert.Throws<ProjectCopy.RefusedException>(() => copy.CopyInto(_from, _to, _log.Add));
        copy.Undo(_log.Add);
        Assert.False(File.Exists(outside));
    }
}

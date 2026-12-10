using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public sealed class EditorPolicyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "EditorPolicyTests-" + Guid.NewGuid().ToString("N"));
    private string Project => Path.Combine(_root, "App");

    public EditorPolicyTests() => Directory.CreateDirectory(Project);

    public void Dispose()
    {
        foreach (var f in Directory.GetFiles(_root, "*", SearchOption.AllDirectories)) System.IO.File.SetAttributes(f, FileAttributes.Normal);
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private string Make(string relative)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, "let x = 1\n");
        return path;
    }

    [Fact]
    public void Project_files_are_editable()
    {
        Assert.Equal(new OpenDecision(OpenMode.Editable, null), EditorPolicy.Decide(Make(@"App\Sources\A.swift"), Project));
    }

    [Fact]
    public void Build_output_is_read_only()
    {
        Assert.Equal(new OpenDecision(OpenMode.ReadOnly, "Build output: read-only."), EditorPolicy.Decide(Make(@"App\.build\x.swift"), Project));
        Assert.Equal(new OpenDecision(OpenMode.ReadOnly, "Build output: read-only."), EditorPolicy.Decide(Make(@"App\xtool\y.plist"), Project));
    }

    [Fact]
    public void Files_outside_the_project_are_read_only()
    {
        var outside = Make(@"Other\B.swift");
        Assert.Equal(new OpenDecision(OpenMode.ReadOnly, "Outside the project: read-only."), EditorPolicy.Decide(outside, Project));
        Assert.Equal(new OpenDecision(OpenMode.ReadOnly, "Outside the project: read-only."), EditorPolicy.Decide(outside, null));
    }

    [Fact]
    public void Read_only_files_stay_read_only()
    {
        var path = Make(@"App\Sources\Locked.swift");
        System.IO.File.SetAttributes(path, FileAttributes.ReadOnly);
        Assert.Equal(new OpenDecision(OpenMode.ReadOnly, "The file is read-only on disk."), EditorPolicy.Decide(path, Project));
    }

    [Fact]
    public void Unsafe_paths_are_refused()
    {
        Assert.Equal(OpenMode.Refused, EditorPolicy.Decide(@"\\host\share\a.swift", Project).Mode);
    }

    [Fact]
    public void Path_spellings_give_one_key()
    {
        Assert.Equal(EditorPolicy.Key("C:/P/a.swift"), EditorPolicy.Key(@"c:\p\.\A.swift"));
        Assert.NotEqual(EditorPolicy.Key(@"C:\P\a.swift"), EditorPolicy.Key(@"C:\P\b.swift"));
    }

    [Fact]
    public void Sibling_folder_with_a_common_prefix_is_outside()
    {
        Assert.Equal(OpenMode.ReadOnly, EditorPolicy.Decide(Make(@"AppTests\a.swift"), Project).Mode);
    }
}

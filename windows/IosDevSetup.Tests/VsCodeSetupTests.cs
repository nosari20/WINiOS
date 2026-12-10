using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>The VS Code files: tasks.json names this PC's copy of the app, so it follows the app and stays out of git.</summary>
public sealed class VsCodeSetupTests : IDisposable
{
    private readonly string _project = Path.Combine(Path.GetTempPath(), "vscode-setup-tests-" + Guid.NewGuid().ToString("N"));
    private const string Exe = @"C:\Tools\iOSDevSetup.exe";
    private const string LinuxExe = "/mnt/c/Tools/iOSDevSetup.exe";

    public VsCodeSetupTests() => Directory.CreateDirectory(_project);

    public void Dispose() => Directory.Delete(_project, recursive: true);

    private string TasksFile => Path.Combine(_project, ".vscode", "tasks.json");

    [Fact]
    public void The_tasks_name_the_exe_for_windows_and_for_wsl()
    {
        var text = VsCodeSetup.Tasks(Exe, LinuxExe);
        Assert.Contains(@"""C:\\Tools\\iOSDevSetup.exe""", text);
        Assert.Contains(@"""/mnt/c/Tools/iOSDevSetup.exe""", text);
    }

    [Theory]
    [InlineData(LinuxExe)]
    [InlineData(null)]
    public void The_tasks_are_json_vs_code_reads(string? linuxExe)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(VsCodeSetup.Tasks(Exe, linuxExe),
            new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip });
        var tasks = doc.RootElement.GetProperty("tasks").EnumerateArray().ToList();
        Assert.Equal(4, tasks.Count);
        Assert.All(tasks, t => Assert.Equal(Exe, t.GetProperty("command").GetString()));
        Assert.All(tasks, t => Assert.Equal(linuxExe, t.TryGetProperty("linux", out var l) ? l.GetProperty("command").GetString() : null));
    }

    [Fact]
    public void Without_a_wsl_path_the_tasks_have_no_linux_part()
    {
        Assert.DoesNotContain("\"linux\"", VsCodeSetup.Tasks(Exe, null));
    }

    [Fact]
    public void Tasks_written_for_a_copy_of_the_app_elsewhere_are_rewritten()
    {
        VsCodeSetup.Write(_project, @"D:\Old place\iOSDevSetup.exe", "/mnt/d/Old place/iOSDevSetup.exe", _ => { });

        Assert.True(VsCodeSetup.RefreshTasks(_project, Exe, LinuxExe));

        Assert.Equal(VsCodeSetup.Tasks(Exe, LinuxExe).ReplaceLineEndings("\n"), File.ReadAllText(TasksFile));
    }

    [Fact]
    public void Tasks_already_naming_this_copy_are_left_as_they_are()
    {
        VsCodeSetup.Write(_project, Exe, LinuxExe, _ => { });
        var written = File.GetLastWriteTimeUtc(TasksFile);
        File.SetLastWriteTimeUtc(TasksFile, written.AddMinutes(-5));

        Assert.False(VsCodeSetup.RefreshTasks(_project, Exe, LinuxExe));
        Assert.Equal(written.AddMinutes(-5), File.GetLastWriteTimeUtc(TasksFile));
    }

    [Fact]
    public void Tasks_the_user_changed_are_kept_while_they_name_this_copy()
    {
        VsCodeSetup.Write(_project, Exe, LinuxExe, _ => { });
        var changed = File.ReadAllText(TasksFile).Replace("\"tasks\": [", "\"tasks\": [\n    { \"label\": \"mine\", \"type\": \"shell\", \"command\": \"echo\" },");
        Assert.Contains("mine", changed);
        File.WriteAllText(TasksFile, changed);

        Assert.False(VsCodeSetup.RefreshTasks(_project, Exe, LinuxExe));
        Assert.Equal(changed, File.ReadAllText(TasksFile));
    }

    [Fact]
    public void Tasks_with_windows_line_endings_are_left_as_they_are()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(TasksFile)!);
        var crlf = VsCodeSetup.Tasks(Exe, LinuxExe).ReplaceLineEndings("\r\n");
        File.WriteAllText(TasksFile, crlf);

        Assert.False(VsCodeSetup.RefreshTasks(_project, Exe, LinuxExe));
        Assert.Equal(crlf, File.ReadAllText(TasksFile));
    }

    [Fact]
    public void Tasks_the_user_wrote_are_never_touched()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(TasksFile)!);
        File.WriteAllText(TasksFile, """{ "version": "2.0.0", "tasks": [] }""");

        Assert.False(VsCodeSetup.RefreshTasks(_project, Exe, LinuxExe));
        Assert.Equal("""{ "version": "2.0.0", "tasks": [] }""", File.ReadAllText(TasksFile));
    }

    [Fact]
    public void A_project_without_tasks_gets_none()
    {
        Assert.False(VsCodeSetup.RefreshTasks(_project, Exe, LinuxExe));
        Assert.False(File.Exists(TasksFile));
    }

    [Fact]
    public void Setting_up_vs_code_keeps_the_tasks_out_of_an_existing_gitignore_once()
    {
        var gitIgnore = Path.Combine(_project, ".gitignore");
        File.WriteAllText(gitIgnore, ".build/\n");

        VsCodeSetup.Write(_project, Exe, LinuxExe, _ => { });
        VsCodeSetup.Write(_project, Exe, LinuxExe, _ => { });

        var lines = File.ReadAllLines(gitIgnore);
        Assert.Equal(".build/", lines[0]);
        Assert.Single(lines, l => l == ".vscode/tasks.json");
    }

    [Fact]
    public void Setting_up_vs_code_creates_no_gitignore()
    {
        VsCodeSetup.Write(_project, Exe, LinuxExe, _ => { });
        Assert.False(File.Exists(Path.Combine(_project, ".gitignore")));
    }

    [Fact]
    public void New_projects_keep_the_tasks_out_of_git()
    {
        Assert.Contains(".vscode/tasks.json", ProjectTemplates.GitIgnore.Split('\n').Select(l => l.Trim()));
    }
}

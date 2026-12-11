using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>The checks and steps of New project, in a new folder (new) or in the folder itself (init).</summary>
public class ProjectInitTests
{
    [Theory]
    [InlineData("MyApp", true)]
    [InlineData("My_App2", true)]
    [InlineData("a", true)]
    [InlineData("", false)]
    [InlineData("2Go", false)]
    [InlineData("_App", false)]
    [InlineData("My-App", false)]
    [InlineData("My App", false)]
    [InlineData("Café", false)]
    public void Names_follow_xtool_rules(string name, bool ok) =>
        Assert.Equal(ok, ProjectInit.NameError(name) == null);

    [Fact]
    public void Names_are_at_most_60_characters()
    {
        Assert.Null(ProjectInit.NameError("A" + new string('b', 59)));
        Assert.NotNull(ProjectInit.NameError("A" + new string('b', 60)));
    }

    [Theory]
    [InlineData("com.yourname.myapp", true)]
    [InlineData("com.your-name.my-app2", true)]
    [InlineData("myapp", false)]
    [InlineData("com..myapp", false)]
    [InlineData("com.you.my app", false)]
    [InlineData("com.you.my_app", false)]
    [InlineData("", false)]
    public void Bundle_ids_look_like_reverse_domains(string id, bool ok) =>
        Assert.Equal(ok, ProjectInit.BundleIdError(id) == null);

    [Theory]
    [InlineData("com.example.myapp")]
    [InlineData("COM.Example.MyApp")]
    public void Bundle_id_com_example_is_refused(string id) =>
        Assert.Equal("Use your own bundle ID: com.example is taken by everyone.", ProjectInit.BundleIdError(id));

    [Theory]
    [InlineData("my-app 2", "myapp2")]
    [InlineData("2go", "go")]
    [InlineData("_x_y", "x_y")]
    [InlineData("MyApp", "MyApp")]
    [InlineData("---", null)]
    [InlineData("123", null)]
    [InlineData("", null)]
    public void Name_from_folder_drops_invalid_characters(string folder, string? expected) =>
        Assert.Equal(expected, ProjectInit.NameFromFolder(folder));

    [Fact]
    public void Name_from_folder_is_at_most_60_characters()
    {
        var name = ProjectInit.NameFromFolder(new string('a', 80));
        Assert.Equal(60, name!.Length);
        Assert.Null(ProjectInit.NameError(name));
    }

    [Fact]
    public void Fresh_clone_entries_dont_block() =>
        Assert.Empty(ProjectInit.BlockingEntries([".git", "README.md", "LICENSE", "docs", ".gitignore", ".gitattributes",
            ".github", ".vscode", "readme", "License.txt", "LICENSE-MIT"]));

    [Fact]
    public void Other_entries_block() =>
        Assert.Equal(["Sources", "Package.swift", "notes.txt"],
            ProjectInit.BlockingEntries(["README.md", "Sources", "Package.swift", ".git", "notes.txt"]));

    [Fact]
    public void Project_files_always_block() =>
        Assert.Equal(["xtool.yml", "package.swift"], ProjectInit.BlockingEntries(["xtool.yml", "package.swift"]));

    private const string Template = "# Build output\n.build/\n.swiftpm/\nxtool/\n";

    [Fact]
    public void Gitignore_merge_appends_only_missing_lines() =>
        Assert.Equal(".build/\nnode_modules/\n# Build output\n.swiftpm/\nxtool/\n",
            ProjectInit.MergeGitignore(".build/\nnode_modules/\n", Template));

    [Fact]
    public void Gitignore_merge_keeps_windows_line_endings() =>
        Assert.Equal(".build/\r\nnode_modules/\r\n# Build output\r\n.swiftpm/\r\nxtool/\r\n",
            ProjectInit.MergeGitignore(".build/\r\nnode_modules/\r\n", Template));

    [Fact]
    public void Gitignore_merge_ends_an_unfinished_last_line() =>
        Assert.Equal("node_modules/\n# Build output\n.build/\n.swiftpm/\nxtool/\n",
            ProjectInit.MergeGitignore("node_modules/", Template));

    [Fact]
    public void Gitignore_merge_with_nothing_missing_keeps_the_file() =>
        Assert.Equal("xtool/\r\n# Build output\r\n.swiftpm/\r\n.build/", ProjectInit.MergeGitignore("xtool/\r\n# Build output\r\n.swiftpm/\r\n.build/", Template));

    [Fact]
    public void Gitignore_merge_with_no_file_is_the_template()
    {
        Assert.Equal(Template, ProjectInit.MergeGitignore(null, Template));
        Assert.Equal(Template, ProjectInit.MergeGitignore("", Template));
    }

    private static AgentRequest Request(string command, params string[] args) => AgentRequest.Parse(command, args).Request!;

    [Fact]
    public void New_and_init_parse_their_options()
    {
        var created = Request("new", "MyApp", "--bundle-id", "com.yourname.myapp", "--in", @"C:\src", "--template", "tests", "--git");
        Assert.Equal(["MyApp"], created.Positional);
        Assert.Equal("com.yourname.myapp", created.Value("--bundle-id"));
        Assert.Equal(@"C:\src", created.Value("--in"));
        Assert.Equal("tests", created.Value("--template"));
        Assert.True(created.Has("--git"));

        var init = Request("init", "--bundle-id", "com.yourname.myapp", "--name", "MyApp");
        Assert.Equal("MyApp", init.Value("--name"));
        Assert.NotNull(AgentRequest.Parse("init", ["MyApp"]).Error);
        Assert.NotNull(AgentRequest.Parse("new", []).Error);
    }

    [Fact]
    public void New_and_init_are_one_at_a_time_and_open_no_project_first()
    {
        foreach (var name in new[] { "new", "init" })
        {
            Assert.True(CommandSpecs.All[name].OneAtATime);
            Assert.False(CommandSpecs.All[name].OpensProject);
        }
    }

    [Fact]
    public void A_good_request_has_no_error()
    {
        Assert.Null(ProjectInit.RequestError(Request("new", "MyApp", "--bundle-id", "com.yourname.myapp")));
        Assert.Null(ProjectInit.RequestError(Request("init", "--bundle-id", "com.yourname.myapp", "--template", "app")));
    }

    [Fact]
    public void The_bundle_id_is_required()
    {
        Assert.Equal("Give --bundle-id com.<you>.<name>: ask the user for their own prefix (com.<you>).",
            ProjectInit.RequestError(Request("new", "MyApp")));
        Assert.NotNull(ProjectInit.RequestError(Request("init")));
    }

    [Fact]
    public void Bad_values_are_refused()
    {
        Assert.Contains("com.example", ProjectInit.RequestError(Request("new", "MyApp", "--bundle-id", "com.example.myapp")));
        Assert.NotNull(ProjectInit.RequestError(Request("new", "My-App", "--bundle-id", "com.yourname.myapp")));
        Assert.NotNull(ProjectInit.RequestError(Request("init", "--name", "2Go", "--bundle-id", "com.yourname.myapp")));
        Assert.Equal("Unknown value for --template: swiftui (app or tests).",
            ProjectInit.RequestError(Request("new", "MyApp", "--bundle-id", "com.yourname.myapp", "--template", "swiftui")));
    }

    // The window checks what comes over the pipe again: a hand-made request may hold anything.
    [Fact]
    public void A_hand_made_request_without_its_name_is_refused()
    {
        var empty = new Dictionary<string, IReadOnlyList<string>> { ["--bundle-id"] = ["com.yourname.myapp"] };
        Assert.NotNull(ProjectInit.RequestError(new AgentRequest("new", null, false, true, [], empty)));
        Assert.NotNull(ProjectInit.RequestError(new AgentRequest("new", null, false, true, ["A", "B"], empty)));
    }

    [Fact]
    public void Environment_needs_wsl_its_distro_and_xtool()
    {
        Assert.Null(ProjectInit.EnvironmentProblem(true, true, "Ubuntu", "1.24.0"));
        Assert.Contains("WSL", ProjectInit.EnvironmentProblem(false, false, "Ubuntu", null));
        Assert.Contains("Ubuntu", ProjectInit.EnvironmentProblem(true, false, "Ubuntu", null));
        Assert.Contains("xtool", ProjectInit.EnvironmentProblem(true, true, "Ubuntu", null));
    }

    // The pipe refuses before it opens a project: a create in progress counts like a build.
    [Fact]
    public void One_at_a_time_commands_are_busy_during_a_build_or_a_create()
    {
        var build = CommandSpecs.All["build"];
        Assert.Null(CommandSpecs.BusyWith(build, runningCommand: null, creating: false));
        Assert.Equal("Build", CommandSpecs.BusyWith(build, runningCommand: "Build", creating: false));
        Assert.Equal("creating a project", CommandSpecs.BusyWith(build, runningCommand: null, creating: true));
        Assert.Equal("creating a project", CommandSpecs.BusyWith(CommandSpecs.All["new"], runningCommand: null, creating: true));
        Assert.Null(CommandSpecs.BusyWith(CommandSpecs.All["stop"], runningCommand: "Build", creating: true));
    }
}

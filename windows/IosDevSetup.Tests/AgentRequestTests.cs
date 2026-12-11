using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>How a command's arguments become the request sent to the window.</summary>
public class AgentRequestTests
{
    private const string Project = @"C:\src\MyApp";

    [Fact]
    public void Existing_commands_parse_as_before()
    {
        var (request, error) = AgentRequest.Parse("build", ["--project", Project, "--paths", "wsl", "--no-wait"]);
        Assert.Null(error);
        Assert.NotNull(request);
        Assert.Equal("build", request.Command);
        Assert.Equal(Project, request.Project);
        Assert.True(request.WslPaths);
        Assert.False(request.Wait);
        Assert.Empty(request.Positional);
        Assert.Empty(request.Options);
    }

    [Fact]
    public void Options_default_to_the_current_folder_windows_paths_and_waiting()
    {
        var (request, error) = AgentRequest.Parse("build", []);
        Assert.Null(error);
        Assert.Null(request!.Project);
        Assert.False(request.WslPaths);
        Assert.True(request.Wait);
    }

    [Fact]
    public void Paths_windows_is_accepted() =>
        Assert.False(AgentRequest.Parse("build", ["--paths", "windows"]).Request!.WslPaths);

    [Fact]
    public void Every_existing_command_takes_the_common_options()
    {
        foreach (var spec in CommandSpecs.Ordered)
            Assert.Null(AgentRequest.Parse(spec.Name,
                [.. Enumerable.Repeat("MyApp", spec.MinPositional), "--project", Project, "--paths", "wsl", "--no-wait"]).Error);
    }

    [Fact]
    public void Repeated_options_keep_their_order()
    {
        var spec = new CommandSpec("probe", 0, 0, new Dictionary<string, OptionKind> { ["--arg"] = OptionKind.Repeated }, OneAtATime: true);
        var (request, error) = AgentRequest.Parse(spec, ["--arg", "a", "--arg", "b c"]);
        Assert.Null(error);
        Assert.Equal(["a", "b c"], request!.Options["--arg"]);
    }

    [Fact]
    public void A_value_option_given_twice_keeps_the_last()
    {
        var spec = new CommandSpec("probe", 0, 0, new Dictionary<string, OptionKind> { ["--out"] = OptionKind.Value }, OneAtATime: true);
        Assert.Equal(["b"], AgentRequest.Parse(spec, ["--out", "a", "--out", "b"]).Request!.Options["--out"]);
    }

    [Fact]
    public void A_flag_is_recorded_without_a_value()
    {
        var spec = new CommandSpec("probe", 0, 0, new Dictionary<string, OptionKind> { ["--console"] = OptionKind.Flag }, OneAtATime: true);
        var request = AgentRequest.Parse(spec, ["--console"]).Request!;
        Assert.True(request.Has("--console"));
        Assert.Empty(request.Options["--console"]);
    }

    [Theory]
    [InlineData("--project")]
    [InlineData("--paths")]
    public void A_value_option_without_value_is_an_error(string option)
    {
        var (request, error) = AgentRequest.Parse("build", [option]);
        Assert.Null(request);
        Assert.Contains(option, error);
    }

    // "WSL" or "linux" used to give Windows paths without a word.
    [Theory]
    [InlineData("WSL")]
    [InlineData("linux")]
    public void Paths_takes_windows_or_wsl_only(string value)
    {
        var (request, error) = AgentRequest.Parse("build", ["--paths", value]);
        Assert.Null(request);
        Assert.Contains(value, error);
    }

    [Theory]
    [InlineData("--verbose")]
    [InlineData("-v")]
    public void Unknown_option_names_the_option(string option)
    {
        var (request, error) = AgentRequest.Parse("build", [option]);
        Assert.Null(request);
        Assert.Contains(option, error);
    }

    [Fact]
    public void An_argument_where_none_is_taken_is_an_error()
    {
        var (request, error) = AgentRequest.Parse("build", ["extra"]);
        Assert.Null(request);
        Assert.Contains("extra", error);
    }

    [Fact]
    public void Positional_count_is_checked()
    {
        var tap = new CommandSpec("tap", 2, 2, new Dictionary<string, OptionKind>(), OneAtATime: false);
        var (request, error) = AgentRequest.Parse(tap, ["1"]);
        Assert.Null(request);
        Assert.Contains("tap", error);

        (request, error) = AgentRequest.Parse(tap, ["1", "2", "3"]);
        Assert.Null(request);
        Assert.Contains("tap", error);

        (request, error) = AgentRequest.Parse(tap, ["1", "--no-wait", "2"]);
        Assert.Null(error);
        Assert.Equal(["1", "2"], request!.Positional);
    }

    [Fact]
    public void After_a_double_dash_everything_is_positional()
    {
        var type = new CommandSpec("type", 1, 1, new Dictionary<string, OptionKind>(), OneAtATime: false);
        var (request, error) = AgentRequest.Parse(type, ["--", "--no-wait"]);
        Assert.Null(error);
        Assert.Equal(["--no-wait"], request!.Positional);
        Assert.True(request.Wait);
    }

    [Fact]
    public void An_unknown_command_is_an_error()
    {
        var (request, error) = AgentRequest.Parse("Build", []);
        Assert.Null(request);
        Assert.Contains("Build", error);
    }

    [Fact]
    public void Json_round_trips()
    {
        var request = new AgentRequest("run", @"C:\src\My App", WslPaths: true, Wait: false, ["1", "two\tthree"],
            new Dictionary<string, IReadOnlyList<string>> { ["--arg"] = ["a", "b \"c\""], ["--console"] = [] });
        var back = AgentRequest.FromJson(request.ToJson());
        Assert.NotNull(back);
        Assert.Equal(request.Command, back.Command);
        Assert.Equal(request.Project, back.Project);
        Assert.Equal(request.WslPaths, back.WslPaths);
        Assert.Equal(request.Wait, back.Wait);
        Assert.Equal(request.Positional, back.Positional);
        Assert.Equal(request.Options.Keys, back.Options.Keys);
        foreach (var (key, values) in request.Options) Assert.Equal(values, back.Options[key]);
        // One pipe line: no raw newline or tab in the JSON.
        Assert.DoesNotContain('\n', request.ToJson());
        Assert.DoesNotContain('\t', request.ToJson());
    }

    [Fact]
    public void Json_without_a_project_round_trips() =>
        Assert.Null(AgentRequest.FromJson(new AgentRequest("stop", null, false, true, [], new Dictionary<string, IReadOnlyList<string>>()).ToJson())!.Project);

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("{\"project\":\"C:\\\\src\"}")]
    [InlineData("{\"command\":3}")]
    public void Bad_json_is_no_request(string json) => Assert.Null(AgentRequest.FromJson(json));

    [Fact]
    public void The_commands_are_the_specs_in_order() =>
        Assert.Equal(["build", "run", "launch", "test", "stop", "ipa", "clean", "screenshot", "tap", "swipe", "type", "press", "log", "crashes", "new", "init"], CommandChannel.Commands);

    [Fact]
    public void Screenshot_is_never_busy_and_never_opens_a_project()
    {
        Assert.False(CommandSpecs.All["screenshot"].OneAtATime);
        Assert.False(CommandSpecs.All["screenshot"].OpensProject);
        Assert.Null(CommandSpecs.BusyWith(CommandSpecs.All["screenshot"], "Build", creating: true));
        var (request, error) = AgentRequest.Parse("screenshot", ["--out", "shot.png"]);
        Assert.Null(error);
        Assert.Equal("shot.png", request!.Value("--out"));
        Assert.NotNull(AgentRequest.Parse("screenshot", ["extra"]).Error);
    }

    [Fact]
    public void Stop_is_never_busy_and_never_opens_a_project()
    {
        Assert.False(CommandSpecs.All["stop"].OneAtATime);
        Assert.False(CommandSpecs.All["stop"].OpensProject);
        foreach (var command in new[] { "build", "run", "test", "ipa", "clean" })
            Assert.True(CommandSpecs.All[command] is { OneAtATime: true, OpensProject: true }, command);
    }

    [Theory]
    [InlineData("30s", 30_000)]
    [InlineData("2m", 120_000)]
    [InlineData("1500ms", 1_500)]
    [InlineData("60m", 3_600_000)]
    [InlineData("0s", null)]
    [InlineData("5", null)]
    [InlineData("-1s", null)]
    [InlineData("2h", null)]
    [InlineData("61m", null)]
    [InlineData("3601s", null)]
    [InlineData("1.5s", null)]
    [InlineData("", null)]
    [InlineData("s", null)]
    [InlineData("99999999999999999999s", null)]
    public void Durations_parse(string text, int? milliseconds) =>
        Assert.Equal(milliseconds is { } ms ? TimeSpan.FromMilliseconds(ms) : null, Durations.Parse(text));
}

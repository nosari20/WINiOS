using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>The options launch-app.sh gets: the saved Run options, or the command line's one-shot ones.</summary>
public class LaunchOptionsTests
{
    private const string Plist = "<plist version=\"1.0\"><dict><key>mode</key><string>demo</string></dict></plist>";

    // The string Actions.LaunchOptions built before the builder moved here, for the same prefs.
    [Fact]
    public void Saved_options_build_todays_string()
    {
        var environment = "API=https://example.com/v1?a=b\r\n# OFF=1\n\n  GREETING=hello world  \nNOEQUALS\n";
        var managed = "-com.apple.configuration.managed '<plist version=\"1.0\"><dict/></plist>'";
        var typed = "  -demo 'two words'  ";
        Assert.Equal(
            "--env 'API=https://example.com/v1?a=b' --env 'GREETING=hello world' " +
            "-com.apple.configuration.managed '<plist version=\"1.0\"><dict/></plist>' -demo 'two words'",
            LaunchOptions.FromSaved(environment, managed, typed));
    }

    [Fact]
    public void Saved_options_can_be_empty()
    {
        Assert.Equal("", LaunchOptions.FromSaved("", null, ""));
        Assert.Equal("-x", LaunchOptions.FromSaved("# A=1", null, " -x "));
    }

    [Fact]
    public void One_shot_values_are_quoted_once()
    {
        var launch = new OneShotLaunch(["-demo mode", "it's"], ["GREETING=a b=c", "Q=\"x\""], null);
        Assert.Equal(
            "--env 'GREETING=a b=c' --env 'Q=\"x\"' '-demo mode' 'it'\\''s'",
            LaunchOptions.FromOneShot(launch));
    }

    [Fact]
    public void Env_without_equals_is_an_error()
    {
        Assert.NotNull(LaunchOptions.EnvError("GREETING"));
        Assert.Throws<FormatException>(() => LaunchOptions.FromOneShot(new OneShotLaunch([], ["GREETING"], null)));
    }

    [Theory]
    [InlineData("1A=x")]
    [InlineData("A B=x")]
    [InlineData("=x")]
    [InlineData("A-B=x")]
    public void Env_key_must_be_an_identifier(string value) => Assert.NotNull(LaunchOptions.EnvError(value));

    [Theory]
    [InlineData("A=")]
    [InlineData("_a1=x=y")]
    [InlineData("PATH_2=a b")]
    public void Env_values_with_an_identifier_key_are_fine(string value) => Assert.Null(LaunchOptions.EnvError(value));

    [Fact]
    public void Managed_config_from_xml()
    {
        Assert.Equal(
            "-com.apple.configuration.managed '" + Plist + "'",
            LaunchOptions.FromOneShot(new OneShotLaunch([], [], "<?xml version=\"1.0\"?>\n" + Plist + "\n")));
        Assert.Equal(
            "--env 'A=1' -com.apple.configuration.managed '" + Plist + "' '-x'",
            LaunchOptions.FromOneShot(new OneShotLaunch(["-x"], ["A=1"], Plist)));
    }

    [Fact]
    public void Empty_one_shot_is_empty()
    {
        Assert.True(new OneShotLaunch([], [], null).IsEmpty);
        Assert.False(new OneShotLaunch(["-x"], [], null).IsEmpty);
        Assert.False(new OneShotLaunch([], ["A=1"], null).IsEmpty);
        Assert.False(new OneShotLaunch([], [], Plist).IsEmpty);
    }

    [Theory]
    [InlineData("run")]
    [InlineData("launch")]
    public void Run_and_launch_take_the_launch_options(string command)
    {
        var (request, error) = AgentRequest.Parse(command,
            ["--arg", "-a", "--env", "A=1", "--arg", "-b", "--env", "B=2", "--managed-config", "config.plist"]);
        Assert.Null(error);
        Assert.Equal(["-a", "-b"], request!.Options[LaunchOptions.ArgOption]);
        Assert.Equal(["A=1", "B=2"], request.Options[LaunchOptions.EnvOption]);
        Assert.Equal("config.plist", request.Value(LaunchOptions.ManagedConfigOption));
    }

    [Fact]
    public void Launch_is_one_at_a_time_and_opens_its_project() =>
        Assert.True(CommandSpecs.All["launch"] is { OneAtATime: true, OpensProject: true, MaxPositional: 0 });

    [Fact]
    public void Request_error_names_a_bad_env()
    {
        var request = AgentRequest.Parse("run", ["--env", "A=1", "--env", "1B=2"]).Request!;
        Assert.Contains("1B=2", LaunchOptions.RequestError(request));
        Assert.Null(LaunchOptions.RequestError(AgentRequest.Parse("run", ["--env", "A=1"]).Request!));
    }

    [Fact]
    public void Request_without_launch_options_uses_the_saved_ones()
    {
        var (options, error) = LaunchOptions.FromRequest(AgentRequest.Parse("launch", []).Request!, @"C:\src\MyApp");
        Assert.Null(error);
        Assert.Null(options);
    }

    [Fact]
    public void Request_reads_the_managed_config_file()
    {
        var dir = Directory.CreateTempSubdirectory("launch-options-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "config.plist"), Plist);
            File.WriteAllText(Path.Combine(dir.FullName, "array.plist"), "<plist version=\"1.0\"><array/></plist>");
            var (options, error) = LaunchOptions.FromRequest(
                AgentRequest.Parse("run", ["--managed-config", "config.plist", "--arg", "-x"]).Request!, dir.FullName);
            Assert.Null(error);
            Assert.Equal("-com.apple.configuration.managed '" + Plist + "' '-x'", options);

            var missing = Path.Combine(dir.FullName, "missing.plist");
            (options, error) = LaunchOptions.FromRequest(AgentRequest.Parse("run", ["--managed-config", missing]).Request!, dir.FullName);
            Assert.Null(options);
            Assert.Contains(missing, error);
            Assert.Contains("doesn't exist", error);

            (options, error) = LaunchOptions.FromRequest(AgentRequest.Parse("run", ["--managed-config", "array.plist"]).Request!, dir.FullName);
            Assert.Null(options);
            Assert.Contains(Path.Combine(dir.FullName, "array.plist"), error);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Request_with_a_bad_env_is_an_error()
    {
        var (options, error) = LaunchOptions.FromRequest(AgentRequest.Parse("run", ["--env", "NOVALUE"]).Request!, @"C:\src\MyApp");
        Assert.Null(options);
        Assert.Contains("NOVALUE", error);
    }
}

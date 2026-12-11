using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>tap, swipe, type and press: their arguments and result lines.</summary>
public class TouchFormatTests
{
    private static AgentRequest Request(string command, params string[] args)
    {
        var (request, error) = AgentRequest.Parse(command, args);
        Assert.Null(error);
        return request!;
    }

    [Theory]
    [InlineData("tap", 2)]
    [InlineData("swipe", 4)]
    [InlineData("type", 1)]
    [InlineData("press", 1)]
    public void Touch_commands_are_never_busy_and_never_open_a_project(string command, int positional)
    {
        var spec = CommandSpecs.All[command];
        Assert.False(spec.OneAtATime);
        Assert.False(spec.OpensProject);
        Assert.Equal(positional, spec.MinPositional);
        Assert.Equal(positional, spec.MaxPositional);
        Assert.Null(CommandSpecs.BusyWith(spec, "Build", creating: true));
    }

    [Fact]
    public void Good_requests_pass()
    {
        Assert.Null(TouchFormat.RequestError(Request("tap", "120", "640")));
        Assert.Null(TouchFormat.RequestError(Request("tap", "-1", "0")));   // the window refuses it: outside the screenshot
        Assert.Null(TouchFormat.RequestError(Request("swipe", "1180", "400", "1180", "1200")));
        Assert.Null(TouchFormat.RequestError(Request("swipe", "1", "2", "3", "4", "--ms", "50")));
        Assert.Null(TouchFormat.RequestError(Request("swipe", "1", "2", "3", "4", "--ms", "5000")));
        Assert.Null(TouchFormat.RequestError(Request("type", "notes")));
        Assert.Null(TouchFormat.RequestError(Request("type", "--", "--literal")));
        Assert.Null(TouchFormat.RequestError(Request("press", "home")));
        Assert.Null(TouchFormat.RequestError(Request("press", "right")));
    }

    [Theory]
    [InlineData("tap", "1.5", "2")]
    [InlineData("tap", "x", "2")]
    [InlineData("tap", "1", "")]
    [InlineData("swipe", "1", "2", "3", "four")]
    [InlineData("swipe", "1", "2", "3", "4", "--ms", "49")]
    [InlineData("swipe", "1", "2", "3", "4", "--ms", "5001")]
    [InlineData("swipe", "1", "2", "3", "4", "--ms", "300ms")]
    [InlineData("type", "")]
    [InlineData("type", "café")]
    public void Bad_requests_are_refused(string command, params string[] args) =>
        Assert.NotNull(TouchFormat.RequestError(Request(command, args)));

    [Fact]
    public void An_unknown_key_lists_the_names()
    {
        var error = TouchFormat.RequestError(Request("press", "power"));
        Assert.NotNull(error);
        Assert.Contains("power", error);
        foreach (var name in new[] { "home", "lock", "return", "delete", "tab", "escape", "up", "down", "left", "right" })
            Assert.Contains(name, error);
    }

    [Fact]
    public void Ms_is_for_swipe_only() => Assert.NotNull(AgentRequest.Parse("tap", ["1", "2", "--ms", "100"]).Error);

    [Fact]
    public void Swipe_lasts_300_ms_unless_told()
    {
        Assert.Equal(300, TouchFormat.SwipeMs(Request("swipe", "1", "2", "3", "4")));
        Assert.Equal(800, TouchFormat.SwipeMs(Request("swipe", "1", "2", "3", "4", "--ms", "800")));
    }

    [Fact]
    public void Request_bodies_are_the_pages()
    {
        Assert.Equal("""{"type":"contact","x":28442,"y":32833}""", TouchFormat.TouchBody("contact", 28442, 32833));
        Assert.Equal("""{"usages":[225,4]}""", TouchFormat.KeyBody([0xE1, 0x04]));
        Assert.Equal("""{"usages":[]}""", TouchFormat.KeyBody([]));
        Assert.Equal("""{"name":"home","state":"press"}""", TouchFormat.ButtonBody("home"));
    }

    [Fact]
    public void A_refused_request_says_what_the_server_answered()
    {
        Assert.Equal("/key answered 500: no device.", TouchFormat.Answered("/key", 500, "  no device\n"));
        Assert.Equal("/key answered 500.", TouchFormat.Answered("/key", 500, " "));
        var long_ = TouchFormat.Answered("/touch", 400, new string('x', 500));
        Assert.True(long_.Length < 240, long_);
        Assert.EndsWith("xxx...", long_);
    }

    [Fact]
    public void Result_lines()
    {
        Assert.Equal("Tapped 120,640.", TouchFormat.Tapped(120, 640));
        Assert.Equal("Swiped 1180,400 to 1180,1200.", TouchFormat.Swiped(1180, 400, 1180, 1200));
        Assert.Equal("Typed 12 characters.", TouchFormat.Typed(12));
        Assert.Equal("Typed 1 character.", TouchFormat.Typed(1));
        Assert.Equal("Pressed home.", TouchFormat.Pressed("home"));
    }
}

using Xunit;
using IosDevSetup.Services;

namespace IosDevSetup.Tests;

public class TerminalKeysTests
{
    private static bool Stays(string key) => KeyChord.StaysWithAppInTerminal(KeyChord.Parse(key)!.Value);

    [Theory]
    [InlineData("F5")] [InlineData("Shift+F5")] [InlineData("Ctrl+F5")]
    [InlineData("Ctrl+Shift+B")] [InlineData("Ctrl+Shift+P")] [InlineData("Alt+Shift+O")]
    [InlineData("Ctrl+Tab")] [InlineData("Ctrl+Shift+Tab")] [InlineData("Ctrl+J")] [InlineData("Ctrl+`")]
    [InlineData("Ctrl+1")] [InlineData("Ctrl+5")] [InlineData("Ctrl+,")] [InlineData("Ctrl+.")]
    public void App_keeps_its_keys_in_the_terminal(string key) => Assert.True(Stays(key));

    [Theory]
    [InlineData("Ctrl+R")] [InlineData("Ctrl+W")] [InlineData("Ctrl+U")] [InlineData("Ctrl+B")] [InlineData("Ctrl+P")]
    [InlineData("Ctrl+C")] [InlineData("Ctrl+V")] [InlineData("Alt+B")] [InlineData("Alt+.")] [InlineData("Alt+1")]
    [InlineData("Ctrl+[")] [InlineData("Ctrl+/")] [InlineData("Ctrl+Space")] [InlineData("Ctrl+Enter")]
    [InlineData("Ctrl+Left")] [InlineData("Alt+Left")]
    public void Shell_gets_its_keys(string key) => Assert.False(Stays(key));

    [Theory]
    [InlineData("Ctrl+Alt+2")] [InlineData("Ctrl+Alt+E")] [InlineData("Ctrl+Alt+0")] [InlineData("Ctrl+Alt+Shift+E")]
    public void Ctrl_alt_keys_go_to_the_shell(string key) => Assert.False(Stays(key));

    [Fact]
    public void Ctrl_alt_F_keys_stay_with_the_app() => Assert.True(Stays("Ctrl+Alt+F5"));

    [Fact]
    public void For_terminal_follows_the_rule_for_user_bindings()
    {
        var keys = Keybindings.Create("""[ { "key": "Ctrl+K", "command": "build" }, { "key": "Ctrl+Shift+K", "command": "build" } ]""");
        var chords = keys.ForTerminal().Select(b => b.Chord).ToList();
        Assert.DoesNotContain(KeyChord.Parse("Ctrl+K")!.Value.ToDom(), chords);
        Assert.Contains(KeyChord.Parse("Ctrl+Shift+K")!.Value.ToDom(), chords);

        var run = Keybindings.Create(null).ForTerminal().Where(b => b.Command == "run").Select(b => b.Chord).ToList();
        Assert.Equal([KeyChord.Parse("F5")!.Value.ToDom()], run);
    }

    [Fact]
    public void Ctrl_backquote_toggles_the_terminal() =>
        Assert.Contains(("Ctrl+`", "toggle-terminal"), Keybindings.Defaults);
}

using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class EditorKeysTests
{
    private static DomChord? Dom(string chord) => KeyChord.Parse(chord)!.Value.ToDom();

    // A French (AZERTY) keyboard types "p" on the key US keyboards call P, and its digit row needs Shift:
    // letters match what is typed, digits the physical key, as WinUI's accelerators do.
    [Fact]
    public void Letters_match_the_typed_character_digits_the_key()
    {
        Assert.Equal(new DomChord("p", null, true, true, false), Dom("Ctrl+Shift+P"));
        Assert.Equal(new DomChord(null, "Digit1", true, false, false), Dom("Ctrl+1"));
    }

    [Fact]
    public void Function_and_named_keys_use_their_names()
    {
        Assert.Equal(new DomChord("F5", null, false, false, false), Dom("F5"));
        Assert.Equal(new DomChord("F8", null, false, true, false), Dom("Shift+F8"));
        Assert.Equal(new DomChord(".", null, true, false, false), Dom("Ctrl+."));
        Assert.Equal(new DomChord("ArrowUp", null, false, false, true), Dom("Alt+Up"));
        Assert.Null(Dom("Ctrl+["));
    }

    [Fact]
    public void Editor_table_has_the_app_commands()
    {
        var keys = Keybindings.Create(null).ForEditor();
        Assert.Contains((new DomChord("b", null, true, false, false), "build"), keys);
        Assert.Contains((new DomChord("F5", null, false, false, false), "run"), keys);
        Assert.Contains((new DomChord("F8", null, false, false, false), "next-issue"), keys);
        Assert.DoesNotContain(keys, k => k.Command == "save");
    }

    [Fact]
    public void User_bindings_reach_the_editor()
    {
        var keys = Keybindings.Create("[{\"key\":\"ctrl+alt+k\",\"command\":\"build\"}]").ForEditor();
        Assert.Contains((new DomChord("k", null, true, false, true), "build"), keys);
    }

    [Fact]
    public void Editor_commands_have_default_keys()
    {
        var k = Keybindings.Create(null);
        Assert.Equal("Ctrl+S", k.ShortcutFor("save"));
        Assert.Equal("Ctrl+Shift+S", k.ShortcutFor("save-all"));
        Assert.Equal("Ctrl+W", k.ShortcutFor("close-tab"));
        Assert.Equal("Alt+Shift+O", k.ShortcutFor("open-external"));
        Assert.Equal("Ctrl+5", k.ShortcutFor("view:code"));
        Assert.Equal("F6", k.ShortcutFor("focus-next-area"));
    }
}

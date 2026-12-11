using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class EditorKeysTests
{
    private static DomChord? Dom(string chord) => KeyChord.Parse(chord)!.Value.ToDom();

    // The page matches the Windows virtual key (Chromium's keyCode), like the app's keyboard accelerators:
    // a Russian keyboard types "и" on the B key, and AZERTY's Ctrl+. is its ";" key. Both still send VK_B and
    // VK_OEM_PERIOD, so a shortcut does in the editor what it does everywhere else in the app.
    [Fact]
    public void Chords_carry_the_virtual_key()
    {
        Assert.Equal(new DomChord(0x42, true, false, false), Dom("Ctrl+B"));
        Assert.Equal(new DomChord(0x50, true, true, false), Dom("Ctrl+Shift+P"));
        Assert.Equal(new DomChord(0xBE, true, false, false), Dom("Ctrl+."));
        Assert.Equal(new DomChord(0x31, true, false, false), Dom("Ctrl+1"));
        Assert.Equal(new DomChord(0x74, false, false, false), Dom("F5"));
        Assert.Equal(new DomChord(0x77, false, true, false), Dom("Shift+F8"));
        Assert.Equal(new DomChord(0x26, false, false, true), Dom("Alt+Up"));
    }

    [Fact]
    public void Editor_table_has_the_app_commands()
    {
        var keys = Keybindings.Create(null).ForEditor();
        Assert.Contains((new DomChord(0x42, true, false, false), "build"), keys);
        Assert.Contains((new DomChord(0x74, false, false, false), "run"), keys);
        Assert.Contains((new DomChord(0x77, false, false, false), "next-issue"), keys);
        Assert.DoesNotContain(keys, k => k.Command == "save");
    }

    [Fact]
    public void Screen_table_has_app_commands_and_save()
    {
        var keys = Keybindings.Create(null).ForScreen();
        Assert.Contains((new DomChord(0x42, true, false, false), "build"), keys);
        Assert.Contains((new DomChord(0x74, false, false, false), "run"), keys);
        Assert.Contains((new DomChord(0x53, true, false, false), "save"), keys);
        Assert.Contains((new DomChord(0x44, true, true, false), "toggle-device"), keys);
        Assert.DoesNotContain(keys, k => k.Chord == new DomChord(0x43, true, false, false));
    }

    [Fact]
    public void User_bindings_reach_the_editor()
    {
        var keys = Keybindings.Create("[{\"key\":\"ctrl+alt+k\",\"command\":\"build\"}]").ForEditor();
        Assert.Contains((new DomChord(0x4B, true, false, true), "build"), keys);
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

    [Fact]
    public void Going_to_a_file_and_between_tabs_have_default_keys_that_work_in_the_editor()
    {
        var k = Keybindings.Create(null);
        Assert.Equal("Ctrl+P", k.ShortcutFor("go-to-file"));
        Assert.Equal("Ctrl+Tab", k.ShortcutFor("next-tab"));
        Assert.Equal("Ctrl+Shift+Tab", k.ShortcutFor("prev-tab"));
        var editor = k.ForEditor();
        Assert.Contains((new DomChord(0x50, true, false, false), "go-to-file"), editor);
        Assert.Contains((new DomChord(0x09, true, false, false), "next-tab"), editor);
        Assert.Contains((new DomChord(0x09, true, true, false), "prev-tab"), editor);
    }
}

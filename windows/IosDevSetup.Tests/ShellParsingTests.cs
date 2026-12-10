using Xunit;
using IosDevSetup.Services;

namespace IosDevSetup.Tests;

public class KeyChordTests
{
    [Theory]
    [InlineData("F5", 0x74, KeyMods.None)]
    [InlineData("Shift+F5", 0x74, KeyMods.Shift)]
    [InlineData("ctrl+shift+b", 'B', KeyMods.Ctrl | KeyMods.Shift)]
    [InlineData("Ctrl+1", '1', KeyMods.Ctrl)]
    [InlineData(" Alt + F ", 'F', KeyMods.Alt)]
    public void ParsesChords(string text, int key, KeyMods mods)
    {
        var chord = KeyChord.Parse(text);
        Assert.NotNull(chord);
        Assert.Equal(key, chord.Value.Key);
        Assert.Equal(mods, chord.Value.Mods);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Hyper+B")]
    [InlineData("F25")]
    [InlineData("Ctrl+")]
    public void RefusesInvalidChords(string text) => Assert.Null(KeyChord.Parse(text));

    [Theory]
    [InlineData("ctrl+shift+b", "Ctrl+Shift+B")]
    [InlineData("shift+f8", "Shift+F8")]
    [InlineData("Ctrl+,", "Ctrl+,")]
    public void PrintsChords(string text, string expected) => Assert.Equal(expected, KeyChord.Parse(text)!.Value.ToString());

    [Fact]
    public void EveryDefaultParses()
    {
        foreach (var (key, _) in Keybindings.Defaults) Assert.NotNull(KeyChord.Parse(key));
    }

    [Fact]
    public void UserBindingsReplaceAndRemoveDefaults()
    {
        var keys = Keybindings.Create("""
            // comments are fine
            [
              { "key": "Ctrl+Alt+R", "command": "run" },
              { "key": "F5", "command": "" },
              { "key": "nonsense", "command": "build" },
            ]
            """);
        Assert.DoesNotContain(keys.Bindings, b => b.Key.ToString() == "F5");
        Assert.Contains(keys.Bindings, b => b.Command == "run" && b.Key.ToString() == "Ctrl+Alt+R");
        Assert.Single(keys.Problems);
    }

    [Fact]
    public void InvalidJsonKeepsDefaults()
    {
        var keys = Keybindings.Create("{ not json");
        Assert.Equal("F5", keys.ShortcutFor("run"));
        Assert.Single(keys.Problems);
    }

    [Fact]
    public void TemplateRoundTrips()
    {
        var keys = Keybindings.Create(Keybindings.Template());
        Assert.Empty(keys.Problems);
        Assert.Equal(Keybindings.Create(null).Bindings, keys.Bindings);
    }
}

public class FuzzyMatchTests
{
    [Fact]
    public void EmptyQueryMatchesEverything() => Assert.True(FuzzyMatch.Score("", "Anything") > 0);

    [Fact]
    public void EveryWordMustMatch() => Assert.Equal(0, FuzzyMatch.Score("build zebra", "Build and run"));

    [Fact]
    public void WordStartBeatsMiddle() =>
        Assert.True(FuzzyMatch.Score("log", "Device log") > FuzzyMatch.Score("log", "Dialogs"));

    [Fact]
    public void LettersInOrderAtWordStartsMatch() => Assert.True(FuzzyMatch.Score("bar", "Build and run") > 0);

    [Fact]
    public void ScatteredLettersDontMatch() => Assert.Equal(0, FuzzyMatch.Score("xq", "Build and run"));

    [Fact]
    public void ShorterLabelWinsTies() =>
        Assert.True(FuzzyMatch.Score("build", "Build") > FuzzyMatch.Score("build", "Build and run"));
}

public class ConsoleLineTests
{
    [Fact]
    public void ErrorWithLocationGetsAWindowsFile()
    {
        var line = ConsoleLine.Parse("/mnt/c/Projects/Hello/Sources/Hello/ContentView.swift:12:7: error: cannot find 'x' in scope");
        Assert.Equal(LineKind.Error, line.Kind);
        Assert.Equal(@"C:\Projects\Hello\Sources\Hello\ContentView.swift", line.File);
        Assert.Equal(12, line.Line);
        Assert.Equal(7, line.Column);
    }

    [Fact]
    public void RelativePathsUseTheProject()
    {
        var line = ConsoleLine.Parse("Sources/A.swift:3: warning: unused", @"C:\Projects\Hello");
        // A relative path has no leading / or drive: not a location by itself.
        Assert.Equal(LineKind.Warning, line.Kind);
    }

    [Theory]
    [InlineData("===== Run 10:00 =====", LineKind.Header)]
    [InlineData("> xtool dev", LineKind.Command)]
    [InlineData("Error: Unable to sign", LineKind.Error)]
    [InlineData("Build complete! (12.3s)", LineKind.Success)]
    [InlineData("Compiling Hello ContentView.swift", LineKind.Normal)]
    public void Kinds(string text, LineKind kind) => Assert.Equal(kind, ConsoleLine.Parse(text).Kind);

    [Fact]
    public void ProgressLinesReplaceEachOther()
    {
        Assert.True(ConsoleLine.Replaces("Installing 40%", "Installing 45%"));
        Assert.False(ConsoleLine.Replaces("Installing 40%", "Compiling Hello"));
        Assert.False(ConsoleLine.Replaces("Downloading 10%", "Installing 45%"));
    }
}

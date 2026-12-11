using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>What type and press send: HID keyboard usages of a US layout.</summary>
public class HidTextTests
{
    private static int[] One(string text)
    {
        var chords = HidText.Chords(text, out var error);
        Assert.Null(error);
        return Assert.Single(chords!);
    }

    [Fact]
    public void Letters_digits_and_symbols_map_to_us_usages()
    {
        Assert.Equal([0x04], One("a"));
        Assert.Equal([0x1D], One("z"));
        Assert.Equal([0xE1, 0x04], One("A"));
        Assert.Equal([0x1E], One("1"));
        Assert.Equal([0x27], One("0"));
        Assert.Equal([0xE1, 0x1E], One("!"));
        Assert.Equal([0xE1, 0x1F], One("@"));
        Assert.Equal([0xE1, 0x27], One(")"));
        Assert.Equal([0x2C], One(" "));
        Assert.Equal([0x28], One("\n"));
        Assert.Equal([0x2B], One("\t"));
        Assert.Equal([0x2D], One("-"));
        Assert.Equal([0xE1, 0x2D], One("_"));
        Assert.Equal([0x38], One("/"));
        Assert.Equal([0xE1, 0x38], One("?"));
        Assert.Equal([0xE1, 0x35], One("~"));
        Assert.Equal([0x34], One("'"));
        Assert.Equal([0xE1, 0x34], One("\""));
    }

    [Fact]
    public void Every_printable_ascii_character_has_a_chord()
    {
        for (var c = ' '; c <= '~'; c++)
            Assert.NotEmpty(One(c.ToString()));
    }

    [Fact]
    public void Text_gives_one_chord_per_character()
    {
        var chords = HidText.Chords("Hi there\r\n", out var error);
        Assert.Null(error);
        Assert.Equal(9, chords!.Count);   // \r\n is one Return
        Assert.Equal([0xE1, 0x0B], chords[0]);
        Assert.Equal([0x28], chords[^1]);
    }

    [Fact]
    public void Text_outside_printable_ascii_is_refused()
    {
        Assert.Null(HidText.Chords("café", out var error));
        Assert.Contains("é", error);
        Assert.Null(HidText.Chords("hi 👋", out error));
        Assert.Contains("👋", error);
        Assert.Null(HidText.Chords("a\u0007", out error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Named_keys()
    {
        Assert.Equal([0x28], HidText.Named("return")!);
        Assert.Equal([0x2A], HidText.Named("delete")!);
        Assert.Equal([0x2B], HidText.Named("tab")!);
        Assert.Equal([0x29], HidText.Named("escape")!);
        Assert.Equal([0x52], HidText.Named("up")!);
        Assert.Equal([0x51], HidText.Named("down")!);
        Assert.Equal([0x50], HidText.Named("left")!);
        Assert.Equal([0x4F], HidText.Named("right")!);
        Assert.Null(HidText.Named("home"));    // a button, not a key
        Assert.Null(HidText.Named("Return"));
        Assert.Null(HidText.Named("f1"));
    }
    // iOS ignored Shift sent in the same report as its key (device check): Shift goes down alone first.
    [Fact]
    public void A_shifted_chord_presses_shift_first_and_lets_go_in_order()
    {
        Assert.Equal([[0xE1], [0xE1, 0x0B], [0xE1], []], HidText.Steps([0xE1, 0x0B]));
        Assert.Equal([[0x04], []], HidText.Steps([0x04]));
        Assert.Equal([[0x28], []], HidText.Steps([0x28]));
    }
}

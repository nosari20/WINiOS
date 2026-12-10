using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class AnsiTests
{
    [Fact]
    public void Colors_are_removed()
    {
        Assert.Equal("error: broken", Ansi.Strip("\u001b[1;31merror:\u001b[0m broken"));
    }

    // Swift links a diagnostic's group to its documentation with OSC 8 hyperlinks:
    // ESC ] 8 ; ; url ESC \ text ESC ] 8 ; ; ESC \
    [Fact]
    public void Hyperlinks_keep_their_text()
    {
        var line = "Tally.swift:15:13: warning: value 'previous' was never used [#\u001b]8;;https://docs.swift.org/compiler/documentation/diagnostics/no-usage\u001b\\NoUsage\u001b]8;;\u001b\\]";
        Assert.Equal("Tally.swift:15:13: warning: value 'previous' was never used [#NoUsage]", Ansi.Strip(line));
    }

    [Fact]
    public void Osc_ended_by_bel_and_window_titles_are_removed()
    {
        Assert.Equal("see docs", Ansi.Strip("see \u001b]8;;https://x\u0007docs\u001b]8;;\u0007"));
        Assert.Equal("done", Ansi.Strip("\u001b]0;title\u0007done"));
    }

    [Fact]
    public void Charset_switches_and_nulls_are_removed()
    {
        Assert.Equal("ab", Ansi.Strip("a\u001b(B\0b"));
    }

    [Fact]
    public void Plain_text_is_unchanged()
    {
        const string text = "/mnt/c/x/A.swift:1:2: error: [brackets] stay";
        Assert.Same(text, Ansi.Strip(text));
    }
}

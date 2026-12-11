using System.Text.Json;
using IosDevSetup.Services;
using IosDevSetup.Services.Terminal;
using Xunit;

namespace IosDevSetup.Tests;

public class TerminalProtocolTests
{
    private static JsonElement Root(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void Init_carries_theme_font_and_keys()
    {
        var root = Root(TerminalProtocol.Init("dark", 14, [(new DomChord(116, false, true, false), "run")]));
        Assert.Equal("init", root.GetProperty("t").GetString());
        Assert.Equal("dark", root.GetProperty("theme").GetString());
        Assert.Equal(14, root.GetProperty("fontSize").GetInt32());
        var key = root.GetProperty("keys")[0];
        Assert.Equal(116, key.GetProperty("keyCode").GetInt32());
        Assert.False(key.GetProperty("ctrl").GetBoolean());
        Assert.True(key.GetProperty("shift").GetBoolean());
        Assert.False(key.GetProperty("alt").GetBoolean());
        Assert.Equal("run", key.GetProperty("command").GetString());
    }

    [Fact]
    public void Open_show_close_clear_carry_the_id()
    {
        var open = Root(TerminalProtocol.Open("t1", "PowerShell 1"));
        Assert.Equal("open", open.GetProperty("t").GetString());
        Assert.Equal("t1", open.GetProperty("id").GetString());
        Assert.Equal("PowerShell 1", open.GetProperty("name").GetString());
        foreach (var (json, type) in new[]
        {
            (TerminalProtocol.Show("t1"), "show"), (TerminalProtocol.Close("t1"), "close"), (TerminalProtocol.Clear("t1"), "clear"),
        })
        {
            var r = Root(json);
            Assert.Equal(type, r.GetProperty("t").GetString());
            Assert.Equal("t1", r.GetProperty("id").GetString());
        }
    }

    [Fact]
    public void Out_and_paste_keep_quotes_and_newlines()
    {
        var o = Root(TerminalProtocol.Out("t1", "a\"b\n"));
        Assert.Equal("out", o.GetProperty("t").GetString());
        Assert.Equal("a\"b\n", o.GetProperty("data").GetString());
        var p = Root(TerminalProtocol.Paste("t1", "x\r\ny\\"));
        Assert.Equal("paste", p.GetProperty("t").GetString());
        Assert.Equal("x\r\ny\\", p.GetProperty("text").GetString());
    }

    [Fact]
    public void Theme_and_focus()
    {
        var t = Root(TerminalProtocol.Theme("light"));
        Assert.Equal("theme", t.GetProperty("t").GetString());
        Assert.Equal("light", t.GetProperty("theme").GetString());
        Assert.Equal("focus", Root(TerminalProtocol.Focus()).GetProperty("t").GetString());
    }

    [Fact]
    public void Parse_reads_each_page_message()
    {
        Assert.IsType<TerminalEvent.Ready>(TerminalProtocol.Parse("{\"t\":\"ready\"}"));
        Assert.Equal(new TerminalEvent.Input("t1", "ls\r"), TerminalProtocol.Parse("{\"t\":\"in\",\"id\":\"t1\",\"data\":\"ls\\r\"}"));
        Assert.Equal(new TerminalEvent.Size("t1", 80, 24), TerminalProtocol.Parse("{\"t\":\"size\",\"id\":\"t1\",\"cols\":80,\"rows\":24}"));
        Assert.Equal(new TerminalEvent.Command("build"), TerminalProtocol.Parse("{\"t\":\"cmd\",\"command\":\"build\"}"));
        Assert.Equal(new TerminalEvent.Copy("sel"), TerminalProtocol.Parse("{\"t\":\"copy\",\"text\":\"sel\"}"));
        Assert.Equal(new TerminalEvent.PasteRequest("t1"), TerminalProtocol.Parse("{\"t\":\"pasteRequest\",\"id\":\"t1\"}"));
        Assert.Equal(new TerminalEvent.Ack("t1", 65536), TerminalProtocol.Parse("{\"t\":\"ack\",\"id\":\"t1\",\"chars\":65536}"));
        Assert.Equal(new TerminalEvent.Ack("t1", 0), TerminalProtocol.Parse("{\"t\":\"ack\",\"id\":\"t1\",\"chars\":0}"));
    }

    [Theory]
    [InlineData("{\"t\":\"ack\",\"chars\":10}")]                        // no id
    [InlineData("{\"t\":\"ack\",\"id\":1,\"chars\":10}")]               // id not a string
    [InlineData("{\"t\":\"ack\",\"id\":\"t1\"}")]                       // no count
    [InlineData("{\"t\":\"ack\",\"id\":\"t1\",\"chars\":\"10\"}")]      // count not a number
    [InlineData("{\"t\":\"ack\",\"id\":\"t1\",\"chars\":-1}")]          // negative
    [InlineData("{\"t\":\"ack\",\"id\":\"t1\",\"chars\":1.5}")]         // not whole
    [InlineData("{\"t\":\"ack\",\"id\":\"t1\",\"chars\":4294967296}")]  // past int
    [InlineData("{\"t\":\"ack\",\"id\":\"t1\",\"chars\":16777217}")]    // past the cap
    public void Parse_reads_an_ack_strictly(string json) => Assert.Null(TerminalProtocol.Parse(json));

    [Fact]
    public void Ack_cap_is_far_above_what_the_page_is_ever_sent_at_once()
    {
        Assert.Equal(16777216, TerminalProtocol.MaxAckChars);
        Assert.Equal(new TerminalEvent.Ack("t1", 16777216), TerminalProtocol.Parse("{\"t\":\"ack\",\"id\":\"t1\",\"chars\":16777216}"));
    }

    [Theory]
    [InlineData("{\"t\":\"nope\"}")]
    [InlineData("{not json")]
    [InlineData("")]
    [InlineData("[1]")]
    [InlineData("{\"t\":\"in\",\"data\":\"x\"}")]
    [InlineData("{\"t\":\"size\",\"cols\":80,\"rows\":24}")]
    [InlineData("{\"t\":\"size\",\"id\":\"t1\",\"cols\":\"80\",\"rows\":24}")]
    [InlineData("{\"t\":\"pasteRequest\"}")]
    public void Parse_rejects_anything_else(string json) => Assert.Null(TerminalProtocol.Parse(json));

    [Fact]
    public void A_message_posted_as_a_string_is_not_read()
    {
        // The bridge reads WebMessageAsJson: postMessage(JSON.stringify(m)) arrives as a JSON string literal, not an
        // object, so the page must post plain objects (as the editor page does).
        Assert.Null(TerminalProtocol.Parse(JsonSerializer.Serialize("{\"t\":\"ready\"}")));
        Assert.Null(TerminalProtocol.Parse(JsonSerializer.Serialize("{\"t\":\"in\",\"id\":\"t1\",\"data\":\"x\"}")));
    }
}

public class TerminalProtocolSurrogateTests
{
    [Theory]
    [InlineData("a\uD800b")]
    [InlineData("a\uDC00b")]
    [InlineData("a\uD800")]
    public void Lone_surrogates_become_the_replacement_character(string text)
    {
        var expected = text.Replace('\uD800', '�').Replace('\uDC00', '�');
        foreach (var json in new[] { TerminalProtocol.Out("t1", text), TerminalProtocol.Paste("t1", text) })
        {
            var root = System.Text.Json.JsonDocument.Parse(json).RootElement;
            var got = root.GetProperty(root.TryGetProperty("data", out _) ? "data" : "text").GetString();
            Assert.Equal(expected, got);
        }
    }

    [Fact]
    public void A_valid_pair_survives()
    {
        var root = System.Text.Json.JsonDocument.Parse(TerminalProtocol.Out("t1", "x\U0001F600y")).RootElement;
        Assert.Equal("x\U0001F600y", root.GetProperty("data").GetString());
    }
}

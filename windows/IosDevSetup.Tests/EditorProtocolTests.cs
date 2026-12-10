using System.Text.Json;
using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class EditorProtocolTests
{
    [Fact]
    public void Open_escapes_any_text()
    {
        const string text = "</script>\"\n\u2028\\";
        using var doc = JsonDocument.Parse(EditorProtocol.Open("7", text, "swift", true, 3, 4));
        var root = doc.RootElement;
        Assert.Equal("open", root.GetProperty("type").GetString());
        Assert.Equal("7", root.GetProperty("id").GetString());
        Assert.Equal(text, root.GetProperty("text").GetString());
        Assert.Equal("swift", root.GetProperty("language").GetString());
        Assert.True(root.GetProperty("readOnly").GetBoolean());
        Assert.Equal(3, root.GetProperty("line").GetInt32());
        Assert.Equal(4, root.GetProperty("column").GetInt32());
    }

    [Fact]
    public void Init_lists_the_keys()
    {
        using var doc = JsonDocument.Parse(EditorProtocol.Init("vs-dark", 14, [(new DomChord("b", null, true, false, false), "build")]));
        var root = doc.RootElement;
        Assert.Equal("init", root.GetProperty("type").GetString());
        Assert.Equal("vs-dark", root.GetProperty("theme").GetString());
        Assert.Equal(14, root.GetProperty("fontSize").GetInt32());
        var key = root.GetProperty("keys")[0];
        Assert.Equal("b", key.GetProperty("key").GetString());
        Assert.Equal(JsonValueKind.Null, key.GetProperty("code").ValueKind);
        Assert.True(key.GetProperty("ctrl").GetBoolean());
        Assert.False(key.GetProperty("shift").GetBoolean());
        Assert.Equal("build", key.GetProperty("command").GetString());
    }

    [Fact]
    public void Keys_message_replaces_the_keys()
    {
        using var doc = JsonDocument.Parse(EditorProtocol.Keys([(new DomChord(null, "F5", false, false, false), "run")]));
        var root = doc.RootElement;
        Assert.Equal("keys", root.GetProperty("type").GetString());
        var key = root.GetProperty("keys")[0];
        Assert.Equal("F5", key.GetProperty("code").GetString());
        Assert.Equal("run", key.GetProperty("command").GetString());
    }

    [Fact]
    public void Focus_message_has_only_its_type() =>
        Assert.Equal("{\"type\":\"focus\"}", EditorProtocol.Focus());

    [Theory]
    [InlineData(4, 8)]
    [InlineData(8, 8)]
    [InlineData(14, 14)]
    [InlineData(32, 32)]
    [InlineData(40, 32)]
    public void Font_size_stays_between_8_and_32(int asked, int used) =>
        Assert.Equal(used, EditorProtocol.ClampFontSize(asked));

    [Fact]
    public void Other_host_messages_carry_their_fields()
    {
        using var markers = JsonDocument.Parse(EditorProtocol.Markers("2", [new EditorMarker(8, 16, 43, 0, "no member")]));
        var m = markers.RootElement.GetProperty("markers")[0];
        Assert.Equal((8, 16, 43, 0, "no member"),
            (m.GetProperty("severity").GetInt32(), m.GetProperty("line").GetInt32(), m.GetProperty("column").GetInt32(),
             m.GetProperty("endColumn").GetInt32(), m.GetProperty("message").GetString()));

        using var request = JsonDocument.Parse(EditorProtocol.RequestTexts(5, ["1", "2"]));
        Assert.Equal(5, request.RootElement.GetProperty("requestId").GetInt32());
        Assert.Equal(2, request.RootElement.GetProperty("ids").GetArrayLength());

        Assert.Equal("{\"type\":\"close\",\"id\":\"1\"}", EditorProtocol.Close("1"));
        Assert.Equal("{\"type\":\"fontSize\",\"size\":16}", EditorProtocol.FontSize(16));
        Assert.Equal("{\"type\":\"theme\",\"theme\":\"vs\"}", EditorProtocol.Theme("vs"));
        Assert.Contains("\"diskText\":\"d\"", EditorProtocol.Compare("1", "d"));
        Assert.Contains("\"type\":\"reload\"", EditorProtocol.Reload("1", "t"));
        Assert.Contains("\"force\":false", EditorProtocol.Reload("1", "t"));
        Assert.Contains("\"force\":true", EditorProtocol.Reload("1", "t", force: true));
        Assert.Contains("\"type\":\"saved\"", EditorProtocol.Saved("1"));
        Assert.Contains("\"type\":\"show\"", EditorProtocol.Show("1", 2, 3));
    }

    [Fact]
    public void Page_messages_parse_into_events()
    {
        Assert.Equal(new EditorEvent.Save("3", "x"), EditorProtocol.Parse("{\"type\":\"save\",\"id\":\"3\",\"text\":\"x\"}"));
        Assert.Equal(new EditorEvent.Ready(), EditorProtocol.Parse("{\"type\":\"ready\"}"));
        Assert.Equal(new EditorEvent.Changed("1", true), EditorProtocol.Parse("{\"type\":\"changed\",\"id\":\"1\",\"dirty\":true}"));
        Assert.Equal(new EditorEvent.Key("build"), EditorProtocol.Parse("{\"type\":\"key\",\"command\":\"build\"}"));
        Assert.Equal(new EditorEvent.Cursor("1", 4, 7), EditorProtocol.Parse("{\"type\":\"cursor\",\"id\":\"1\",\"line\":4,\"column\":7}"));
        Assert.Equal(new EditorEvent.FontSizeChanged(16), EditorProtocol.Parse("{\"type\":\"fontSizeChanged\",\"size\":16}"));
        Assert.Equal(new EditorEvent.CompareClosed("2"), EditorProtocol.Parse("{\"type\":\"compareClosed\",\"id\":\"2\"}"));

        var texts = Assert.IsType<EditorEvent.Texts>(EditorProtocol.Parse("{\"type\":\"texts\",\"requestId\":9,\"byId\":{\"1\":\"a\",\"2\":\"b\"}}"));
        Assert.Equal(9, texts.RequestId);
        Assert.Equal("a", texts.ById["1"]);
        Assert.Equal("b", texts.ById["2"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("{\"type\":\"save\"}")]
    [InlineData("{\"type\":\"eval\",\"js\":\"1\"}")]
    [InlineData("{\"type\":\"cursor\",\"id\":\"1\",\"line\":\"x\"}")]
    [InlineData("{\"type\":\"texts\",\"requestId\":1,\"byId\":{\"1\":2}}")]
    public void Bad_messages_are_ignored(string json)
    {
        Assert.Null(EditorProtocol.Parse(json));
    }

    [Theory]
    [InlineData(@"C:\P\A.swift", "swift")]
    [InlineData("x.yml", "yaml")]
    [InlineData("x.YAML", "yaml")]
    [InlineData("Info.plist", "xml")]
    [InlineData("App.entitlements", "xml")]
    [InlineData("a.xml", "xml")]
    [InlineData("README.md", "markdown")]
    [InlineData("a.json", "json")]
    [InlineData("run.sh", "shell")]
    [InlineData("notes.txt", "plaintext")]
    [InlineData("Makefile", "plaintext")]
    public void Languages_follow_the_extension(string path, string language)
    {
        Assert.Equal(language, EditorProtocol.LanguageFor(path));
    }
}

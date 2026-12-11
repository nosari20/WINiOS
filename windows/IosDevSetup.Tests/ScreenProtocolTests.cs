using System.Text.Json;
using IosDevSetup.Services;
using IosDevSetup.Services.Screen;
using Xunit;

namespace IosDevSetup.Tests;

public class ScreenProtocolTests
{
    [Fact]
    public void Init_carries_password_theme_and_keys()
    {
        var json = ScreenProtocol.Init("pw", "dark", [(new DomChord(66, true, false, false), "build")]);
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        Assert.Equal("init", r.GetProperty("type").GetString());
        Assert.Equal("pw", r.GetProperty("password").GetString());
        Assert.Equal("dark", r.GetProperty("theme").GetString());
        var key = r.GetProperty("keys")[0];
        Assert.Equal(66, key.GetProperty("keyCode").GetInt32());
        Assert.True(key.GetProperty("ctrl").GetBoolean());
        Assert.False(key.GetProperty("shift").GetBoolean());
        Assert.Equal("build", key.GetProperty("command").GetString());
    }

    [Fact]
    public void Button_and_screenshot_messages()
    {
        Assert.Equal("{\"type\":\"button\",\"name\":\"home\"}", ScreenProtocol.Button("home"));
        Assert.Equal("{\"type\":\"screenshot\"}", ScreenProtocol.Screenshot());
    }

    [Fact]
    public void Page_messages_parse()
    {
        Assert.IsType<ScreenEvent.Ready>(ScreenProtocol.Parse("{\"type\":\"ready\"}"));
        Assert.Equal(new ScreenEvent.StateChanged("error", "x"), ScreenProtocol.Parse("{\"type\":\"state\",\"kind\":\"error\",\"text\":\"x\"}"));
        Assert.Equal(new ScreenEvent.StateChanged("playing", null), ScreenProtocol.Parse("{\"type\":\"state\",\"kind\":\"playing\"}"));
        Assert.Equal(new ScreenEvent.KeyboardChanged(true), ScreenProtocol.Parse("{\"type\":\"keyboard\",\"on\":true}"));
        Assert.Equal(new ScreenEvent.Key("build"), ScreenProtocol.Parse("{\"type\":\"key\",\"command\":\"build\"}"));
        var shot = Assert.IsType<ScreenEvent.Shot>(ScreenProtocol.Parse("{\"type\":\"shot\",\"png\":\"iVBORw0KGgo=\"}"));
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, shot.Png);
    }

    [Fact]
    public void Bad_messages_are_ignored()
    {
        foreach (var json in new[]
        {
            "", "[]", "{}", "{", "{\"type\":5}", "{\"type\":\"nope\"}",
            "{\"type\":\"state\",\"kind\":\"nope\"}", "{\"type\":\"state\",\"kind\":\"error\",\"text\":3}",
            "{\"type\":\"keyboard\",\"on\":\"yes\"}", "{\"type\":\"key\"}",
            "{\"type\":\"shot\",\"png\":\"%%\"}", "{\"type\":\"shot\",\"png\":7}",
        })
            Assert.Null(ScreenProtocol.Parse(json));
        // Just over the decoded limit (32 MB + 3 bytes), but under the message size cap.
        var over = Convert.ToBase64String(new byte[32 * 1024 * 1024 + 3]);
        Assert.Null(ScreenProtocol.Parse("{\"type\":\"shot\",\"png\":\"" + over + "\"}"));
    }

    [Fact]
    public void Large_screenshots_still_parse()
    {
        var png = new byte[10 * 1024 * 1024];
        png[0] = 0x89; png[^1] = 0x42;
        var shot = Assert.IsType<ScreenEvent.Shot>(ScreenProtocol.Parse("{\"type\":\"shot\",\"png\":\"" + Convert.ToBase64String(png) + "\"}"));
        Assert.Equal(png, shot.Png);
        var max = new byte[32 * 1024 * 1024];
        Assert.IsType<ScreenEvent.Shot>(ScreenProtocol.Parse("{\"type\":\"shot\",\"png\":\"" + Convert.ToBase64String(max) + "\"}"));
    }
}

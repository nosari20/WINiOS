using IosDevSetup.Services.Screen;
using Xunit;

namespace IosDevSetup.Tests;

public class ScreenAssetsTests
{
    [Fact]
    public void Assets_resolve_only_the_page_files()
    {
        Assert.Equal(("screen/screen.html", "text/html; charset=utf-8"), ScreenAssets.Resolve(new Uri("http://127.0.0.1:8765/app/screen.html"), 8765));
        Assert.Equal(("screen/screen.js", "text/javascript; charset=utf-8"), ScreenAssets.Resolve(new Uri("http://127.0.0.1:8765/app/screen.js"), 8765));
        Assert.Equal(("screen/screen-core.js", "text/javascript; charset=utf-8"), ScreenAssets.Resolve(new Uri("http://127.0.0.1:8765/app/screen-core.js"), 8765));
        Assert.Equal(("screen/screen.css", "text/css; charset=utf-8"), ScreenAssets.Resolve(new Uri("http://127.0.0.1:8765/app/screen.css?v=1"), 8765));
    }

    [Fact]
    public void The_page_files_are_embedded()
    {
        foreach (var resource in new[] { "screen/screen.html", "screen/screen.js", "screen/screen-core.js", "screen/screen.css" })
        {
            using var stream = ScreenAssets.Open(resource);
            Assert.NotNull(stream);
        }
    }

    [Fact]
    public void Nothing_else_is_embedded_as_a_page_file()
    {
        var names = typeof(ScreenAssets).Assembly.GetManifestResourceNames().Where(n => n.StartsWith("screen/", StringComparison.Ordinal)).Order(StringComparer.Ordinal);
        Assert.Equal(["screen/screen-core.js", "screen/screen.css", "screen/screen.html", "screen/screen.js"], names);
    }

    [Theory]
    [InlineData("http://127.0.0.1:9999/app/screen.html")]
    [InlineData("https://127.0.0.1:8765/app/screen.html")]
    [InlineData("http://127.0.0.1:8765/app/../x")]
    [InlineData("http://127.0.0.1:8765/codec")]
    [InlineData("http://127.0.0.1:8765/app/unknown.js")]
    [InlineData("http://127.0.0.1:8765/app/")]
    [InlineData("http://127.0.0.1:8765/app/Screen.html")]
    [InlineData("http://localhost:8765/app/screen.html")]
    public void Anything_else_is_refused(string url) => Assert.Null(ScreenAssets.Resolve(new Uri(url), 8765));
}

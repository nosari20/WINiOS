using System.IO.Compression;
using System.Text;
using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public sealed class EditorAssetsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "EditorAssetsTests-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _opened = [];

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private Stream? Resource(string name)
    {
        _opened.Add(name);
        switch (name)
        {
            case "monaco.zip":
                var zip = new MemoryStream();
                using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, true))
                {
                    using var entry = archive.CreateEntry("vs/loader.js").Open();
                    entry.Write("define()"u8);
                }
                zip.Position = 0;
                return zip;
            case "editor/editor.html":
                return new MemoryStream(Encoding.UTF8.GetBytes("<html></html>"));
            case "terminal/terminal.html":
                return new MemoryStream(Encoding.UTF8.GetBytes("<html>term</html>"));
            case "terminal/xterm.js":
                return new MemoryStream(Encoding.UTF8.GetBytes("Terminal"));
            default:
                return null;
        }
    }

    private string Extract(string stamp) => EditorAssets.EnsureExtracted(_root, Resource, ["editor/editor.html"], stamp);

    [Fact]
    public void Two_concurrent_extractions_both_succeed_with_every_file()
    {
        Stream? Slow(string name) { Thread.Sleep(150); return Resource(name); }
        var start = new ManualResetEventSlim();
        var tasks = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            start.Wait();
            return EditorAssets.EnsureExtracted(_root, Slow, ["editor/editor.html", "terminal/terminal.html"], "race");
        })).ToArray();
        start.Set();
        var folders = Task.WhenAll(tasks).GetAwaiter().GetResult();
        Assert.Equal(Path.Combine(_root, "race"), folders[0]);
        Assert.Equal(folders[0], folders[1]);
        Assert.True(File.Exists(Path.Combine(folders[0], "editor.html")));
        Assert.True(File.Exists(Path.Combine(folders[0], "terminal", "terminal.html")));
        Assert.True(File.Exists(Path.Combine(folders[0], "monaco", "vs", "loader.js")));
    }

    [Fact]
    public void Extracts_the_page_and_monaco()
    {
        var folder = Extract("s1");
        Assert.Equal(Path.Combine(_root, "s1"), folder);
        Assert.Equal("<html></html>", File.ReadAllText(Path.Combine(folder, "editor.html")));
        Assert.Equal("define()", File.ReadAllText(Path.Combine(folder, "monaco", "vs", "loader.js")));
        Assert.True(File.Exists(Path.Combine(folder, ".complete")));
    }

    [Fact]
    public void Second_call_reuses_the_folder()
    {
        Extract("s1");
        _opened.Clear();
        Assert.Equal(Path.Combine(_root, "s1"), Extract("s1"));
        Assert.Empty(_opened);
    }

    [Fact]
    public void Unfinished_extraction_is_redone()
    {
        var folder = Path.Combine(_root, "s1");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "editor.html"), "half");
        Extract("s1");
        Assert.Equal("<html></html>", File.ReadAllText(Path.Combine(folder, "editor.html")));
        Assert.True(File.Exists(Path.Combine(folder, ".complete")));
    }

    [Fact]
    public void Older_stamps_are_removed()
    {
        Directory.CreateDirectory(Path.Combine(_root, "old"));
        Extract("new");
        Assert.False(Directory.Exists(Path.Combine(_root, "old")));
        Assert.True(Directory.Exists(Path.Combine(_root, "new")));
    }

    [Fact]
    public void Webview_profile_folder_is_kept()
    {
        Directory.CreateDirectory(Path.Combine(_root, "webview"));
        Extract("new");
        Assert.True(Directory.Exists(Path.Combine(_root, "webview")));
    }

    [Fact]
    public void Terminal_page_is_unpacked_next_to_the_editor()
    {
        var folder = EditorAssets.EnsureExtracted(_root, Resource,
            ["editor/editor.html", "terminal/terminal.html", "terminal/xterm.js"], "s1");
        Assert.Equal("<html>term</html>", File.ReadAllText(Path.Combine(folder, "terminal", "terminal.html")));
        Assert.Equal("Terminal", File.ReadAllText(Path.Combine(folder, "terminal", "xterm.js")));
        Assert.Equal("<html></html>", File.ReadAllText(Path.Combine(folder, "editor.html")));
    }
}

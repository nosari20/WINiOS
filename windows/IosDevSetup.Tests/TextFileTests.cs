using System.Text;
using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public sealed class TextFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "TextFileTests-" + Guid.NewGuid().ToString("N"));

    public TextFileTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string Write(byte[] bytes, string name = "f.swift")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static TextFileContent Read(string path)
    {
        Assert.True(TextFile.TryRead(path, out var content, out var refusal), refusal);
        return content!;
    }

    [Fact]
    public void Utf8_crlf_round_trips_byte_for_byte()
    {
        var bytes = Encoding.UTF8.GetBytes("a\r\nb\r\n");
        var path = Write(bytes);
        var c = Read(path);
        Assert.Equal("a\nb\n", c.Text);
        Assert.Equal(new TextFileFormat(TextEncodingKind.Utf8, "\r\n", false), c.Format);
        TextFile.Save(path, c.Text, c.Format);
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Theory]
    [InlineData("utf8bom", TextEncodingKind.Utf8Bom)]
    [InlineData("utf16le", TextEncodingKind.Utf16LE)]
    [InlineData("utf16be", TextEncodingKind.Utf16BE)]
    public void Bom_and_utf16_keep_their_encoding(string name, TextEncodingKind kind)
    {
        Encoding encoding = name switch
        {
            "utf8bom" => new UTF8Encoding(true),
            "utf16le" => new UnicodeEncoding(false, true),
            _ => new UnicodeEncoding(true, true),
        };
        var bytes = encoding.GetPreamble().Concat(encoding.GetBytes("let é = 1\n")).ToArray();
        var path = Write(bytes);
        var c = Read(path);
        Assert.Equal(kind, c.Format.Encoding);
        Assert.Equal("let é = 1\n", c.Text);
        TextFile.Save(path, c.Text, c.Format);
        Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public void Edited_text_uses_the_files_line_ending()
    {
        var path = Write(Encoding.UTF8.GetBytes("a\r\nb\r\n"));
        var c = Read(path);
        TextFile.Save(path, "a\nc\n", c.Format);
        Assert.Equal("a\r\nc\r\n", File.ReadAllText(path));
    }

    [Fact]
    public void Mixed_line_endings_keep_the_majority()
    {
        var c = Read(Write(Encoding.UTF8.GetBytes("a\r\nb\r\nc\n")));
        Assert.Equal("\r\n", c.Format.LineEnding);
        Assert.True(c.Format.MixedLineEndings);
        Assert.Equal("a\nb\nc\n", c.Text);
    }

    [Fact]
    public void No_newline_and_empty_files_round_trip()
    {
        var path = Write(Encoding.UTF8.GetBytes("abc"));
        var c = Read(path);
        Assert.Equal("\n", c.Format.LineEnding);
        TextFile.Save(path, c.Text, c.Format);
        Assert.Equal("abc", File.ReadAllText(path));

        var empty = Write([], "empty.swift");
        var e = Read(empty);
        Assert.Equal("", e.Text);
        TextFile.Save(empty, e.Text, e.Format);
        Assert.Empty(File.ReadAllBytes(empty));
    }

    [Fact]
    public void Binary_invalid_utf8_and_big_files_are_refused()
    {
        Assert.False(TextFile.TryRead(Write([0x61, 0x00, 0x62], "bin"), out _, out var binary));
        Assert.Contains("binary", binary);
        Assert.False(TextFile.TryRead(Write([0xC3, 0x28], "bad"), out _, out var utf8));
        Assert.Contains("UTF-8", utf8);
        Assert.False(TextFile.TryRead(Write(new byte[TextFile.MaxBytes + 1], "big"), out _, out var big));
        Assert.Contains("2 MB", big);
    }

    [Fact]
    public void Save_leaves_no_temp_file()
    {
        var path = Write(Encoding.UTF8.GetBytes("a\n"));
        TextFile.Save(path, "b\n", Read(path).Format);
        Assert.Equal([path], Directory.GetFiles(_dir));
        Assert.Equal("b\n", File.ReadAllText(path));
    }

    [Fact]
    public void Save_recreates_a_deleted_file()
    {
        var path = Write(Encoding.UTF8.GetBytes("a\n"));
        var c = Read(path);
        File.Delete(path);
        TextFile.Save(path, "a\nb\n", c.Format);
        Assert.Equal("a\nb\n", File.ReadAllText(path));
    }

    // "Deleted on disk. Save puts it back." also after a branch switch took the folder with it.
    [Fact]
    public void Save_puts_back_a_file_whose_folder_was_deleted()
    {
        var folder = Path.Combine(_dir, "Sources");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "f.swift");
        File.WriteAllText(path, "a\n");
        var c = Read(path);
        Directory.Delete(folder, true);

        TextFile.Save(path, "b\n", c.Format);

        Assert.Equal("b\n", File.ReadAllText(path));
    }

    [Fact]
    public void Save_falls_back_when_replace_fails()
    {
        var path = Write(Encoding.UTF8.GetBytes("a\n"));
        var c = Read(path);
        var original = TextFile.Replace;
        try
        {
            TextFile.Replace = (_, _) => throw new IOException("virtual drive");
            TextFile.Save(path, "new\n", c.Format);
        }
        finally
        {
            TextFile.Replace = original;
        }
        Assert.Equal("new\n", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(_dir));
    }
}

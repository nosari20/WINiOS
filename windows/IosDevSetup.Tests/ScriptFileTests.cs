using System.Text;
using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>Embedded scripts written for WSL: a script a running process holds open must not make the next command fail.</summary>
public sealed class ScriptFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "iosdevsetup-scripts-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public void Writes_a_new_script()
    {
        var path = ScriptFile.Deploy(_dir, "launch-app.sh", Bytes("echo 1\n"));
        Assert.Equal(Path.Combine(_dir, "launch-app.sh"), path);
        Assert.Equal("echo 1\n", File.ReadAllText(path));
    }

    [Fact]
    public void An_unchanged_script_held_open_is_left_as_it_is()
    {
        var path = ScriptFile.Deploy(_dir, "launch-app.sh", Bytes("echo 1\n"));
        // Like the console launch's bash: open, without sharing writes.
        using var held = new FileStream(path, System.IO.FileMode.Open, FileAccess.Read, FileShare.Read);
        Assert.Equal(path, ScriptFile.Deploy(_dir, "launch-app.sh", Bytes("echo 1\n")));
    }

    [Fact]
    public void A_changed_script_replaces_the_old_one()
    {
        var path = ScriptFile.Deploy(_dir, "launch-app.sh", Bytes("echo 1\n"));
        Assert.Equal(path, ScriptFile.Deploy(_dir, "launch-app.sh", Bytes("echo 2\n")));
        Assert.Equal("echo 2\n", File.ReadAllText(path));
    }

    [Fact]
    public void A_changed_script_held_open_goes_to_another_file()
    {
        var path = ScriptFile.Deploy(_dir, "launch-app.sh", Bytes("echo 1\n"));
        string other;
        using (new FileStream(path, System.IO.FileMode.Open, FileAccess.Read, FileShare.Read))
            other = ScriptFile.Deploy(_dir, "launch-app.sh", Bytes("echo 2\n"));
        Assert.NotEqual(path, other);
        Assert.Equal(".sh", Path.GetExtension(other));
        Assert.Equal("echo 2\n", File.ReadAllText(other));
        Assert.Equal("echo 1\n", File.ReadAllText(path));
    }
}

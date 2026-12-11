using System.Security.Cryptography;

namespace IosDevSetup.Services;

/// <summary>
/// Writes an embedded script to disk for WSL. A running script (the console launch's launch-app.sh) is held open,
/// and Windows refuses to overwrite it: an unchanged script is left as it is, and a changed one that can't be
/// replaced goes to a file named after its content.
/// </summary>
public static class ScriptFile
{
    /// <summary>Writes <paramref name="content"/> as <paramref name="dir"/>\<paramref name="name"/> unless it already
    /// holds it; returns the path to run.</summary>
    public static string Deploy(string dir, string name, byte[] content)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        if (Holds(path, content)) return path;
        try
        {
            WriteReplacing(path, content);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // In use: a copy beside it, named after its content (the same content gives the same file).
            var hash = Convert.ToHexString(SHA256.HashData(content))[..12].ToLowerInvariant();
            var other = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(name)}-{hash}{Path.GetExtension(name)}");
            if (!Holds(other, content)) WriteReplacing(other, content);
            return other;
        }
    }

    private static bool Holds(string path, byte[] content)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length != content.Length) return false;
            var existing = new byte[content.Length];
            file.ReadExactly(existing);
            return existing.AsSpan().SequenceEqual(content);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;   // missing or unreadable: write it
        }
    }

    // Through a temporary file, so a reader never sees half a script.
    private static void WriteReplacing(string path, byte[] content)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        File.WriteAllBytes(temp, content);
        try { File.Move(temp, path, overwrite: true); }
        catch
        {
            try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}

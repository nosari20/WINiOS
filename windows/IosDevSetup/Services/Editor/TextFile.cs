using System.Text;

namespace IosDevSetup.Services;

public enum TextEncodingKind { Utf8, Utf8Bom, Utf16LE, Utf16BE }

/// <summary>How a file is written: its encoding (with or without BOM) and line ending ("\n" or "\r\n").
/// <see cref="MixedLineEndings"/>: it had both; saving writes the majority one.</summary>
public sealed record TextFileFormat(TextEncodingKind Encoding, string LineEnding, bool MixedLineEndings);

/// <summary>A file's text with "\n" line endings, its format, and its stamp when read.</summary>
public sealed record TextFileContent(string Text, TextFileFormat Format, DateTime LastWriteUtc, long Length);

/// <summary>
/// Reads and saves the files the built-in editor shows without changing anything but the edits: the
/// encoding, BOM and line endings stay as they were, and a save never leaves a half-written file.
/// </summary>
public static class TextFile
{
    public const long MaxBytes = 2 * 1024 * 1024;
    private const int BinaryProbe = 8192;

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>Replaces a file with another (the temporary copy). A seam for tests: virtual drives
    /// (Google Drive, some network folders) refuse File.Replace.</summary>
    internal static Action<string, string> Replace { get; set; } = (temp, target) => File.Replace(temp, target, null);

    /// <summary>Reads a file for editing. False with the reason when the built-in editor shouldn't
    /// open it (too big, binary, not UTF-8 or UTF-16).</summary>
    public static bool TryRead(string path, out TextFileContent? content, out string? refusal)
    {
        content = null;
        var info = new FileInfo(path);
        if (info.Length > MaxBytes)
        {
            refusal = "The file is over 2 MB.";
            return false;
        }
        var bytes = File.ReadAllBytes(path);
        if (!TryDecode(bytes, out var text, out var encoding, out refusal)) return false;

        var (crlf, lf) = CountLineEndings(text);
        var ending = crlf > lf ? "\r\n" : "\n";
        var format = new TextFileFormat(encoding, ending, crlf > 0 && lf > 0);
        content = new TextFileContent(text.Replace("\r\n", "\n"), format, info.LastWriteTimeUtc, info.Length);
        return true;
    }

    private static bool TryDecode(byte[] bytes, out string text, out TextEncodingKind kind, out string? refusal)
    {
        text = "";
        refusal = null;
        if (bytes is [0xEF, 0xBB, 0xBF, ..]) { kind = TextEncodingKind.Utf8Bom; return Decode(StrictUtf8, bytes, 3, out text, out refusal); }
        if (bytes is [0xFF, 0xFE, ..]) { kind = TextEncodingKind.Utf16LE; return Decode(new UnicodeEncoding(false, false, true), bytes, 2, out text, out refusal); }
        if (bytes is [0xFE, 0xFF, ..]) { kind = TextEncodingKind.Utf16BE; return Decode(new UnicodeEncoding(true, false, true), bytes, 2, out text, out refusal); }
        kind = TextEncodingKind.Utf8;
        if (Array.IndexOf(bytes, (byte)0, 0, Math.Min(bytes.Length, BinaryProbe)) >= 0)
        {
            refusal = "The file looks binary.";
            return false;
        }
        return Decode(StrictUtf8, bytes, 0, out text, out refusal);
    }

    private static bool Decode(Encoding encoding, byte[] bytes, int skip, out string text, out string? refusal)
    {
        try
        {
            text = encoding.GetString(bytes, skip, bytes.Length - skip);
            refusal = null;
            return true;
        }
        catch (DecoderFallbackException)
        {
            text = "";
            refusal = "The file isn't UTF-8 or UTF-16 text.";
            return false;
        }
    }

    private static (int Crlf, int Lf) CountLineEndings(string text)
    {
        int crlf = 0, lf = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '\n') continue;
            if (i > 0 && text[i - 1] == '\r') crlf++; else lf++;
        }
        return (crlf, lf);
    }

    /// <summary>
    /// Saves text ("\n" line endings) in the given format: written to a temporary file next to it, then
    /// swapped in, so a crash never leaves half a file. Where swapping isn't allowed, the temporary file is
    /// copied over instead.
    /// </summary>
    public static void Save(string path, string text, TextFileFormat format)
    {
        if (format.LineEnding != "\n") text = text.Replace("\n", format.LineEnding);
        Encoding encoding = format.Encoding switch
        {
            TextEncodingKind.Utf8Bom => new UTF8Encoding(true),
            TextEncodingKind.Utf16LE => new UnicodeEncoding(false, true),
            TextEncodingKind.Utf16BE => new UnicodeEncoding(true, true),
            _ => new UTF8Encoding(false),
        };
        var bytes = encoding.GetPreamble().Concat(encoding.GetBytes(text)).ToArray();

        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(folder);  // a deleted file's folder may be gone too (a branch switch)
        var temp = Path.Combine(folder, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temp, bytes);
            if (!File.Exists(path))
            {
                File.Move(temp, path);
                return;
            }
            try
            {
                Replace(temp, path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                File.Copy(temp, path, true);
            }
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    /// <summary>The file's last write time (UTC) and length, or null when it doesn't exist.</summary>
    public static (DateTime LastWriteUtc, long Length)? Stamp(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? (info.LastWriteTimeUtc, info.Length) : null;
    }
}

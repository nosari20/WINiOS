using System.IO.Compression;

namespace IosDevSetup.Services;

/// <summary>
/// The editor page and Monaco, embedded in the exe and unpacked on first use into a folder named after the
/// Monaco version and the build, so a new build brings its own page. The WebView2 control loads them from there.
/// </summary>
public static class EditorAssets
{
    public const string MonacoVersion = "0.58.0";
    private const string MonacoResource = "monaco.zip";
    private const string PagePrefix = "editor/";
    private const string TerminalPrefix = "terminal/";
    private const string CompleteMarker = ".complete";

    /// <summary>Folders under the root that aren't unpacked copies (the WebView2 profile).</summary>
    private static readonly HashSet<string> Kept = new(StringComparer.OrdinalIgnoreCase) { "webview" };

    /// <summary>Unpacks the page and Monaco under <paramref name="root"/> if this build hasn't yet, and returns
    /// the folder holding editor.html, monaco\vs and terminal\terminal.html.</summary>
    public static string EnsureExtracted(string root)
    {
        var assembly = typeof(EditorAssets).Assembly;
        var stamp = MonacoVersion + "-" + assembly.ManifestModule.ModuleVersionId.ToString("N")[..8];
        var pages = assembly.GetManifestResourceNames().Where(n => n.StartsWith(PagePrefix, StringComparison.Ordinal) || n.StartsWith(TerminalPrefix, StringComparison.Ordinal)).ToList();
        return EnsureExtracted(root, assembly.GetManifestResourceStream, pages, stamp);
    }

    // One extraction at a time per process: the editor and the terminal may both ask on first use, and the second
    // must not delete the first's half-written folder.
    private static readonly object ExtractLock = new();

    internal static string EnsureExtracted(string root, Func<string, Stream?> resource, IReadOnlyList<string> pages, string stamp)
    {
        lock (ExtractLock) return Extract(root, resource, pages, stamp);
    }

    private static string Extract(string root, Func<string, Stream?> resource, IReadOnlyList<string> pages, string stamp)
    {
        var folder = Path.Combine(root, stamp);
        if (File.Exists(Path.Combine(folder, CompleteMarker))) return folder;

        var temp = folder + ".tmp";
        if (Directory.Exists(temp)) Directory.Delete(temp, true);
        Directory.CreateDirectory(temp);
        foreach (var name in pages)
        {
            using var source = resource(name) ?? throw new InvalidOperationException($"Missing resource {name}");
            // editor/<file> goes to the folder itself; terminal/<file> keeps its subfolder.
            var relative = name.StartsWith(TerminalPrefix, StringComparison.Ordinal) ? name : name[PagePrefix.Length..];
            var path = Path.Combine(temp, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var target = File.Create(path);
            source.CopyTo(target);
        }
        using (var zip = resource(MonacoResource) ?? throw new InvalidOperationException($"Missing resource {MonacoResource}"))
            ZipFile.ExtractToDirectory(zip, Path.Combine(temp, "monaco"));
        File.WriteAllText(Path.Combine(temp, CompleteMarker), stamp);

        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.Move(temp, folder);
        RemoveOthers(root, stamp);
        return folder;
    }

    private static void RemoveOthers(string root, string keep)
    {
        foreach (var dir in Directory.GetDirectories(root))
        {
            var name = Path.GetFileName(dir);
            if (name == keep || Kept.Contains(name)) continue;
            try { Directory.Delete(dir, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }  // in use by another copy of the app
        }
    }
}

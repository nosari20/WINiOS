namespace IosDevSetup.Services;

public enum OpenMode { Editable, ReadOnly, External, Refused }

/// <summary>How the built-in editor opens a file, and why when it is read-only.</summary>
public sealed record OpenDecision(OpenMode Mode, string? Reason);

/// <summary>
/// Which files the built-in editor may change: the project's own files. Build output, files elsewhere (crash
/// frames, logs) and files marked read-only open read-only; paths that aren't local are refused, as everywhere
/// in the app. Size, binary and encoding refusals come from <see cref="TextFile.TryRead"/>.
/// </summary>
public static class EditorPolicy
{
    private static readonly string[] BuildFolders = [".build", "xtool"];

    public static OpenDecision Decide(string path, string? projectRoot)
    {
        if (!LocalPath.IsSafe(path)) return new OpenDecision(OpenMode.Refused, null);
        var full = Path.GetFullPath(path);
        if (projectRoot == null || !IsInside(full, Path.GetFullPath(projectRoot), out var relative))
            return new OpenDecision(OpenMode.ReadOnly, "Outside the project: read-only.");
        var first = relative.Split(Path.DirectorySeparatorChar)[0];
        if (BuildFolders.Contains(first, StringComparer.OrdinalIgnoreCase))
            return new OpenDecision(OpenMode.ReadOnly, "Build output: read-only.");
        if (File.Exists(full) && File.GetAttributes(full).HasFlag(FileAttributes.ReadOnly))
            return new OpenDecision(OpenMode.ReadOnly, "The file is read-only on disk.");
        return new OpenDecision(OpenMode.Editable, null);
    }

    /// <summary>One key per file however its path is spelled (slashes, ".", case): one tab per file.</summary>
    public static string Key(string path) => Path.GetFullPath(path).ToUpperInvariant();

    private static bool IsInside(string full, string root, out string relative)
    {
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        var inside = full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        relative = inside ? full[prefix.Length..] : "";
        return inside;
    }
}

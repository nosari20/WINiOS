namespace IosDevSetup.Services;

/// <summary>
/// Whether reading a path stays on this computer. Paths printed by tools, found in debug info or read
/// from a repository's files are chosen by the project; if Windows opens one on another computer's share,
/// it signs in there with the user's credentials. That happens for "\\host\share" paths, mapped network
/// drives, and symbolic links anywhere along the way (Windows follows local links to remote targets).
/// </summary>
public static class LocalPath
{
    private const int MaxLinks = 8;

    /// <summary>True for paths on a local or removable drive whose links all lead to such drives, and for
    /// paths on WSL's own share (\\wsl.localhost\distro\..., \\wsl$\distro\...).</summary>
    public static bool IsSafe(string? path) => IsSafe(path, 0);

    private static bool IsSafe(string? path, int links)
    {
        if (string.IsNullOrWhiteSpace(path) || links > MaxLinks) return false;
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }

        // Windows doesn't follow links found on a share (remote-to-local and remote-to-remote evaluation
        // are off by default), so a path inside WSL's share stays inside it.
        if (full.StartsWith(@"\\", StringComparison.Ordinal)) return IsWslShare(full);

        var root = Path.GetPathRoot(full);
        if (root is not { Length: 3 } || !char.IsAsciiLetter(root[0]) || root[1] != ':') return false;
        try
        {
            if (new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable)) return false;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { return false; }

        // From the root down: reading a component's own attributes doesn't follow it, and every component
        // before it has already been checked.
        var parts = full[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var current = root;
        for (var i = 0; i < parts.Length; i++)
        {
            current = Path.Combine(current, parts[i]);
            FileAttributes attributes;
            try { attributes = File.GetAttributes(current); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return true; }  // nothing further to follow
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
            if (!attributes.HasFlag(FileAttributes.ReparsePoint)) continue;

            string? target;
            try
            {
                FileSystemInfo info = attributes.HasFlag(FileAttributes.Directory) ? new DirectoryInfo(current) : new FileInfo(current);
                target = info.LinkTarget;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
            if (target == null) continue;  // not a link (cloud file placeholder, deduplicated file...)

            if (ResolveLinkTarget(target, Path.GetDirectoryName(current)!) is not { } resolved) return false;
            var rest = string.Join('\\', parts[(i + 1)..]);
            return IsSafe(rest.Length > 0 ? Path.Combine(resolved, rest) : resolved, links + 1);
        }
        return true;
    }

    /// <summary>
    /// Where a link points, as a path to check next, or null when it can't be told safely. Only a drive path
    /// (C:\..., also written \??\C:\... or \\?\C:\...) or a relative path without a root, drive or stream is
    /// followed. Anything else is refused: NT paths such as \??\UNC\..., \Device\Mup\... or GLOBALROOT reach
    /// other computers, and Windows reads targets differently from Path.
    /// </summary>
    public static string? ResolveLinkTarget(string target, string linkDirectory)
    {
        if (string.IsNullOrEmpty(target)) return null;
        var t = target;
        var prefixed = t.StartsWith(@"\??\", StringComparison.Ordinal) || t.StartsWith(@"\\?\", StringComparison.Ordinal);
        if (prefixed) t = t[4..];
        if (IsDrivePath(t)) return IsLiteral(t, relative: false) ? t : null;
        if (prefixed) return null;
        // Relative: no root ("\x", "\\host", "/x"), no drive ("C:x") and no stream ("x:y").
        if (t[0] is '\\' or '/' || t.Contains(':') || !IsLiteral(t, relative: true)) return null;
        try { return Path.GetFullPath(Path.Combine(linkDirectory, t)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    /// <summary>
    /// True when Path's normalization can't change which entry a component names: no component ends in a
    /// dot or space (Win32 drops them, a link target keeps them), and no "." or ".." in an absolute target
    /// (relative targets may climb with "..", resolved the same way by both).
    /// </summary>
    private static bool IsLiteral(string path, bool relative)
    {
        var parts = path.Split(['\\', '/']);
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part is "." or "..") { if (!relative) return false; continue; }
            if (part.Length > 0 && part[^1] is '.' or ' ') return false;
            if (part.Length == 0 && i > 0 && i < parts.Length - 1) return false;  // "a\\b"
        }
        return true;
    }

    private static bool IsDrivePath(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/';

    private static bool IsWslShare(string full)
    {
        foreach (var prefix in new[] { @"\\wsl.localhost\", @"\\wsl$\" })
        {
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var rest = full[prefix.Length..];
            var slash = rest.IndexOf('\\');
            var distro = slash < 0 ? rest : rest[..slash];
            return distro.Length > 0 && distro is not ("." or "..");
        }
        return false;
    }
}

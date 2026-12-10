namespace IosDevSetup.Services;

/// <summary>Turns paths printed by tools running in WSL into Windows paths.</summary>
public static class PathMap
{
    /// <summary>
    /// /mnt/c/x becomes C:\x, other Linux paths become \\wsl.localhost\distro\..., relative paths are
    /// taken from <paramref name="baseDir"/> (a Windows folder). Returns null when there is no sensible
    /// Windows path.
    /// </summary>
    /// <remarks>
    /// The text comes from build and test output or debug info, which the project can choose. The
    /// result is only a drive path (C:\...) or a path on WSL's own share: callers check whether the file
    /// exists, and touching another host's share ("\\host\share") sends it the user's Windows credentials.
    /// </remarks>
    public static string? ToWindows(string path, string? baseDir, string distro)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        path = path.Trim();
        try
        {
            string? result;
            if (IsDrivePath(path))
            {
                var rest = path.Length > 7 ? path[7..] : "";
                result = Path.GetFullPath(char.ToUpperInvariant(path[5]) + @":\" + rest.Replace('/', '\\'));
            }
            else if (path.StartsWith('/'))
                result = string.IsNullOrEmpty(distro) ? null
                    : Path.GetFullPath(@"\\wsl.localhost\" + distro + path.Replace('/', '\\'));
            else if (path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/')
                result = Path.GetFullPath(path);
            else if (Path.IsPathRooted(path.Replace('/', '\\')))
                result = null;  // "\\host\share", "\\?\...", "\x": not relative to the project
            else
                result = string.IsNullOrEmpty(baseDir) ? null
                    : Path.GetFullPath(Path.Combine(baseDir, path.Replace('/', '\\')));
            return result != null && IsAllowed(result, distro) ? result : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>
    /// A Windows path as WSL sees it: C:\x becomes /mnt/c/x, a path on the distro's own share
    /// (\\wsl.localhost\distro\x or \\wsl$\distro\x) becomes /x. Null for anything else (another distro's
    /// share, a network share): WSL can't reach it that way.
    /// </summary>
    public static string? ToLinux(string windowsPath, string distro)
    {
        if (string.IsNullOrWhiteSpace(windowsPath)) return null;
        string full;
        try { full = Path.GetFullPath(windowsPath); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        if (full.Length > 2 && char.IsAsciiLetter(full[0]) && full[1] == ':' && full[2] == '\\')
            return "/mnt/" + char.ToLowerInvariant(full[0]) + full[2..].Replace('\\', '/');
        if (string.IsNullOrEmpty(distro) || !TryShare(full, out var shareDistro, out var rest)
            || !shareDistro.Equals(distro, StringComparison.OrdinalIgnoreCase))
            return null;
        return "/" + rest.Replace('\\', '/');
    }

    /// <summary>True for a path on a WSL distro's share (\\wsl.localhost\... or \\wsl$\...).</summary>
    public static bool IsOnWslShare(string windowsPath) => TryShare(windowsPath, out _, out _);

    private static bool TryShare(string path, out string distro, out string rest)
    {
        foreach (var prefix in new[] { @"\\wsl.localhost\", @"\\wsl$\" })
        {
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var tail = path[prefix.Length..];
            var slash = tail.IndexOf('\\');
            distro = slash < 0 ? tail : tail[..slash];
            rest = slash < 0 ? "" : tail[(slash + 1)..];
            return distro.Length > 0 && distro is not ("." or "..");
        }
        distro = rest = "";
        return false;
    }

    // A drive path, or a path inside \\wsl.localhost\<distro>\ (the distro name being one folder name).
    private static bool IsAllowed(string full, string distro)
    {
        if (full.Length > 2 && char.IsAsciiLetter(full[0]) && full[1] == ':' && full[2] == '\\') return true;
        if (string.IsNullOrEmpty(distro) || distro.IndexOfAny(['\\', '/', ':']) >= 0 || distro is "." or "..") return false;
        return full.StartsWith(@"\\wsl.localhost\" + distro + @"\", StringComparison.OrdinalIgnoreCase);
    }

    // "/mnt/c" or "/mnt/c/..."
    private static bool IsDrivePath(string path) =>
        path.StartsWith("/mnt/", StringComparison.Ordinal) && path.Length >= 6 && char.IsAsciiLetter(path[5])
        && (path.Length == 6 || path[6] == '/');
}

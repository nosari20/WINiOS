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

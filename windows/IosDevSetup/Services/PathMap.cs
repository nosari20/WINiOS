namespace IosDevSetup.Services;

/// <summary>Turns paths printed by tools running in WSL into Windows paths.</summary>
public static class PathMap
{
    /// <summary>
    /// /mnt/c/x becomes C:\x, other Linux paths become \\wsl.localhost\distro\..., relative paths are
    /// taken from <paramref name="baseDir"/> (a Windows folder). Returns null when there is no sensible
    /// Windows path.
    /// </summary>
    public static string? ToWindows(string path, string? baseDir, string distro)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        path = path.Trim();
        try
        {
            if (IsDrivePath(path))
            {
                var rest = path.Length > 7 ? path[7..] : "";
                return Path.GetFullPath(char.ToUpperInvariant(path[5]) + @":\" + rest.Replace('/', '\\'));
            }
            if (path.StartsWith('/'))
                return string.IsNullOrEmpty(distro) ? null
                    : Path.GetFullPath(@"\\wsl.localhost\" + distro + path.Replace('/', '\\'));
            if (path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/')
                return Path.GetFullPath(path);
            return string.IsNullOrEmpty(baseDir) ? null
                : Path.GetFullPath(Path.Combine(baseDir, path.Replace('/', '\\')));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    // "/mnt/c" or "/mnt/c/..."
    private static bool IsDrivePath(string path) =>
        path.StartsWith("/mnt/", StringComparison.Ordinal) && path.Length >= 6 && char.IsAsciiLetter(path[5])
        && (path.Length == 6 || path[6] == '/');
}

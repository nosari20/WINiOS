namespace IosDevSetup.Services;

/// <summary>Absolute paths of the programs that host a terminal. Never a bare name, which Windows would look up in
/// the current folder first (a project folder holding its own wsl.exe would win, CWE-427).</summary>
/// <param name="Wt">wt.exe, or null when Windows Terminal isn't there.</param>
/// <param name="Pwsh">pwsh.exe (PowerShell 7), or null: Windows PowerShell is used.</param>
public sealed record ShellPaths(string? Wt, string? Pwsh, string PowerShell, string Wsl)
{
    /// <summary>Pure resolver. <paramref name="systemRoot"/> is the Windows folder (C:\Windows). wt.exe comes first
    /// from the user's WindowsApps alias folder, else from PATH; PATH entries that are empty, relative or the project
    /// folder are skipped, so every returned path is rooted and never inside the project.</summary>
    public static ShellPaths Resolve(string? systemRoot, string? localAppData, string? path, string? projectFolder, Func<string, bool> fileExists)
    {
        var system32 = Path.Combine(systemRoot ?? "", "System32");
        string? wt = null;
        if (!string.IsNullOrWhiteSpace(localAppData) && Path.IsPathRooted(localAppData))
        {
            var alias = Path.Combine(localAppData, "Microsoft", "WindowsApps", "wt.exe");
            if (fileExists(alias)) wt = alias;
        }
        wt ??= FindOnPath("wt.exe", path, projectFolder, fileExists);
        return new ShellPaths(
            wt,
            FindOnPath("pwsh.exe", path, projectFolder, fileExists),
            Path.Combine(system32, "WindowsPowerShell", "v1.0", "powershell.exe"),
            Path.Combine(system32, "wsl.exe"));
    }

    /// <summary>The real environment: Windows folder, LocalAppData, PATH and the file system.</summary>
    public static ShellPaths Current(string? projectFolder) => Resolve(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetEnvironmentVariable("PATH"), projectFolder, File.Exists);

    private static string? FindOnPath(string exe, string? path, string? projectFolder, Func<string, bool> fileExists)
    {
        string? project = null;
        if (!string.IsNullOrWhiteSpace(projectFolder))
        {
            try { project = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectFolder)); }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
        }
        foreach (var entry in (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var dir = entry.Trim().Trim('"');
                if (dir.Length == 0 || !Path.IsPathRooted(dir)) continue;
                dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
                if (project != null && string.Equals(dir, project, StringComparison.OrdinalIgnoreCase)) continue;
                var file = Path.Combine(dir, exe);
                if (fileExists(file)) return file;
            }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
        }
        return null;
    }
}

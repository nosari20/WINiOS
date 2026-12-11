namespace IosDevSetup.Services;

public enum TerminalKind { PowerShell, Bash }

/// <summary>The command line that opens PowerShell or bash (WSL) in a folder: in Windows Terminal when it is
/// there, else in a console window of its own. Pure; the caller resolves the executables to absolute paths
/// (never a bare name, which could pick up a program of the same name in the project folder) and starts it.</summary>
public static class TerminalLaunch
{
    /// <param name="wtPath">Absolute path of wt.exe, or null when Windows Terminal isn't there.</param>
    /// <param name="pwshPath">Absolute path of pwsh.exe, or null (Windows PowerShell is used).</param>
    /// <param name="powershellPath">Absolute path of Windows PowerShell's powershell.exe.</param>
    /// <param name="wslPath">Absolute path of wsl.exe.</param>
    public static (string FileName, string Arguments, string WorkingDirectory) Build(
        TerminalKind kind, string folder, string distro, string? wtPath, string? pwshPath, string powershellPath, string wslPath)
    {
        // A trailing backslash would escape the closing quote; a drive root ("C:\") keeps one, doubled inside quotes.
        var dir = folder.Length > 3 ? folder.TrimEnd('\\', '/') : folder;
        var quoted = dir.EndsWith('\\') ? dir + "\\" : dir;

        string exe, args;
        if (kind == TerminalKind.PowerShell)
        {
            exe = pwshPath ?? powershellPath;
            args = "-NoLogo";
        }
        else
        {
            exe = wslPath;
            var name = distro.Contains(' ') ? $"\"{distro}\"" : distro;
            // wsl.exe refuses \\wsl.localhost\... for --cd: a project on the distro's share goes by its Linux path.
            var cd = PathMap.IsOnWslShare(dir) ? PathMap.ToLinux(dir, distro) ?? quoted : quoted;
            args = $"-d {name} --cd \"{cd}\"";
        }

        if (wtPath == null) return (exe, args, dir);
        // Windows Terminal reads ";" as "next command"; "\;" is a literal one.
        var line = $"-d \"{quoted}\" \"{exe}\" {args}".Replace(";", "\\;");
        return (wtPath, line, dir);
    }
}

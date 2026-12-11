namespace IosDevSetup.Services;

public enum TerminalKind { PowerShell, Bash }

/// <summary>The command line that opens PowerShell or bash (WSL) in a folder: in Windows Terminal when it is
/// there, else in a console window of its own. Pure; the caller resolves what is on PATH and starts it.</summary>
public static class TerminalLaunch
{
    public static (string FileName, string Arguments, string WorkingDirectory) Build(
        TerminalKind kind, string folder, string distro, bool windowsTerminal, bool pwsh)
    {
        // A trailing backslash would escape the closing quote; a drive root ("C:\") keeps one, doubled inside quotes.
        var dir = folder.Length > 3 ? folder.TrimEnd('\\', '/') : folder;
        var quoted = dir.EndsWith('\\') ? dir + "\\" : dir;

        string exe, args;
        if (kind == TerminalKind.PowerShell)
        {
            exe = pwsh ? "pwsh.exe" : "powershell.exe";
            args = "-NoLogo";
        }
        else
        {
            exe = "wsl.exe";
            var name = distro.Contains(' ') ? $"\"{distro}\"" : distro;
            // wsl.exe refuses \\wsl.localhost\... for --cd: a project on the distro's share goes by its Linux path.
            var cd = PathMap.IsOnWslShare(dir) ? PathMap.ToLinux(dir, distro) ?? quoted : quoted;
            args = $"-d {name} --cd \"{cd}\"";
        }

        if (!windowsTerminal) return (exe, args, dir);
        // Windows Terminal reads ";" as "next command"; "\;" is a literal one.
        var line = $"-d \"{quoted}\" {exe} {args}".Replace(";", "\\;");
        return ("wt.exe", line, dir);
    }
}

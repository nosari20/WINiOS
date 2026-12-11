namespace IosDevSetup.Services;

public enum TerminalKind { PowerShell, Bash }

/// <summary>The command line that opens PowerShell or bash (WSL) in a folder: in Windows Terminal when it is
/// there, else in a console window of its own. Pure; the caller resolves the executables to absolute paths
/// (<see cref="ShellPaths"/>; never a bare name, which could pick up a program of the same name in the project folder) and starts it.</summary>
public static class TerminalLaunch
{
    private const string BashTail = " -- env USBMUXD_SOCKET_ADDRESS=/var/run/usbmuxd bash -l";

    /// <summary>External window: Windows Terminal when <paramref name="paths"/> has it, else the shell's own console.</summary>
    public static (string FileName, string Arguments, string WorkingDirectory) Build(
        TerminalKind kind, string folder, string distro, ShellPaths paths)
    {
        // A trailing backslash would escape the closing quote; a drive root ("C:\") keeps one, doubled inside quotes.
        var dir = folder.Length > 3 ? folder.TrimEnd('\\', '/') : folder;
        var quoted = dir.EndsWith('\\') ? dir + "\\" : dir;

        var (exe, args) = ShellCommand(kind, dir, quoted, distro, paths);
        if (paths.Wt == null) return (exe, args, dir);
        // Windows Terminal reads ";" as "next command"; "\;" is a literal one.
        var line = $"-d \"{quoted}\" \"{exe}\" {args}".Replace(";", "\\;");
        return (paths.Wt, line, dir);
    }

    /// <summary>A terminal hosted inside the app: no Windows Terminal. <paramref name="folder"/> null or blank means no
    /// project: PowerShell starts in <paramref name="homeFolder"/> and bash with <c>--cd ~</c>. wsl.exe always starts from
    /// <paramref name="homeFolder"/> (the Linux folder comes from --cd).</summary>
    public static (string FileName, string Arguments, string WorkingDirectory) BuildEmbedded(
        TerminalKind kind, string? folder, string distro, ShellPaths paths, string homeFolder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            if (kind == TerminalKind.PowerShell) return (paths.Pwsh ?? paths.PowerShell, "-NoLogo", homeFolder);
            return (paths.Wsl, $"-d {DistroArg(distro)} --cd ~{BashTail}", homeFolder);
        }
        var dir = folder.Length > 3 ? folder.TrimEnd('\\', '/') : folder;
        var quoted = dir.EndsWith('\\') ? dir + "\\" : dir;
        var (exe, args) = ShellCommand(kind, dir, quoted, distro, paths);
        return (exe, args, kind == TerminalKind.PowerShell ? dir : homeFolder);
    }

    private static string DistroArg(string distro) => distro.Contains(' ') ? $"\"{distro}\"" : distro;

    private static (string Exe, string Args) ShellCommand(TerminalKind kind, string dir, string quoted, string distro, ShellPaths paths)
    {
        if (kind == TerminalKind.PowerShell) return (paths.Pwsh ?? paths.PowerShell, "-NoLogo");
        // wsl.exe refuses \\wsl.localhost\... for --cd: a project on the distro's share goes by its Linux path.
        var cd = PathMap.IsOnWslShare(dir) ? PathMap.ToLinux(dir, distro) ?? quoted : quoted;
        return (paths.Wsl, $"-d {DistroArg(distro)} --cd \"{cd}\"{BashTail}");
    }
}

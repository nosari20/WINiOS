using System.Diagnostics;

namespace IosDevSetup.Services;

/// <summary>Helpers for running commands inside the WSL distro.</summary>
public static class Wsl
{
    /// <summary>Absolute path of wsl.exe in System32, never the bare name (a project folder could hold its own).</summary>
    public static readonly string Exe = SystemPrograms.WslExe;

    private static string Distro => AppState.Current.Settings.Distro;

    /// <summary>The path as WSL sees it: /mnt/c/... for a drive, /home/... on the distro's own share.</summary>
    /// <exception cref="IOException">WSL can't reach it (another distro's share, a network share).</exception>
    public static string ToWslPath(string windowsPath) => TryToWslPath(windowsPath)
        ?? throw new IOException($"{windowsPath} can't be reached from {Distro} in WSL.");

    /// <summary>The path as WSL sees it, or null when WSL can't reach it.</summary>
    public static string? TryToWslPath(string windowsPath) => PathMap.ToLinux(windowsPath, Distro);

    /// <summary>
    /// A folder for wsl.exe --cd: a drive path as it is, a path on the distro's share as its Linux path
    /// (wsl.exe refuses \\wsl.localhost\... there).
    /// </summary>
    public static string CdArgument(string folder, string distro) =>
        PathMap.IsOnWslShare(folder) ? PathMap.ToLinux(folder, distro) ?? folder : folder;

    /// <summary>The Windows folder holding the distro's disk (from WSL's registry entries), or null.</summary>
    public static string? DiskFolder(string distro)
    {
        try
        {
            using var lxss = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
            if (lxss == null) return null;
            foreach (var id in lxss.GetSubKeyNames())
            {
                using var key = lxss.OpenSubKey(id);
                if (string.Equals(key?.GetValue("DistributionName") as string, distro, StringComparison.OrdinalIgnoreCase))
                    return key!.GetValue("BasePath") as string;
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        return null;
    }

    /// <summary>Quotes a value for bash.</summary>
    public static string Quote(string value) => "'" + value.Replace("'", "'\\''") + "'";

    /// <summary>Arguments for wsl.exe running <paramref name="command"/> in a login bash.</summary>
    public static List<string> BashArgs(string distro, string command, string? workDir = null, string? user = null)
    {
        var args = new List<string> { "-d", distro };
        if (user != null) { args.Add("-u"); args.Add(user); }
        if (!string.IsNullOrEmpty(workDir)) { args.Add("--cd"); args.Add(CdArgument(workDir, distro)); }
        args.AddRange(["--", "bash", "-lc", command]);
        return args;
    }

    public static Task<int> RunAsync(string distro, string command, Action<string> onLine,
        string? workDir = null, string? user = null, CancellationToken cancellationToken = default)
        => ProcessRunner.RunAsync(Exe, BashArgs(distro, command, workDir, user), onLine, cancellationToken);

    public static Task<ProcessResult> CaptureAsync(string distro, string command, TimeSpan? timeout = null,
        string? user = null)
        => ProcessRunner.CaptureAsync(Exe, BashArgs(distro, command, null, user), timeout);

    /// <summary>Opens a terminal window for commands that ask questions (sign-in).</summary>
    public static void OpenTerminal(string distro, string command, string? workDir = null)
    {
        var psi = new ProcessStartInfo(Exe) { UseShellExecute = false, CreateNoWindow = false };
        foreach (var arg in BashArgs(distro, command + "; echo; read -p 'Press Enter to close this window'", workDir))
            psi.ArgumentList.Add(arg);
        Process.Start(psi);
    }
}

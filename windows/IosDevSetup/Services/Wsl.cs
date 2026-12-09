using System.Diagnostics;

namespace IosDevSetup.Services;

/// <summary>Helpers for running commands inside the WSL distro.</summary>
public static class Wsl
{
    public const string Exe = "wsl.exe";

    public static string ToWslPath(string windowsPath)
    {
        var full = Path.GetFullPath(windowsPath);
        return "/mnt/" + char.ToLowerInvariant(full[0]) + full.Substring(2).Replace('\\', '/');
    }

    /// <summary>Quotes a value for bash.</summary>
    public static string Quote(string value) => "'" + value.Replace("'", "'\\''") + "'";

    /// <summary>Arguments for wsl.exe running <paramref name="command"/> in a login bash.</summary>
    public static List<string> BashArgs(string distro, string command, string? workDir = null, string? user = null)
    {
        var args = new List<string> { "-d", distro };
        if (user != null) { args.Add("-u"); args.Add(user); }
        if (!string.IsNullOrEmpty(workDir)) { args.Add("--cd"); args.Add(workDir); }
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

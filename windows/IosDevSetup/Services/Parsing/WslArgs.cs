namespace IosDevSetup.Services;

/// <summary>wsl.exe command lines, without running anything.</summary>
public static class WslArgs
{
    /// <summary>Quotes a value for bash: one argument, nothing in it expanded.</summary>
    public static string Quote(string value) => "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    /// <summary>Arguments for wsl.exe running <paramref name="command"/> in a login bash, parsed once, by that bash.
    /// -e (--exec) starts bash directly: with "--", wsl.exe hands the rest of its command line to the default shell,
    /// which parses it first, so $VAR, `...` and \\ inside the command's single-quoted values were expanded,
    /// run or halved before bash -lc saw them.</summary>
    public static List<string> Bash(string distro, string command, string? workDir = null, string? user = null)
    {
        var args = new List<string> { "-d", distro };
        if (user != null) { args.Add("-u"); args.Add(user); }
        if (!string.IsNullOrEmpty(workDir)) { args.Add("--cd"); args.Add(CdArgument(workDir, distro)); }
        args.AddRange(["-e", "bash", "-lc", command]);
        return args;
    }

    /// <summary>
    /// A folder for wsl.exe --cd: a drive path as it is, a path on the distro's share as its Linux path
    /// (wsl.exe refuses \\wsl.localhost\... there).
    /// </summary>
    public static string CdArgument(string folder, string distro) =>
        PathMap.IsOnWslShare(folder) ? PathMap.ToLinux(folder, distro) ?? folder : folder;
}

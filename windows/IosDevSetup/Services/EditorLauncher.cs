using System.Diagnostics;
using System.Text;

namespace IosDevSetup.Services;

/// <summary>
/// Opens source files in the code editor (Visual Studio Code unless Settings name another), at a line
/// when one is known. Programs are started directly with an argument list, never through a shell.
/// </summary>
public static class EditorLauncher
{
    public const string VsCodeArgs = "--goto \"{file}:{line}:{col}\"";
    public const string PlainArgs = "\"{file}\"";

    private static AppSettings Settings => AppState.Current.Settings;

    /// <summary>The editor in use: the one chosen in Settings, else VS Code (or a fork) when found.</summary>
    public static string? FindEditor()
    {
        if (!string.IsNullOrWhiteSpace(Settings.EditorPath))
            return File.Exists(Settings.EditorPath) ? Settings.EditorPath : null;
        return FindVsCode();
    }

    /// <summary>Visual Studio Code, its Insiders build, VSCodium or Cursor, installed per user or for everyone.</summary>
    public static string? FindVsCode()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string[] candidates =
        [
            Path.Combine(local, "Programs", "Microsoft VS Code", "Code.exe"),
            Path.Combine(programs, "Microsoft VS Code", "Code.exe"),
            Path.Combine(local, "Programs", "Microsoft VS Code Insiders", "Code - Insiders.exe"),
            Path.Combine(programs, "Microsoft VS Code Insiders", "Code - Insiders.exe"),
            Path.Combine(local, "Programs", "VSCodium", "VSCodium.exe"),
            Path.Combine(programs, "VSCodium", "VSCodium.exe"),
            Path.Combine(local, "Programs", "cursor", "Cursor.exe"),
        ];
        var found = candidates.FirstOrDefault(File.Exists);
        if (found != null) return found;

        // code.cmd on PATH sits in <install>\bin; the program is one folder up.
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            try
            {
                if (dir.Length == 0 || !File.Exists(Path.Combine(dir, "code.cmd"))) continue;
                var exe = Path.Combine(Path.GetDirectoryName(dir.TrimEnd('\\')) ?? "", "Code.exe");
                if (File.Exists(exe)) return exe;
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    /// <summary>
    /// VS Code opens projects through its WSL extension ("Remote - WSL"): Swift completion and live errors
    /// then come from the toolchain in WSL. Settings > Editor: "wsl", "windows", or "auto" (when the
    /// extension is installed). Only for VS Code itself, not another editor chosen in Settings.
    /// </summary>
    public static bool UseWsl()
    {
        if (!string.IsNullOrWhiteSpace(Settings.EditorPath)) return false;
        var exe = FindVsCode();
        if (exe == null || !IsMicrosoftVsCode(exe)) return false;
        return Settings.VsCodeMode switch { "wsl" => true, "windows" => false, _ => HasWslExtension() };
    }

    private static bool IsMicrosoftVsCode(string exe) =>
        Path.GetFileNameWithoutExtension(exe) is "Code" or "Code - Insiders";

    /// <summary>VS Code's WSL extension (ms-vscode-remote.remote-wsl) is installed for this user.</summary>
    public static bool HasWslExtension()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var folder in new[] { ".vscode", ".vscode-insiders" })
        {
            var extensions = Path.Combine(home, folder, "extensions");
            try
            {
                if (Directory.Exists(extensions) && Directory.EnumerateDirectories(extensions, "ms-vscode-remote.remote-wsl-*").Any())
                    return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return false;
    }

    public static Task<bool> HasWslExtensionAsync() => Task.Run(HasWslExtension);

    /// <summary>A short name for menus: "VS Code", the chosen program's name, or null when none.</summary>
    public static string? EditorName()
    {
        var exe = FindEditor();
        if (exe == null) return null;
        if (!string.IsNullOrWhiteSpace(Settings.EditorPath)) return Path.GetFileNameWithoutExtension(exe);
        return Path.GetFileNameWithoutExtension(exe) switch
        {
            "Code" => "VS Code",
            "Code - Insiders" => "VS Code Insiders",
            var name => name,
        };
    }

    /// <summary>The built-in editor (Code view), when the window has one: false when it won't take the file.</summary>
    public static Func<string, int, int, bool>? InApp { get; set; }

    /// <summary>Opens a file at a line (1-based; 0 = top): in the built-in editor unless Settings say
    /// otherwise or it can't show the file, else in the external editor. Returns false when nothing could be started.</summary>
    public static bool OpenFile(string file, int line = 0, int column = 0)
    {
        // Paths come from tool output, debug info and project files: never one on another computer.
        if (!LocalPath.IsSafe(file)) return false;
        if (Settings.OpenFilesIn == "builtin" && InApp is { } inApp && inApp(file, line, column)) return true;
        return OpenExternal(file, line, column);
    }

    /// <summary>Opens a file at a line in the external editor. Without one it opens in Notepad: the
    /// path comes from build output, so it is never handed to the shell (it could name a program).</summary>
    public static bool OpenExternal(string file, int line = 0, int column = 0)
    {
        if (!LocalPath.IsSafe(file)) return false;
        var exe = FindEditor();
        if (exe != null && UseWsl() && Wsl.TryToWslPath(file) is { } linuxFile
            && Start(exe, ["--remote", "wsl+" + Settings.Distro, "--goto", $"{linuxFile}:{Math.Max(line, 1)}:{Math.Max(column, 1)}"]))
            return true;
        if (exe != null)
        {
            var template = !string.IsNullOrWhiteSpace(Settings.EditorArgs) ? Settings.EditorArgs
                : string.IsNullOrWhiteSpace(Settings.EditorPath) ? VsCodeArgs : PlainArgs;
            if (Start(exe, Expand(template, file, Math.Max(line, 1), Math.Max(column, 1)))) return true;
        }
        return Start("notepad.exe", [file]);
    }

    /// <summary>Opens a folder in the editor (VS Code shows it as the workspace), else in File Explorer.</summary>
    public static bool OpenFolder(string folder)
    {
        var exe = FindEditor();
        if (exe != null && UseWsl() && Wsl.TryToWslPath(folder) is { } linuxFolder
            && Start(exe, ["--remote", "wsl+" + Settings.Distro, linuxFolder])) return true;
        if (exe != null && Start(exe, [folder])) return true;
        return Start("explorer.exe", [folder]);
    }

    /// <summary>Splits a template into arguments (double quotes group words) and fills in the placeholders.</summary>
    public static List<string> Expand(string template, string file, int line, int column)
    {
        var args = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        var any = false;
        foreach (var c in template)
        {
            if (c == '"') { quoted = !quoted; any = true; continue; }
            if (char.IsWhiteSpace(c) && !quoted)
            {
                if (any || current.Length > 0) args.Add(current.ToString());
                current.Clear();
                any = false;
                continue;
            }
            current.Append(c);
        }
        if (any || current.Length > 0) args.Add(current.ToString());

        return args.Select(a => a
            .Replace("{file}", file, StringComparison.Ordinal)
            .Replace("{line}", line.ToString(), StringComparison.Ordinal)
            .Replace("{col}", column.ToString(), StringComparison.Ordinal)).ToList();
    }

    private static bool Start(string exe, IEnumerable<string> args)
    {
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = false };
            foreach (var arg in args) psi.ArgumentList.Add(arg);
            Process.Start(psi)?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}

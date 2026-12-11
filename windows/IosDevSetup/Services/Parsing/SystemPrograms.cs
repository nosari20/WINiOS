namespace IosDevSetup.Services;

/// <summary>Absolute paths of Windows programs the app starts. Never a bare name: Windows looks in the current folder
/// first, and a project folder holding its own wsl.exe would win (CWE-427).</summary>
public static class SystemPrograms
{
    public static string Cmd { get; } = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    public static string WslExe { get; } = Path.Combine(Environment.SystemDirectory, "wsl.exe");

    public static string PowerShell { get; } = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    public static string Explorer { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
}

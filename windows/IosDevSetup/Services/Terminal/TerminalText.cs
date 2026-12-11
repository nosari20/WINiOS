namespace IosDevSetup.Services.Terminal;

/// <summary>Lines the app writes into a terminal itself, in the terminal's own line-ending style.</summary>
public static class TerminalText
{
    public static string ExitLine(int code) => $"\r\n[exited with code {code}]\r\n";

    public static string StartFailedLine(string message) => $"[could not start: {message}]\r\n";

    public const string DisplayRestartedLine = "[display restarted]\r\n";
}

using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace IosDevSetup.Services;

/// <summary>
/// iOSDevSetup.exe as a command: "iOSDevSetup.exe build" asks the running app (started if needed) to
/// build the project in the current folder and prints the output, for an editor's build task.
/// <code>
///   iOSDevSetup.exe build|run|test|stop|ipa|clean [--project &lt;folder&gt;] [--paths windows|wsl] [--no-wait]
///   iOSDevSetup.exe &lt;folder&gt;     open a project in the app
/// </code>
/// Output paths are Windows paths unless --paths wsl (an editor connected to WSL). The exit code is 0
/// when the command succeeded.
/// </summary>
public static partial class CommandLine
{
    /// <summary>True when the arguments ask for a command rather than the window.</summary>
    public static bool IsCommand(string[] args) =>
        args.Length > 0 && (CommandChannel.Commands.Contains(args[0]) || args[0] is "--help" or "-h" or "/?");

    public static int Run(string[] args)
    {
        AttachConsole(-1);  // a GUI program: print to the terminal that started it
        if (args[0] is "--help" or "-h" or "/?") { Usage(); return 0; }

        var command = args[0];
        var project = Environment.CurrentDirectory;
        var wslPaths = false;
        var wait = true;
        for (var i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--project" when i + 1 < args.Length: project = args[++i]; break;
                case "--paths" when i + 1 < args.Length: wslPaths = args[++i] == "wsl"; break;
                case "--no-wait": wait = false; break;
                default: Console.Error.WriteLine($"Unknown argument: {args[i]}"); Usage(); return 2;
            }
        }
        // From WSL, a path may come as /mnt/c/...: the app wants a Windows path.
        if (WslDriveRegex().Match(project) is { Success: true } m)
            project = $"{char.ToUpperInvariant(m.Groups[1].Value[0])}:\\" + m.Groups[2].Value.Replace('/', '\\');
        project = Path.GetFullPath(project);

        using var pipe = Connect(startApp: true);
        if (pipe == null) { Console.Error.WriteLine("iOS Dev Setup didn't start."); return 3; }
        var reader = new StreamReader(pipe, Encoding.UTF8);
        var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        writer.WriteLine(string.Join('\t', "run", command, project, wait ? "1" : "0"));
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith("L\t", StringComparison.Ordinal))
            {
                var text = line[2..];
                Console.Out.WriteLine(wslPaths ? text : ToWindowsPaths(text));
            }
            else if (line.StartsWith("E\t", StringComparison.Ordinal))
                return int.TryParse(line.AsSpan(2), out var code) ? code : 1;
        }
        Console.Error.WriteLine("iOS Dev Setup closed the connection.");
        return 1;
    }

    private static void Usage() => Console.Out.WriteLine(
        "iOSDevSetup.exe build|run|test|stop|ipa|clean [--project <folder>] [--paths windows|wsl] [--no-wait]\n" +
        "  Runs the command in iOS Dev Setup (started if needed) for the project in the current folder\n" +
        "  and prints its output. Exit code 0 when it succeeded.\n" +
        "  In cmd and PowerShell, > and | don't capture the output: Windows passes them to console programs\n" +
        "  only, and this is a windowed one. VS Code's tasks and WSL (iOSDevSetup.exe build > log) capture it.\n" +
        "iOSDevSetup.exe <folder>\n  Opens the project in iOS Dev Setup.");

    /// <summary>Sends a request to the running app without waiting for an answer. False when none runs.</summary>
    public static bool TrySend(string request)
    {
        using var pipe = Connect(startApp: false);
        if (pipe == null) return false;
        using var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { NewLine = "\n" };
        writer.WriteLine(request);
        writer.Flush();
        return true;
    }

    private static NamedPipeClientStream? Connect(bool startApp)
    {
        var pipe = new NamedPipeClientStream(".", CommandChannel.PipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
        // No app: the pipe isn't there and this fails at once. A busy app answers within the timeout.
        try { pipe.Connect(startApp ? 300 : 100); return pipe; }
        catch (Exception ex) when (ex is TimeoutException or IOException) { }
        if (!startApp) { pipe.Dispose(); return null; }

        KeepStdHandlesFromChildren();
        try { Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false })?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { pipe.Dispose(); return null; }
        var until = DateTime.UtcNow.AddSeconds(40);
        while (DateTime.UtcNow < until)
        {
            try { pipe.Connect(1000); return pipe; }
            catch (Exception ex) when (ex is TimeoutException or IOException) { Thread.Sleep(250); }
        }
        pipe.Dispose();
        return null;
    }

    /// <summary>"/mnt/c/Users/x/App/File.swift:3:5: error" → "C:\Users\x\App\File.swift:3:5: error".</summary>
    public static string ToWindowsPaths(string line) =>
        MountPathRegex().Replace(line, m => $"{char.ToUpperInvariant(m.Groups[1].Value[0])}:\\" + m.Groups[2].Value.Replace('/', '\\'));

    [GeneratedRegex(@"^/mnt/([a-zA-Z])/?(.*)$")]
    private static partial Regex WslDriveRegex();

    [GeneratedRegex(@"/mnt/([a-z])/([^\s:""']*)")]
    private static partial Regex MountPathRegex();

    /// <summary>
    /// The window started from here must not inherit the caller's input and output: a caller that reads
    /// the output to the end (a script capturing it) would otherwise wait until the window closes.
    /// </summary>
    private static void KeepStdHandlesFromChildren()
    {
        foreach (var id in new[] { StdInput, StdOutput, StdError })
            if (GetStdHandle(id) is var handle && handle != 0 && handle != -1)
                SetHandleInformation(handle, HandleFlagInherit, 0);   // a console handle may refuse: harmless
    }

    private const int StdInput = -10, StdOutput = -11, StdError = -12;
    private const uint HandleFlagInherit = 1;

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int processId);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int stdHandle);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetHandleInformation(nint handle, uint mask, uint flags);
}

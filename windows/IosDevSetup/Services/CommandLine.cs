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
///   iOSDevSetup.exe build|run|launch|test|stop|ipa|clean|new|init [--project &lt;folder&gt;] [--paths windows|wsl] [--no-wait]
///   iOSDevSetup.exe run|launch --console [--for &lt;duration&gt;] [--until &lt;text&gt;]   print the app's output
///   iOSDevSetup.exe &lt;folder&gt;     open a project in the app
/// </code>
/// Output paths are Windows paths unless --paths wsl (an editor connected to WSL). The exit code is 0
/// when the command succeeded.
/// </summary>
public static partial class CommandLine
{
    /// <summary>True when the arguments are for the command line (a command, help, or a typo) rather than the window.</summary>
    public static bool IsCommand(string[] args) =>
        CommandChannel.Classify(args, Directory.Exists) is CommandArgs.Command or CommandArgs.Help or CommandArgs.Unknown;

    public static int Run(string[] args)
    {
        AttachConsole(-1);  // a GUI program: print to the terminal that started it
        switch (CommandChannel.Classify(args, Directory.Exists))
        {
            case CommandArgs.Help: Usage(); return 0;
            case CommandArgs.Unknown:
                Console.Error.WriteLine($"Unknown command: {args[0]} (commands: {string.Join(", ", CommandChannel.Commands)}).");
                Usage();
                return 2;
        }

        var (request, error) = AgentRequest.Parse(args[0], args[1..]);
        if (request == null) { Console.Error.WriteLine(error); Usage(); return 2; }
        // new and init: bad values are known before the window starts.
        if (request.Command is "new" or "init" && ProjectInit.RequestError(request) is { } bad) { Console.Error.WriteLine(bad); return 2; }
        if (request.Command == "log" && LogFormat.RequestError(request) is { } badLog) { Console.Error.WriteLine(badLog); return 2; }
        if (request.Command == "crashes" && CrashFormat.RequestError(request) is { } badCrashes) { Console.Error.WriteLine(badCrashes); return 2; }
        // tap, swipe, type, press: whole numbers, a known key, typeable text (the window checks positions against the screenshot).
        if (request.Command is "tap" or "swipe" or "type" or "press" && TouchFormat.RequestError(request) is { } badTouch) { Console.Error.WriteLine(badTouch); return 2; }
        // The window has another current folder: a relative --out is resolved here, then checked.
        if (request.Command == "screenshot" && request.Value(ScreenGeometry.OutOption) is { } outFile)
        {
            string full;
            try { full = FullWindowsPath(outFile); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { Console.Error.WriteLine($"{ScreenGeometry.OutOption} isn't a file name: {outFile}"); return 2; }
            if (ScreenGeometry.OutError(full) is { } badOut) { Console.Error.WriteLine(badOut); return 2; }
            request = request with { Options = new Dictionary<string, IReadOnlyList<string>>(request.Options) { [ScreenGeometry.OutOption] = [full] } };
        }
        // run and launch: a bad --env or follow option is known now; a relative --managed-config is from here
        // (the window reads the file).
        if (request.Command is "run" or "launch")
        {
            if (LaunchOptions.RequestError(request) is { } badLaunch) { Console.Error.WriteLine(badLaunch); return 2; }
            if (FollowLimit.RequestError(request) is { } badFollow) { Console.Error.WriteLine(badFollow); return 2; }
            if (request.Value(LaunchOptions.ManagedConfigOption) is { Length: > 0 } config)
            {
                string full;
                try { full = FullWindowsPath(config); }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { Console.Error.WriteLine($"{LaunchOptions.ManagedConfigOption} isn't a file name: {config}"); return 2; }
                request = request with { Options = new Dictionary<string, IReadOnlyList<string>>(request.Options) { [LaunchOptions.ManagedConfigOption] = [full] } };
            }
        }
        request = request with { Project = FullWindowsPath(request.Project ?? Environment.CurrentDirectory) };
        // The window has another current folder: new's parent folder goes as a full path too.
        if (request.Command == "new")
            request = request with { Options = new Dictionary<string, IReadOnlyList<string>>(request.Options)
            {
                [ProjectInit.InOption] = [FullWindowsPath(request.Value(ProjectInit.InOption) ?? Environment.CurrentDirectory)],
            } };

        using var pipe = Connect(startApp: true);
        if (pipe == null) { Console.Error.WriteLine("iOS Dev Setup didn't start."); return 3; }
        var reader = new StreamReader(pipe, Encoding.UTF8);
        var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        writer.WriteLine("agent\t" + request.ToJson());
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith("L\t", StringComparison.Ordinal))
            {
                var text = line[2..];
                Console.Out.WriteLine(request.WslPaths ? text : ToWindowsPaths(text));
                if (CommandChannel.HintFor(text) is { } hint) Console.Error.WriteLine(hint);
            }
            else if (line.StartsWith("E\t", StringComparison.Ordinal))
                return int.TryParse(line.AsSpan(2), out var code) ? code : 1;
        }
        Console.Error.WriteLine("iOS Dev Setup closed the connection.");
        return 1;
    }

    private static void Usage() => Console.Out.WriteLine(CommandChannel.Usage);

    // From WSL, a path may come as /mnt/c/...: the app wants a Windows path.
    private static string FullWindowsPath(string path)
    {
        if (WslDriveRegex().Match(path) is { Success: true } m)
            path = $"{char.ToUpperInvariant(m.Groups[1].Value[0])}:\\" + m.Groups[2].Value.Replace('/', '\\');
        return Path.GetFullPath(path);
    }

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

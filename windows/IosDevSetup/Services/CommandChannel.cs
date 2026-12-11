using System.Security.Cryptography;
using System.Text;

namespace IosDevSetup.Services;

/// <summary>
/// What the command-line client and the running app share: the pipe's name and the requests.
/// One request line per connection, tab-separated: "activate", "open\t&lt;folder&gt;" or
/// "agent\t&lt;json&gt;" (an <see cref="AgentRequest"/>; an older exe's "run\t&lt;command&gt;\t&lt;folder&gt;\t&lt;wait 0|1&gt;"
/// still works). The app answers with "L\t&lt;output line&gt;" lines and ends with "E\t&lt;exit code&gt;".
/// </summary>
public static class CommandChannel
{
    /// <summary>Commands the command line may run, in the help's order (<see cref="CommandSpecs"/>).</summary>
    public static readonly string[] Commands = [.. CommandSpecs.Ordered.Select(spec => spec.Name)];

    public const string ProjectOption = CommandSpecs.ProjectOption, PathsOption = CommandSpecs.PathsOption,
        NoWaitOption = CommandSpecs.NoWaitOption;

    /// <summary>The command line's options (DocsTests checks the help and docs/cli.md name each).</summary>
    public static readonly string[] Options = [ProjectOption, PathsOption, NoWaitOption];

    /// <summary>What the arguments ask for.</summary>
    public static CommandArgs Classify(string[] args, Func<string, bool> directoryExists)
    {
        if (args.Length == 0) return CommandArgs.Window;
        if (Commands.Contains(args[0])) return CommandArgs.Command;
        if (args[0] is "--help" or "-h" or "/?") return CommandArgs.Help;
        // Only a folder, alone, opens the window: anything else is a typo, which must not pass for
        // success (exit 0) or start the window and keep the caller waiting until it closes.
        return args.Length == 1 && directoryExists(args[0]) ? CommandArgs.OpenFolder : CommandArgs.Unknown;
    }

    /// <summary>
    /// iOSDevSetup.exe --help. Written for an AI agent or a script as much as for a person: an agent runs
    /// --help first, so everything it needs to drive the command line is here (docs/cli.md has the rest).
    /// At most 100 lines of 100 characters (DocsTests).
    /// </summary>
    public static readonly string Usage = """
        iOS Dev Setup: build, test and run iOS apps on an iPhone or iPad from Windows (xtool in WSL).

        Usage
          iOSDevSetup.exe <command> [--project <folder>] [--paths windows|wsl] [--no-wait]
          iOSDevSetup.exe <folder>      open the project in the window, print nothing
        The command comes first, in lower case; anything else prints this help (exit code 2), as does
        an option the command doesn't take or one missing its value, after the error.

        Calling it (a windowed program: the call decides whether output and exit code come back)
          Git Bash    iOSDevSetup.exe build                       output and exit code as usual
          PowerShell  iOSDevSetup.exe build 2>&1 | Out-String     then read $LASTEXITCODE
                      Always pipe it: a plain call returns at once, with no output and no exit code.
          WSL         iOSDevSetup.exe build --paths wsl           from the project folder
          cmd         Not captured: use PowerShell or bash.

        The command runs in the iOS Dev Setup window (started if needed), as its toolbar would, on the
        project in the current folder, with the scheme chosen there (Debug or Release). Its output is
        printed as it comes; the last line is the result. build, run, launch, test, ipa, clean, new, init:
        one at a time, here or in the window (exit 4 while one runs); they open the project in the window.
        The others (stop, screenshot, log, crashes, tap, swipe, type, press): any time, even during a
        build, and they never switch the window's project.

        Commands (each returns when it has finished)
          build   Build the app. Errors: path/File.swift:12:5: error: message (warnings alike).
          run     Build, install and open the app on the device. Needs the device and an Apple ID.
          launch  Open the installed app on the device, without building (run installs it first).
          test    swift test in WSL (the package's test targets); failures name file and line.
          stop    Stop what is running (never busy); with nothing running, close the app run, launch
                  or the console opened (exit 1 if that fails).
          ipa     Build and write a signed .ipa to the project's xtool folder. Needs an Apple ID.
          clean   Delete the project's .build and xtool folders (no question asked).
          screenshot  Save the device screen as a PNG (--out, else <project>\xtool\screenshots);
                  last line: Screenshot: <path> (<w> × <h> px, portrait|landscape). Needs the device.
          tap     tap <x> <y>: touch the screen at a pixel of this device's last screenshot (0,0 top
                  left); take one first, and again once the device turns. Last line: Tapped 120,640.
          swipe   swipe <x1> <y1> <x2> <y2> [--ms <n>]: drag in a straight line (scroll, pull down).
          type    type <text>: type it (US keyboard, printable ASCII; a line break presses Return).
          press   press <key>: home, lock, return, delete, tab, escape, up, down, left or right.
                  tap, swipe, type, press: iOS 27 or later; a setting may forbid them (exit 5).
          log     Print the app's device log (Logger, os_log, NSLog) kept since run or launch, one
                  entry per line: HH:mm:ss.fff LEVEL Process[pid] Subsystem: message; last line:
                  <n> log lines. No log kept yet: it starts one and follows 10s. Needs the device.
          crashes Print the app's crash reports since the last run/launch here (else 24h), oldest
                  first: time process: exception (signal) reason, then the crashing lines of its
                  code, path/File.swift:17:26: symbol (from the last build). Last line: <n> crash
                  reports. Needs the device.
          new     new <Name> --bundle-id <id>: make a project in <Name> (in --in or the current folder).
          init    init --bundle-id <id>: make the current folder (empty or a fresh clone) a project;
                  README, LICENSE and .gitignore stay. Other files there: exit 2, naming them.
                  Both print the project's folder last; the window opens it. They don't build.

        Options
          --project <folder>  The project (a folder with xtool.yml); default: the current folder.
                              From WSL: --project "$(wslpath -w <dir>)"; /mnt/c/... works too.
                              In bash, quote Windows paths in single quotes: 'C:\src\My App'.
          --paths wsl         Print paths as /mnt/c/... (for a tool in WSL); default: windows.
          --no-wait           Return once the command has started: exit 0, or 2 (bad call) or 4 (busy).
          --arg <value>       run, launch: one launch argument (repeat for more, in order).
          --env KEY=VALUE     run, launch: an environment variable for the app (repeatable).
          --managed-config <file.plist>  run, launch: a managed app configuration (dict plist).
                              Any of these three: the saved Run options aren't used for that
                              launch (and nothing is saved). Example: launch --arg -demo --env A=1
          --console           run, launch: then print the app's output (print()), one line each, until:
                              it quits (last line "App quit.", exit 0; "App crashed: ...", exit 1),
                              a line holds --until's text, or --for's time passes (default 60s; with
                              --until alone, 60m at most); the last line says which. App lines may
                              come before the run's result line. The app keeps running; other
                              commands run meanwhile. Not with --no-wait.
          --for <duration>    run, launch --console, log: follow at most: 30s, 2m, 1500ms (max 60m).
          --until <text>      run, launch --console, log: stop following at a new line holding this text.
          --level <level>     log: debug, info (default), notice, error or fault, and the levels above.
          --all-processes     log: every process, not only the project's app and its extensions.
          --grep <text>       log: only entries holding this text (any case).
          --since <duration>  crashes: look back this far: 30m, 2h, 7d (max 30d).
          --all-apps          crashes: every app's reports (only the project's app gets lines).
          --out <file.png>    screenshot: a full or relative path to a .png (its folder must exist).
          --ms <n>            swipe: how long the drag lasts, 50 to 5000 milliseconds; default 300.
          --bundle-id <id>    new, init: the app's ID, com.<you>.<name>. Required: ask the user for
                              their prefix (com.example is refused).
          --in <folder>       new: the folder to make <Name> in; default: the current folder.
          --name <Name>       init: the name (a letter, then letters, digits, _); default: the folder's.
          --template app|tests  new, init: tests adds a Core library and its tests; default: app.
          --git               new, init: git init (unless .git is there) and a .gitignore.

        Exit codes
          0  Succeeded. After run, a last line "The app is installed..." means it isn't open: ask.
          1  Failed; the last line says why. Compile errors, failed tests: fix them and run again.
             A follow (--console) that ends "App crashed: <exception> at <File.swift:line>": fix it.
             Anything else (sign-in, device, install): ask the user.
          2  Didn't start: not a project, unsaved files in the window, or a mistyped command or option.
          3  The window didn't start: ask the user to look at iOS Dev Setup.
          4  Busy, maybe with the user's command: wait a little and run again. Stop only what you started.
          5  Didn't run: the output says why (often missing setup, such as the iOS SDK): ask the user.

        Only the user can
          sign in with an Apple ID, unlock the device and trust this PC, turn on Developer Mode, and
          fix the Environment checklist. When the output asks for one of these, ask the user.

        Full reference: docs/cli.md in the iOS Dev Setup repository.
        """.ReplaceLineEndings("\n");

    /// <summary>One app per data folder (a test copy with IOSDEVSETUP_DATA is another app), per user.</summary>
    public static string PipeName { get; } = "iOSDevSetup-" + Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(AppSettings.DataDir.ToLowerInvariant())))[..16];

    /// <summary>The exit code of a command run from the command line: 0 succeeded, 1 failed, 5 didn't run
    /// (a notice, which the output repeats, says why). 2 (not a project), 3 (the app didn't start) and
    /// 4 (busy) are answered before a command runs.</summary>
    /// <param name="ran">The command ran to an end (success or failure) rather than being refused. For stop: it
    /// closed the app (rather than cancelling a command, or finding nothing to stop), which can fail (1).</param>
    public static int ExitCode(string command, bool ran, bool succeeded) =>
        command == "stop" ? (ran && !succeeded ? 1 : 0) : !ran ? 5 : succeeded ? 0 : 1;

    /// <summary>The exit code with --no-wait: 0 whatever the command's result, except a bad call (2) or busy (4)
    /// already known when the answer is sent (a check that ran before the command started, such as run's
    /// --managed-config file).</summary>
    /// <param name="finished">The command's exit code when it had already ended; null while it runs.</param>
    public static int NoWaitExitCode(int? finished) => finished is 2 or 4 ? finished.Value : 0;

    /// <summary>The token a command run from the command line is given. Waiting, it is cancelled when the
    /// client goes away (a console follow detaches). With --no-wait the connection closes once the answer is
    /// sent: the command must go on, so it gets none.</summary>
    public static CancellationToken CommandToken(bool wait, CancellationToken clientGone) =>
        wait ? clientGone : CancellationToken.None;

    /// <summary>The window's answer to a request it doesn't know (exit code 2).</summary>
    public const string UnknownRequest = "Unknown request.";

    /// <summary>What the command line adds after a line of the window's answer, if anything: a window that
    /// doesn't know the request is older than this iOSDevSetup.exe.</summary>
    public static string? HintFor(string answer) => answer == UnknownRequest
        ? "The running iOS Dev Setup is older than this command line: close it and start it again (restart it)."
        : null;
}

/// <summary>What iOSDevSetup.exe's arguments ask for.</summary>
public enum CommandArgs
{
    /// <summary>No arguments: the window.</summary>
    Window,
    /// <summary>A command (build, run...) and its options.</summary>
    Command,
    /// <summary>--help, -h or /?.</summary>
    Help,
    /// <summary>One existing folder: open it in the window.</summary>
    OpenFolder,
    /// <summary>Anything else: a mistyped command or option. Exit code 2, never the window.</summary>
    Unknown,
}

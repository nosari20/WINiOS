using System.Security.Cryptography;
using System.Text;

namespace IosDevSetup.Services;

/// <summary>
/// What the command-line client and the running app share: the pipe's name and the requests.
/// One request line per connection, tab-separated: "activate", "open\t&lt;folder&gt;" or
/// "run\t&lt;command&gt;\t&lt;folder&gt;\t&lt;wait 0|1&gt;". The app answers with "L\t&lt;output line&gt;" lines and
/// ends with "E\t&lt;exit code&gt;".
/// </summary>
public static class CommandChannel
{
    /// <summary>Commands the command line may run.</summary>
    public static readonly string[] Commands = ["build", "run", "test", "stop", "ipa", "clean"];

    /// <summary>
    /// iOSDevSetup.exe --help. Written for an AI agent or a script as much as for a person: an agent runs
    /// --help first, so everything it needs to drive the command line is here (docs/cli.md has the rest).
    /// At most 60 lines of 100 characters (DocsTests).
    /// </summary>
    public static readonly string Usage = """
        iOS Dev Setup: build, test and run iOS apps on an iPhone or iPad from Windows (xtool in WSL).

        Usage
          iOSDevSetup.exe <command> [--project <folder>] [--paths windows|wsl] [--no-wait]
          iOSDevSetup.exe <folder>      open the project in the window, print nothing

        The command runs in the iOS Dev Setup window (started if needed), as its toolbar would, on the
        project in the current folder, with the scheme chosen there (Debug or Release). Its output is
        printed here as it comes; the last line is the result. One command at a time.

        Commands (each returns when it has finished)
          build   Build the app. Errors: path/File.swift:12:5: error: message (warnings alike).
          run     Build, install and open the app on the device. Needs the device and an Apple ID.
          test    swift test in WSL (the package's test targets); failures name file and line.
          stop    Stop what is running (build, run, test). Never refused as busy.
          ipa     Build and write a signed .ipa to the project's xtool folder. Needs an Apple ID.
          clean   Delete the project's .build and xtool folders (no question asked).

        Options
          --project <folder>  The project (a folder with xtool.yml); default: the current folder.
                              /mnt/c/... paths are accepted.
          --paths wsl         Print paths as /mnt/c/... (for a tool in WSL); default: windows.
          --no-wait           Return once the command has started (exit code 0), without its output.

        Exit codes
          0  Succeeded.
          1  Failed; the last line says why. Compile errors, failed tests: fix them and run again.
             "Not signed in", "Device not ready": ask the user (see below).
          2  Not a project, or bad arguments: check --project and the spelling.
          3  The window didn't start: ask the user to look at iOS Dev Setup.
          4  Busy with another command: wait until it ends and run again, or run stop first.
          5  Didn't run: the output says why (for example a file open in the window can't be saved).

        Capturing the output (this is a windowed program, not a console one)
          Git Bash, WSL   iOSDevSetup.exe build              output and exit code as usual
          PowerShell      iOSDevSetup.exe build 2>&1 | Out-String
                          Always pipe it: a plain call can return before the end and print nothing.
          cmd             Not captured: use PowerShell or bash.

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
    /// <param name="ran">The command ran to an end (success or failure) rather than being refused.</param>
    public static int ExitCode(string command, bool ran, bool succeeded) =>
        command == "stop" ? 0 : !ran ? 5 : succeeded ? 0 : 1;
}

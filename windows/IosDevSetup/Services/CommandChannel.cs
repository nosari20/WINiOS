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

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
}

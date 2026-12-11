using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

/// <summary>The wsl.exe command line for a bash command.</summary>
public class WslArgsTests
{
    [Fact]
    public void Bash_runs_bash_directly_so_the_command_is_parsed_once()
    {
        // With "--", wsl.exe hands the rest of its command line to the default shell, which parses it once more
        // before bash -lc does: $VAR, `...` and \\ inside single-quoted values were expanded, run or halved.
        const string command = "printf '%s' '<string>$EMAIL</string>' 'a\\\\b' 'x`id`y'";

        var args = WslArgs.Bash("Ubuntu", command, @"C:\src\App", "root");

        Assert.Equal(["-d", "Ubuntu", "-u", "root", "--cd", @"C:\src\App", "-e", "bash", "-lc", command], args);
        Assert.DoesNotContain("--", args);
    }

    [Fact]
    public void Bash_leaves_out_user_and_folder_when_not_given() =>
        Assert.Equal(["-d", "Ubuntu", "-e", "bash", "-lc", "exec xtool"], WslArgs.Bash("Ubuntu", "exec xtool"));

    [Fact]
    public void A_folder_on_the_distro_share_is_given_as_its_linux_path() =>
        Assert.Equal("/root/App", WslArgs.Bash("Ubuntu", "pwd", @"\\wsl.localhost\Ubuntu\root\App")[3]);
}

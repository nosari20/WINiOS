using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class TerminalLaunchTests
{
    private const string Wt = @"C:\Apps\WindowsApps\wt.exe";
    private const string Pwsh = @"C:\Program Files\PowerShell\7\pwsh.exe";
    private const string WinPs = @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe";
    private const string Wsl = @"C:\Windows\System32\wsl.exe";
    private const string Tail = " -- env USBMUXD_SOCKET_ADDRESS=/var/run/usbmuxd bash -l";

    private static ShellPaths Paths(bool wt, bool pwsh) => new(wt ? Wt : null, pwsh ? Pwsh : null, WinPs, Wsl);

    private static (string FileName, string Arguments, string WorkingDirectory) Build(
        TerminalKind kind, string folder, bool wt, bool pwsh, string distro = "Ubuntu") =>
        TerminalLaunch.Build(kind, folder, distro, Paths(wt, pwsh));

    [Fact]
    public void Powershell_in_windows_terminal_uses_pwsh_when_present()
    {
        var r = Build(TerminalKind.PowerShell, @"C:\proj", wt: true, pwsh: true);

        Assert.Equal(Wt, r.FileName);
        Assert.Equal(@"-d ""C:\proj"" ""C:\Program Files\PowerShell\7\pwsh.exe"" -NoLogo", r.Arguments);
        Assert.Equal(@"C:\proj", r.WorkingDirectory);
    }

    [Fact]
    public void Powershell_in_windows_terminal_falls_back_to_windows_powershell()
    {
        var r = Build(TerminalKind.PowerShell, @"C:\proj", wt: true, pwsh: false);

        Assert.Equal(Wt, r.FileName);
        Assert.Equal(@"-d ""C:\proj"" """ + WinPs + @""" -NoLogo", r.Arguments);
    }

    [Theory]
    [InlineData(true, Pwsh)]
    [InlineData(false, WinPs)]
    public void Powershell_without_windows_terminal_starts_the_shell_itself(bool pwsh, string exe)
    {
        var r = Build(TerminalKind.PowerShell, @"C:\proj", wt: false, pwsh: pwsh);

        Assert.Equal(exe, r.FileName);
        Assert.Equal("-NoLogo", r.Arguments);
        Assert.Equal(@"C:\proj", r.WorkingDirectory);
    }

    [Fact]
    public void Bash_in_windows_terminal_runs_wsl_in_the_distro_and_folder()
    {
        var r = Build(TerminalKind.Bash, @"C:\proj", wt: true, pwsh: true, distro: "Ubuntu-24.04");

        Assert.Equal(Wt, r.FileName);
        Assert.Equal(@"-d ""C:\proj"" ""C:\Windows\System32\wsl.exe"" -d Ubuntu-24.04 --cd ""C:\proj""" + Tail, r.Arguments);
        Assert.Equal(@"C:\proj", r.WorkingDirectory);
    }

    [Fact]
    public void Bash_without_windows_terminal_starts_wsl_itself()
    {
        var r = Build(TerminalKind.Bash, @"C:\proj", wt: false, pwsh: false);

        Assert.Equal(Wsl, r.FileName);
        Assert.Equal(@"-d Ubuntu --cd ""C:\proj""" + Tail, r.Arguments);
        Assert.Equal(@"C:\proj", r.WorkingDirectory);
    }

    [Theory]
    [InlineData(TerminalKind.PowerShell, true, true)]
    [InlineData(TerminalKind.PowerShell, true, false)]
    [InlineData(TerminalKind.PowerShell, false, true)]
    [InlineData(TerminalKind.PowerShell, false, false)]
    [InlineData(TerminalKind.Bash, true, true)]
    [InlineData(TerminalKind.Bash, true, false)]
    [InlineData(TerminalKind.Bash, false, true)]
    [InlineData(TerminalKind.Bash, false, false)]
    public void The_program_to_start_is_always_an_absolute_path(TerminalKind kind, bool wt, bool pwsh)
    {
        var r = Build(kind, @"C:\proj", wt, pwsh);

        Assert.True(Path.IsPathRooted(r.FileName), r.FileName);
    }

    [Fact]
    public void A_folder_with_spaces_is_quoted()
    {
        var r = Build(TerminalKind.Bash, @"C:\My Projects\app", wt: true, pwsh: true);

        Assert.Equal(@"-d ""C:\My Projects\app"" ""C:\Windows\System32\wsl.exe"" -d Ubuntu --cd ""C:\My Projects\app""" + Tail, r.Arguments);
        Assert.Equal(@"C:\My Projects\app", r.WorkingDirectory);
    }

    [Theory]
    [InlineData(TerminalKind.PowerShell)]
    [InlineData(TerminalKind.Bash)]
    public void A_trailing_backslash_is_dropped_so_it_cannot_escape_the_quote(TerminalKind kind)
    {
        var r = Build(kind, @"C:\x y\", wt: true, pwsh: true);

        Assert.StartsWith(@"-d ""C:\x y"" ", r.Arguments);
        Assert.DoesNotContain(@"\""", r.Arguments);
        Assert.Equal(@"C:\x y", r.WorkingDirectory);
    }

    [Fact]
    public void A_drive_root_keeps_its_backslash_doubled_inside_quotes()
    {
        var r = Build(TerminalKind.PowerShell, @"C:\", wt: true, pwsh: true);

        Assert.StartsWith(@"-d ""C:\\"" ", r.Arguments);
        Assert.Equal(@"C:\", r.WorkingDirectory);
    }

    [Fact]
    public void A_semicolon_is_escaped_for_windows_terminal_only()
    {
        var wt = Build(TerminalKind.Bash, @"C:\a;b", wt: true, pwsh: true);
        var direct = Build(TerminalKind.Bash, @"C:\a;b", wt: false, pwsh: true);

        Assert.Equal(@"-d ""C:\a\;b"" ""C:\Windows\System32\wsl.exe"" -d Ubuntu --cd ""C:\a\;b""" + Tail, wt.Arguments);
        Assert.Equal(@"-d Ubuntu --cd ""C:\a;b""" + Tail, direct.Arguments);
        Assert.Equal(@"C:\a;b", wt.WorkingDirectory);
    }

    [Fact]
    public void Bash_on_a_wsl_share_project_starts_at_its_linux_path()
    {
        var folder = @"\\wsl.localhost\Ubuntu\root\proj";
        var wt = Build(TerminalKind.Bash, folder, wt: true, pwsh: true);
        var direct = Build(TerminalKind.Bash, folder, wt: false, pwsh: true);

        Assert.Equal(@"-d ""\\wsl.localhost\Ubuntu\root\proj"" ""C:\Windows\System32\wsl.exe"" -d Ubuntu --cd ""/root/proj""" + Tail, wt.Arguments);
        Assert.Equal(@"-d Ubuntu --cd ""/root/proj""" + Tail, direct.Arguments);
        Assert.Equal(folder, wt.WorkingDirectory);
    }

    [Fact]
    public void Bash_gets_the_bridge_and_a_login_shell()
    {
        var external = Build(TerminalKind.Bash, @"C:\proj", wt: false, pwsh: false);
        var inWt = Build(TerminalKind.Bash, @"C:\proj", wt: true, pwsh: false);
        var embedded = TerminalLaunch.BuildEmbedded(TerminalKind.Bash, @"C:\proj", "Ubuntu", Paths(true, true), @"C:\Users\x");

        foreach (var args in new[] { external.Arguments, inWt.Arguments, embedded.Arguments })
        {
            Assert.EndsWith(Tail, args);
            Assert.DoesNotContain(" -u ", args);
        }
    }

    [Fact]
    public void Embedded_powershell_starts_in_the_project()
    {
        var r = TerminalLaunch.BuildEmbedded(TerminalKind.PowerShell, @"C:\p\App", "Ubuntu", Paths(true, true), @"C:\Users\x");
        var noPwsh = TerminalLaunch.BuildEmbedded(TerminalKind.PowerShell, @"C:\p\App", "Ubuntu", Paths(true, false), @"C:\Users\x");

        Assert.Equal((Pwsh, "-NoLogo", @"C:\p\App"), r);
        Assert.Equal((WinPs, "-NoLogo", @"C:\p\App"), noPwsh);
    }

    [Fact]
    public void Embedded_without_project_starts_at_home()
    {
        var ps = TerminalLaunch.BuildEmbedded(TerminalKind.PowerShell, null, "Ubuntu", Paths(true, true), @"C:\Users\x");
        var bash = TerminalLaunch.BuildEmbedded(TerminalKind.Bash, null, "Ubuntu", Paths(true, true), @"C:\Users\x");

        Assert.Equal(@"C:\Users\x", ps.WorkingDirectory);
        Assert.Equal(Wsl, bash.FileName);
        Assert.Contains("--cd ~", bash.Arguments);
        Assert.Equal(@"C:\Users\x", bash.WorkingDirectory);
    }

    [Fact]
    public void Embedded_bash_works_from_home_on_windows()
    {
        var r = TerminalLaunch.BuildEmbedded(TerminalKind.Bash, @"\\wsl.localhost\Ubuntu\root\proj", "Ubuntu", Paths(true, true), @"C:\Users\x");

        Assert.Equal(@"C:\Users\x", r.WorkingDirectory);
        Assert.Equal(@"-d Ubuntu --cd ""/root/proj""" + Tail, r.Arguments);
    }
}

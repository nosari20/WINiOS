using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class TerminalLaunchTests
{
    [Fact]
    public void Powershell_in_windows_terminal_uses_pwsh_when_present()
    {
        var r = TerminalLaunch.Build(TerminalKind.PowerShell, @"C:\proj", "Ubuntu", windowsTerminal: true, pwsh: true);

        Assert.Equal("wt.exe", r.FileName);
        Assert.Equal(@"-d ""C:\proj"" pwsh.exe -NoLogo", r.Arguments);
        Assert.Equal(@"C:\proj", r.WorkingDirectory);
    }

    [Fact]
    public void Powershell_in_windows_terminal_falls_back_to_windows_powershell()
    {
        var r = TerminalLaunch.Build(TerminalKind.PowerShell, @"C:\proj", "Ubuntu", true, pwsh: false);

        Assert.Equal("wt.exe", r.FileName);
        Assert.Equal(@"-d ""C:\proj"" powershell.exe -NoLogo", r.Arguments);
    }

    [Theory]
    [InlineData(true, "pwsh.exe")]
    [InlineData(false, "powershell.exe")]
    public void Powershell_without_windows_terminal_starts_the_shell_itself(bool pwsh, string exe)
    {
        var r = TerminalLaunch.Build(TerminalKind.PowerShell, @"C:\proj", "Ubuntu", false, pwsh);

        Assert.Equal(exe, r.FileName);
        Assert.Equal("-NoLogo", r.Arguments);
        Assert.Equal(@"C:\proj", r.WorkingDirectory);
    }

    [Fact]
    public void Bash_in_windows_terminal_runs_wsl_in_the_distro_and_folder()
    {
        var r = TerminalLaunch.Build(TerminalKind.Bash, @"C:\proj", "Ubuntu-24.04", true, pwsh: true);

        Assert.Equal("wt.exe", r.FileName);
        Assert.Equal(@"-d ""C:\proj"" wsl.exe -d Ubuntu-24.04 --cd ""C:\proj""", r.Arguments);
        Assert.Equal(@"C:\proj", r.WorkingDirectory);
    }

    [Fact]
    public void Bash_without_windows_terminal_starts_wsl_itself()
    {
        var r = TerminalLaunch.Build(TerminalKind.Bash, @"C:\proj", "Ubuntu", false, pwsh: false);

        Assert.Equal("wsl.exe", r.FileName);
        Assert.Equal(@"-d Ubuntu --cd ""C:\proj""", r.Arguments);
        Assert.Equal(@"C:\proj", r.WorkingDirectory);
    }

    [Fact]
    public void A_folder_with_spaces_is_quoted()
    {
        var r = TerminalLaunch.Build(TerminalKind.Bash, @"C:\My Projects\app", "Ubuntu", true, true);

        Assert.Equal(@"-d ""C:\My Projects\app"" wsl.exe -d Ubuntu --cd ""C:\My Projects\app""", r.Arguments);
        Assert.Equal(@"C:\My Projects\app", r.WorkingDirectory);
    }

    [Theory]
    [InlineData(TerminalKind.PowerShell)]
    [InlineData(TerminalKind.Bash)]
    public void A_trailing_backslash_is_dropped_so_it_cannot_escape_the_quote(TerminalKind kind)
    {
        var r = TerminalLaunch.Build(kind, @"C:\x y\", "Ubuntu", true, true);

        Assert.StartsWith(@"-d ""C:\x y"" ", r.Arguments);
        Assert.DoesNotContain(@"\""", r.Arguments);
        Assert.Equal(@"C:\x y", r.WorkingDirectory);
    }

    [Fact]
    public void A_drive_root_keeps_its_backslash_doubled_inside_quotes()
    {
        var r = TerminalLaunch.Build(TerminalKind.PowerShell, @"C:\", "Ubuntu", true, true);

        Assert.StartsWith(@"-d ""C:\\"" ", r.Arguments);
        Assert.Equal(@"C:\", r.WorkingDirectory);
    }

    [Fact]
    public void A_semicolon_is_escaped_for_windows_terminal_only()
    {
        var wt = TerminalLaunch.Build(TerminalKind.Bash, @"C:\a;b", "Ubuntu", true, true);
        var direct = TerminalLaunch.Build(TerminalKind.Bash, @"C:\a;b", "Ubuntu", false, true);

        Assert.Equal(@"-d ""C:\a\;b"" wsl.exe -d Ubuntu --cd ""C:\a\;b""", wt.Arguments);
        Assert.Equal(@"-d Ubuntu --cd ""C:\a;b""", direct.Arguments);
        Assert.Equal(@"C:\a;b", wt.WorkingDirectory);
    }

    [Fact]
    public void Bash_on_a_wsl_share_project_starts_at_its_linux_path()
    {
        var folder = @"\\wsl.localhost\Ubuntu\root\proj";
        var wt = TerminalLaunch.Build(TerminalKind.Bash, folder, "Ubuntu", true, true);
        var direct = TerminalLaunch.Build(TerminalKind.Bash, folder, "Ubuntu", false, true);

        Assert.Equal(@"-d ""\\wsl.localhost\Ubuntu\root\proj"" wsl.exe -d Ubuntu --cd ""/root/proj""", wt.Arguments);
        Assert.Equal(@"-d Ubuntu --cd ""/root/proj""", direct.Arguments);
        Assert.Equal(folder, wt.WorkingDirectory);
    }
}

using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class ShellPathsTests
{
    private const string Local = @"C:\U\AppData\Local";
    private const string Alias = @"C:\U\AppData\Local\Microsoft\WindowsApps\wt.exe";

    [Fact]
    public void Wsl_and_powershell_come_from_system32()
    {
        var p = ShellPaths.Resolve(@"C:\Windows", Local, "", null, _ => false);

        Assert.Equal(@"C:\Windows\System32\wsl.exe", p.Wsl);
        Assert.Equal(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", p.PowerShell);
    }

    [Fact]
    public void Wt_prefers_the_windowsapps_alias()
    {
        var p = ShellPaths.Resolve(@"C:\Windows", Local, @"C:\tools", null, f => f == Alias || f == @"C:\tools\wt.exe");

        Assert.Equal(Alias, p.Wt);
    }

    [Fact]
    public void Wt_falls_back_to_an_absolute_path_entry()
    {
        var p = ShellPaths.Resolve(@"C:\Windows", Local, @"C:\tools", null, f => f == @"C:\tools\wt.exe");

        Assert.Equal(@"C:\tools\wt.exe", p.Wt);
    }

    [Fact]
    public void Empty_localappdata_never_gives_a_relative_wt()
    {
        var p = ShellPaths.Resolve(@"C:\Windows", "", "", null, _ => true);

        Assert.Null(p.Wt);
    }

    [Fact]
    public void Path_skips_relative_empty_and_project_entries()
    {
        var p = ShellPaths.Resolve(@"C:\Windows", Local, @".;;C:\proj;C:\tools", @"C:\proj", _ => true);

        Assert.Equal(@"C:\tools\pwsh.exe", p.Pwsh);
    }

    [Fact]
    public void Every_resolved_path_is_rooted()
    {
        foreach (var (root, local, path, project) in new[]
        {
            (@"C:\Windows", Local, @"C:\tools", (string?)@"C:\proj"),
            (@"C:\Windows", "", @"rel;C:\tools", null),
            (@"C:\Windows", "rel", @"..\x;C:\tools", @"C:\proj"),
            (@"C:\Windows", null!, null!, null),
        })
        {
            var p = ShellPaths.Resolve(root, local, path, project, _ => true);

            foreach (var x in new[] { p.Wt, p.Pwsh, p.PowerShell, p.Wsl })
                if (x != null) Assert.True(Path.IsPathRooted(x), x);
        }
    }

    [Fact]
    public void Current_matches_the_system_programs()
    {
        var p = ShellPaths.Current(null);

        Assert.Equal(SystemPrograms.PowerShell, p.PowerShell, ignoreCase: true);
        Assert.Equal(SystemPrograms.WslExe, p.Wsl, ignoreCase: true);
    }
}

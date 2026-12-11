using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public class SystemProgramsTests
{
    [Fact]
    public void Wsl_exe_is_an_absolute_system_path()
    {
        Assert.True(Path.IsPathRooted(SystemPrograms.WslExe));
        Assert.EndsWith(@"\System32\wsl.exe", SystemPrograms.WslExe, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Cmd_is_an_absolute_system_path()
    {
        Assert.True(Path.IsPathRooted(SystemPrograms.Cmd));
        Assert.EndsWith(@"\System32\cmd.exe", SystemPrograms.Cmd, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PowerShell_is_the_absolute_windows_powershell_path()
    {
        Assert.True(Path.IsPathRooted(SystemPrograms.PowerShell));
        Assert.EndsWith(@"\System32\WindowsPowerShell\v1.0\powershell.exe", SystemPrograms.PowerShell, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Explorer_is_an_absolute_path_in_the_windows_folder()
    {
        Assert.True(Path.IsPathRooted(SystemPrograms.Explorer));
        Assert.EndsWith(@"\explorer.exe", SystemPrograms.Explorer, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("System32", SystemPrograms.Explorer, StringComparison.OrdinalIgnoreCase);
    }
}

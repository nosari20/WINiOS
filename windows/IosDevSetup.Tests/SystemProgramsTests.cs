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
}

using System.Net;
using System.Net.Sockets;
using IosDevSetup.Services.Screen;
using Xunit;

namespace IosDevSetup.Tests;

public class ScreenSupportTests
{
    [Theory]
    [InlineData("27.0.1", true)]
    [InlineData("27", true)]
    [InlineData("28.1", true)]
    [InlineData("26.4", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("abc", false)]
    public void Ios_27_and_later_are_supported(string? os, bool expected) =>
        Assert.Equal(expected, ScreenSupport.IosSupports(os));

    [Theory]
    [InlineData("27.0", null, true)]
    [InlineData("27.0", true, true)]
    [InlineData("27.0", false, false)]
    [InlineData("26.4", null, false)]
    [InlineData("26.4", true, false)]
    [InlineData(null, null, false)]
    public void Remote_mode_needs_ios_27_and_no_known_hevc_gap(string? os, bool? hevc, bool expected) =>
        Assert.Equal(expected, ScreenSupport.RemoteMode(os, hevc));

    [Fact]
    public void Passwords_are_random_and_plain()
    {
        var a = ScreenSupport.NewPassword();
        var b = ScreenSupport.NewPassword();
        Assert.Equal(24, a.Length);
        Assert.All(a, c => Assert.True(char.IsAsciiLetterOrDigit(c)));
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Command_execs_the_script_quoted()
    {
        Assert.Equal("exec bash '/mnt/c/x y/device-tools.sh' screen 8765 'pw'",
            ScreenSupport.Command("/mnt/c/x y/device-tools.sh", 8765, "pw", null));
        Assert.Equal("exec bash '/mnt/c/x y/device-tools.sh' screen 8765 'pw' '00-1'",
            ScreenSupport.Command("/mnt/c/x y/device-tools.sh", 8765, "pw", "00-1"));
    }

    [Fact]
    public void Auth_header_is_basic() =>
        Assert.Equal("Basic " + Convert.ToBase64String("screen:pw"u8), ScreenSupport.AuthHeader("pw"));

    [Fact]
    public void Clean_line_hides_the_password()
    {
        Assert.Equal("Open http://127.0.0.1:8765/ pw=•••",
            ScreenSupport.CleanLine("2026-12-11 06:51:45 HOST pymobiledevice3.remote.core_device.screen_stream[601862] INFO Open http://127.0.0.1:8765/ pw=abc", "abc"));
        Assert.Null(ScreenSupport.CleanLine("   ", "abc"));
    }

    [Fact]
    public void Mount_line_means_preparing()
    {
        Assert.True(ScreenSupport.IsPreparing("Mounting the developer disk image (once per device restart)..."));
        Assert.False(ScreenSupport.IsPreparing("Open http://127.0.0.1:8765/"));
    }

    [Fact]
    public void Only_pymobiledevice3_log_lines_count_as_the_server_speaking()
    {
        // serve-web's own lines keep the log prefix; the script tidies the mount's output and echoes its own.
        Assert.True(ScreenSupport.IsServerLog("2026-12-11 06:51:45 HOST pymobiledevice3.remote.core_device.screen_stream[601862] INFO Open http://127.0.0.1:8765/"));
        Assert.True(ScreenSupport.IsServerLog("2026-12-11 06:51:45,120 HOST asyncio[601862] ERROR address already in use"));
        Assert.False(ScreenSupport.IsServerLog("Mounting the developer disk image (once per device restart)..."));
        Assert.False(ScreenSupport.IsServerLog("DeveloperDiskImage mounted successfully"));
        Assert.False(ScreenSupport.IsServerLog(""));
    }

    [Fact]
    public void Free_port_is_usable()
    {
        var port = ScreenSupport.FreeLoopbackPort();
        Assert.InRange(port, 1024, 65535);
        var l = new TcpListener(IPAddress.Loopback, port);
        l.Start();
        l.Stop();
    }

    [Fact]
    public void Command_quotes_apostrophes()
    {
        Assert.Equal("exec bash '/mnt/c/O'\\''x/s.sh' screen 8765 'pw'",
            ScreenSupport.Command("/mnt/c/O'x/s.sh", 8765, "pw", null));
    }
}

using IosDevSetup.Services;
using IosDevSetup.Services.Terminal;
using Xunit;

namespace IosDevSetup.Tests;

public class TerminalRecoveryTests
{
    static readonly DateTime Now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Renderer_loss_reloads_the_page() =>
        Assert.Equal(TerminalRecovery.ReloadPage, TerminalRecoveryPolicy.Decide(WebViewProcessFailure.RenderProcessExited, false, null, Now));

    [Fact]
    public void Browser_loss_or_a_missing_core_gets_a_new_view()
    {
        Assert.Equal(TerminalRecovery.NewView, TerminalRecoveryPolicy.Decide(WebViewProcessFailure.BrowserProcessExited, false, null, Now));
        Assert.Equal(TerminalRecovery.NewView, TerminalRecoveryPolicy.Decide(WebViewProcessFailure.UtilityProcessExited, true, null, Now));
    }

    [Fact]
    public void Helper_process_failures_are_ignored() =>
        Assert.Equal(TerminalRecovery.Ignore, TerminalRecoveryPolicy.Decide(WebViewProcessFailure.GpuProcessExited, false, null, Now));

    [Fact]
    public void A_second_failure_within_ten_seconds_gives_up()
    {
        Assert.Equal(TerminalRecovery.GiveUp, TerminalRecoveryPolicy.Decide(WebViewProcessFailure.BrowserProcessExited, true, Now.AddSeconds(-9), Now));
        Assert.Equal(TerminalRecovery.GiveUp, TerminalRecoveryPolicy.Decide(WebViewProcessFailure.RenderProcessExited, false, Now.AddSeconds(-1), Now));
        Assert.Equal(TerminalRecovery.NewView, TerminalRecoveryPolicy.Decide(WebViewProcessFailure.BrowserProcessExited, true, Now.AddSeconds(-11), Now));
    }

    [Fact]
    public void Ignored_failures_are_ignored_even_after_a_recent_restart() =>
        Assert.Equal(TerminalRecovery.Ignore, TerminalRecoveryPolicy.Decide(WebViewProcessFailure.GpuProcessExited, false, Now.AddSeconds(-1), Now));
}

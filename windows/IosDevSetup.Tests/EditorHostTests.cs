using IosDevSetup.Services;
using Xunit;

namespace IosDevSetup.Tests;

public sealed class EditorHostTests
{
    [Fact]
    public void The_page_host_never_waits_on_DNS()
    {
        // WebView2 serves the host from a folder, but Chromium still asks the system resolver for it and waits
        // up to 2 s for a ".local" name: the rule fails that lookup at once.
        Assert.Contains("--host-resolver-rules=\"MAP editor.iosdevsetup.local ~NOTFOUND\"", EditorHost.BrowserArguments);
    }

    [Fact]
    public void The_editor_draws_without_the_GPU()
    {
        // The GPU process alone is about 68 MB; drawn in software the editor stays within its 150 MB budget.
        Assert.Contains("--disable-gpu", EditorHost.BrowserArguments.Split(' '));
    }

    [Theory]
    [InlineData("--disable-background-timer-throttling")]
    [InlineData("--disable-renderer-backgrounding")]
    [InlineData("--disable-backgrounding-occluded-windows")]
    public void A_hidden_page_keeps_its_timers(string flag)
    {
        // The terminal page parses output and acknowledges it on timers: throttled while the panel is hidden or
        // the window minimised, it would stall the shells (a build in a hidden terminal) behind flow control.
        Assert.Contains(flag, EditorHost.BrowserArguments.Split(' '));
    }

    // WebView2 restarts its GPU, network and storage helpers by itself, and a busy page may answer again:
    // only the browser or the page's own process ending loses the page, and its unsaved text with it.
    [Theory]
    [InlineData(WebViewProcessFailure.BrowserProcessExited, true)]
    [InlineData(WebViewProcessFailure.RenderProcessExited, true)]
    [InlineData(WebViewProcessFailure.RenderProcessUnresponsive, false)]
    [InlineData(WebViewProcessFailure.FrameRenderProcessExited, false)]
    [InlineData(WebViewProcessFailure.UtilityProcessExited, false)]
    [InlineData(WebViewProcessFailure.GpuProcessExited, false)]
    [InlineData(WebViewProcessFailure.UnknownProcessExited, false)]
    public void Only_the_browser_or_the_page_ending_loses_the_page(WebViewProcessFailure kind, bool lost) =>
        Assert.Equal(lost, EditorHost.LosesPage(kind));

    // Values of COREWEBVIEW2_PROCESS_FAILED_KIND in WebView2.h: the bridge casts the WebView2 enum to this one.
    [Fact]
    public void Process_failure_values_match_WebView2()
    {
        Assert.Equal(0, (int)WebViewProcessFailure.BrowserProcessExited);
        Assert.Equal(1, (int)WebViewProcessFailure.RenderProcessExited);
        Assert.Equal(2, (int)WebViewProcessFailure.RenderProcessUnresponsive);
        Assert.Equal(4, (int)WebViewProcessFailure.UtilityProcessExited);
        Assert.Equal(6, (int)WebViewProcessFailure.GpuProcessExited);
        Assert.Equal(9, (int)WebViewProcessFailure.UnknownProcessExited);
    }

    [Fact]
    public void The_page_is_editor_html_on_the_host()
    {
        Assert.Equal("editor.iosdevsetup.local", EditorHost.Name);
        Assert.Equal("https://editor.iosdevsetup.local/editor.html", EditorHost.PageUrl);
    }
}

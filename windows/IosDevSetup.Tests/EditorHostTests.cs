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

    [Fact]
    public void The_page_is_editor_html_on_the_host()
    {
        Assert.Equal("editor.iosdevsetup.local", EditorHost.Name);
        Assert.Equal("https://editor.iosdevsetup.local/editor.html", EditorHost.PageUrl);
    }
}

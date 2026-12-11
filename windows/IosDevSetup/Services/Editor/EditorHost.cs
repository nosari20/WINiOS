namespace IosDevSetup.Services;

/// <summary>Where the editor page lives: a host name WebView2 serves from the extracted assets folder.</summary>
public static class EditorHost
{
    public const string Name = "editor.iosdevsetup.local";
    public const string Origin = "https://" + Name;
    public const string PageUrl = Origin + "/editor.html";
    public const string TerminalPageUrl = Origin + "/terminal/terminal.html";

    /// <summary>
    /// Whether a WebView2 process failure took the page, and the unsaved text it holds, with it. WebView2
    /// restarts its GPU, utility (network, storage) and other helper processes by itself, and a page that
    /// stopped answering may answer again: only the browser process or the page's own renderer ending loses it.
    /// </summary>
    public static bool LosesPage(WebViewProcessFailure kind) =>
        kind is WebViewProcessFailure.BrowserProcessExited or WebViewProcessFailure.RenderProcessExited;

    /// <summary>
    /// How WebView2 starts, for the editor and the terminal page alike (they share one environment, whose options
    /// must be identical):
    /// - Chromium asks the system resolver for the host even though WebView2 answers its requests from a folder,
    ///   and holds the page's files until the lookup ends: about 2 s for a ".local" name. Failing the lookup at
    ///   once keeps the first open fast; nothing for this host ever goes to the network.
    /// - No GPU process (about 68 MB): the editor is text in the page, minimap off, and draws fine in software.
    /// - No throttling of hidden pages: the terminal page parses shell output and acknowledges it on timers; slowed
    ///   down while the panel is hidden or the window minimised, it would stall the shells behind flow control.
    /// </summary>
    public const string BrowserArguments = "--host-resolver-rules=\"MAP " + Name + " ~NOTFOUND\" --disable-gpu" +
        " --disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows";
}

/// <summary>WebView2's COREWEBVIEW2_PROCESS_FAILED_KIND with the same values: the bridge casts its enum to this
/// one, which the tests can use without WebView2.</summary>
public enum WebViewProcessFailure
{
    BrowserProcessExited = 0,
    RenderProcessExited = 1,
    RenderProcessUnresponsive = 2,
    FrameRenderProcessExited = 3,
    UtilityProcessExited = 4,
    SandboxHelperProcessExited = 5,
    GpuProcessExited = 6,
    PpapiPluginProcessExited = 7,
    PpapiBrokerProcessExited = 8,
    UnknownProcessExited = 9,
}

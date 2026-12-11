namespace IosDevSetup.Services.Terminal;

public enum TerminalRecovery { Ignore, ReloadPage, NewView, GiveUp }

/// <summary>What the terminal view does when WebView2 reports a failed process. Pure, so it can be tested.</summary>
public static class TerminalRecoveryPolicy
{
    public static readonly TimeSpan MinGap = TimeSpan.FromSeconds(10);

    /// <param name="coreGone">The control's CoreWebView2 is null (WebView2 dropped it).</param>
    /// <param name="lastRestartUtc">When the view last reloaded or was replaced automatically, if ever.</param>
    public static TerminalRecovery Decide(WebViewProcessFailure kind, bool coreGone, DateTime? lastRestartUtc, DateTime nowUtc)
    {
        var browserLost = coreGone || kind == WebViewProcessFailure.BrowserProcessExited;
        if (!browserLost && !EditorHost.LosesPage(kind)) return TerminalRecovery.Ignore;
        if (lastRestartUtc is { } last && nowUtc - last < MinGap) return TerminalRecovery.GiveUp; // a crash loop
        return browserLost ? TerminalRecovery.NewView : TerminalRecovery.ReloadPage;
    }
}

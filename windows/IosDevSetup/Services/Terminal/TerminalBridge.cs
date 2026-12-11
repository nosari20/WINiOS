using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace IosDevSetup.Services.Terminal;

/// <summary>
/// The WebView2 control that shows the terminal page, locked down like <see cref="EditorBridge"/>: it only ever shows
/// terminal.html from the editor's unpacked assets (no other page, window, download, permission or browser shortcut),
/// and takes messages only from that page. Shares the editor's browser process (same user data folder and options).
/// </summary>
public sealed class TerminalBridge
{
    private const string Host = EditorHost.Name;
    private const string PageUrl = EditorHost.TerminalPageUrl;

    private readonly WebView2 _view;
    private readonly List<string> _pending = [];
    private bool _loaded;
    private bool _detached;

    public TerminalBridge(WebView2 view) => _view = view;

    public event EventHandler<TerminalEvent>? Received;

    /// <summary>The page's process ended (crash, out of memory): what it showed is gone.</summary>
    public event EventHandler<(WebViewProcessFailure Kind, bool CoreGone)>? Failed;

    /// <summary>Starts WebView2 and loads the page. False when the WebView2 runtime is missing.</summary>
    public async Task<bool> StartAsync(string assetsFolder, string userDataFolder)
    {
        try
        {
            Directory.CreateDirectory(userDataFolder);
            var options = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = EditorHost.BrowserArguments };
            var environment = await CoreWebView2Environment.CreateWithOptionsAsync(null, userDataFolder, options);
            await _view.EnsureCoreWebView2Async(environment);
        }
        catch (Exception e) when (e is COMException or FileNotFoundException)  // no WebView2 runtime
        {
            return false;
        }

        if (_view.CoreWebView2 is not { } core) return false;
        var settings = core.Settings;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;   // the page draws its own Copy / Paste / Clear menu
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.IsWebMessageEnabled = true;
#if DEBUG
        settings.AreDevToolsEnabled = true;
#else
        settings.AreDevToolsEnabled = false;
#endif
        core.SetVirtualHostNameToFolderMapping(Host, assetsFolder, CoreWebView2HostResourceAccessKind.Deny);
        core.NavigationStarting += (_, e) => { if (e.Uri != PageUrl) e.Cancel = true; };
        core.FrameNavigationStarting += (_, e) => e.Cancel = true;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.DownloadStarting += (_, e) => { e.Cancel = true; e.Handled = true; };
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.NavigationCompleted += (_, e) =>
        {
            if (_detached || !e.IsSuccess) return;
            _loaded = true;
            foreach (var json in _pending) core.PostWebMessageAsJson(json);
            _pending.Clear();
        };
        core.WebMessageReceived += (_, e) =>
        {
            if (_detached || !IsFromPage(e.Source)) return;
            if (TerminalProtocol.Parse(e.WebMessageAsJson) is not { } message) return;
            Received?.Invoke(this, message);
        };
        core.ProcessFailed += (_, e) =>
        {
            if (_detached) return;
            var kind = (WebViewProcessFailure)(int)e.ProcessFailedKind;
            var gone = _view.CoreWebView2 is null;
            if (!gone && !EditorHost.LosesPage(kind)) return;
            _loaded = false;
            Failed?.Invoke(this, (kind, gone));
        };
        core.Navigate(PageUrl);
        return true;
    }

    private static bool IsFromPage(string source) =>
        Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        string.Equals(uri.Host, Host, StringComparison.OrdinalIgnoreCase) && uri.IsDefaultPort;

    /// <summary>Sends a message to the page; kept until the page has loaded.</summary>
    public void Post(string json)
    {
        if (_loaded && _view.CoreWebView2 is { } core) core.PostWebMessageAsJson(json);
        else _pending.Add(json);
    }

    /// <summary>Loads the page again (after its process ended); messages posted meanwhile wait for it. False when
    /// WebView2 can't be used any more (its browser process ended).</summary>
    public bool Reload()
    {
        _loaded = false;
        _pending.Clear();
        try
        {
            if (_view.CoreWebView2 is not { } core) return false;
            core.Navigate(PageUrl);
            return true;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or ObjectDisposedException or NullReferenceException)
        {
            return false;
        }
    }

    /// <summary>Stops listening: the control it was made for is being replaced.</summary>
    public void Detach() { _detached = true; _pending.Clear(); }

    public void Focus() => _view.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
}

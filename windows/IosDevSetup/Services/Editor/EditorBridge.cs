using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace IosDevSetup.Services;

/// <summary>
/// The WebView2 control that shows the editor page, locked down: it only ever shows editor.html from the
/// unpacked assets (no other page, window, download, permission or browser shortcut), and it only takes
/// messages from that page. File text goes back and forth in messages (<see cref="EditorProtocol"/>).
/// </summary>
public sealed class EditorBridge
{
    public const string Host = EditorHost.Name;
    private const string PageUrl = EditorHost.PageUrl;

    private readonly WebView2 _view;
    private readonly List<string> _pending = [];
    private bool _loaded;

    public EditorBridge(WebView2 view) => _view = view;

    /// <summary>The page has loaded Monaco and applied <see cref="EditorProtocol.Init"/>.</summary>
    public bool IsReady { get; private set; }

    public event EventHandler<EditorEvent>? Received;

    /// <summary>The page's process ended (crash, out of memory): what it held is gone.</summary>
    public event EventHandler? Failed;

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

        var core = _view.CoreWebView2;
        var settings = core.Settings;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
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
            if (!e.IsSuccess) return;
            _loaded = true;
            foreach (var json in _pending) core.PostWebMessageAsJson(json);
            _pending.Clear();
        };
        core.WebMessageReceived += (_, e) =>
        {
            if (!IsFromPage(e.Source)) return;
            if (EditorProtocol.Parse(e.WebMessageAsJson) is not { } message) return;
            if (message is EditorEvent.Ready) IsReady = true;
            Received?.Invoke(this, message);
        };
        core.ProcessFailed += (_, e) =>
        {
            if (!EditorHost.LosesPage((WebViewProcessFailure)(int)e.ProcessFailedKind)) return;
            IsReady = false;
            _loaded = false;
            Failed?.Invoke(this, EventArgs.Empty);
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

    /// <summary>Puts the keyboard focus in the editor.</summary>
    public void Focus() => _view.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);

#if DEBUG
    /// <summary>Runs script in the page (checks only, with IOSDEVSETUP_EDITOR_TEST=1).</summary>
    public async Task<string> EvalAsync(string script) =>
        _view.CoreWebView2 is { } core ? await core.ExecuteScriptAsync(script) : "not started";
#endif
}

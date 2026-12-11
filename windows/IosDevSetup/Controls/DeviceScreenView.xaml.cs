using System.Runtime.InteropServices;
using IosDevSetup.Services;
using IosDevSetup.Services.Screen;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace IosDevSetup.Controls;

/// <summary>
/// The device's screen, live, with Home, Lock and a screenshot: the screen page (Screen\screen.*) in a WebView2,
/// served from the app at the shared screen server's origin. While <see cref="Active"/> (the host sets it from being
/// on screen) it holds the server and shows the page; otherwise it holds nothing and shows about:blank, so the
/// decoder stops. The WebView2 is locked down like the editor's: only the page or about:blank, and messages only
/// from the page's origin.
/// </summary>
public sealed partial class DeviceScreenView : UserControl
{
    private const string NoDevice = "No device";
    private const string OldIos = "Device needs iOS 27 or later";
    private const string Preparing = "Preparing the device…";
    private const string Starting = "Starting…";
    private const string NoHevc = "This PC can't decode the stream (HEVC)";
    private const string Offline = "Device offline";
    private const string Blank = "about:blank";

    private static readonly Action<string> Log = Output.To(Output.Screen);

    /// <summary>One browser for every screen view (same folder, same options).</summary>
    private static Task<CoreWebView2Environment>? _environment;

    private bool _active;
    private IDisposable? _hold;        // on the shared server: while active and the device can show its screen
    private Task<bool>? _start;        // WebView2 starting, then whether it did
    private int _port;                 // the server port the page is shown for; 0 when there is no page
    private int _shows;                // counts page loads and leaves: a load overtaken while WebView2 starts stops
    private string? _filter;           // the resource filter added for that port
    private bool _navigated;           // the page was asked for since the last about:blank
    private bool _pageReady;           // the page said ready and got init
    private bool _playing;
    private string? _viewProblem;      // why the WebView2 can't show the page
    private bool _viewGone;            // ... for the rest of the session

    public DeviceScreenView()
    {
        InitializeComponent();
        var queue = DispatcherQueue;
        AppState.Current.StatusChanged += (_, _) => { if (_active) Update(); };
        ScreenServer.Shared.Changed += _ => queue.TryEnqueue(OnServer);
        ActualThemeChanged += (_, _) => { if (_pageReady) SendInit(); };
        Unloaded += (_, _) => Active = false;
    }

    /// <summary>On screen: hold the server and show the picture. Set by the host; leaving the tree clears it.</summary>
    public bool Active
    {
        get => _active;
        set
        {
            if (_active == value) return;
            _active = value;
            if (!value && !_viewGone) _viewProblem = null;
            Update();
        }
    }

    /// <summary>False once a page found this PC can't decode HEVC (for the rest of the session), true once one
    /// played, null before either.</summary>
    public static bool? HevcSupported { get; private set; }

    /// <summary>The page found this PC can't decode the stream.</summary>
    public event Action? HevcUnsupported;

    /// <summary>Runs an app command for a shortcut pressed in the picture; true when handled.</summary>
    public Func<string, bool>? RunCommand { get; set; }

    /// <summary>Shows the "Open in its own window" button, which runs <c>screen-window</c>. Off by default.</summary>
    public bool CanPopOut
    {
        get => PopOutButton.Visibility == Visibility.Visible;
        set => PopOutButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The app's shortcuts (the host's <c>Keybindings.ForScreen()</c>): pressed in the picture, they run
    /// the app command instead of reaching the device. A change applies at the next page load.</summary>
    public IReadOnlyList<(DomChord Chord, string Command)> Keys { get; set; } = [];

    // ------------------------------------------------------------------ holding the server

    /// <summary>Holds the server when active and the device can show its screen; lets it go otherwise.</summary>
    private void Update()
    {
        var problem = _active ? Problem() : null;
        if (!_active || problem != null)
        {
            LeavePage();
            _hold?.Dispose();
            _hold = null;
            Show(problem ?? "", busy: false);
            return;
        }
        _hold ??= ScreenServer.Shared.Acquire();
        OnServer();
    }

    private string? Problem()
    {
        var s = AppState.Current.Status;
        if (s is not { DeviceReady: true, DeviceUdid.Length: > 0 }) return NoDevice;
        if (!ScreenSupport.IosSupports(s.DeviceOs)) return OldIos;
        if (HevcSupported == false) return NoHevc;
        return _viewProblem;
    }

    /// <summary>Follows the server: the page once it is ready, what it is doing until then.</summary>
    private void OnServer()
    {
        if (!_active || _hold == null) return;
        var s = ScreenServer.Shared.State;
        switch (s.Kind)
        {
            case ScreenServerKind.Ready:
                if (s.Port != _port) _ = ShowPageAsync(s.Port);
                break;
            case ScreenServerKind.Preparing:
                LeavePage();
                Show(Preparing, busy: true);
                break;
            case ScreenServerKind.Starting:
                LeavePage();
                Show(Starting, busy: true);
                break;
            default:    // Failed, or stopped for the app's exit
                LeavePage();
                Show(s.Message ?? "", busy: false);
                break;
        }
    }

    // ------------------------------------------------------------------ the page

    private static string PageUrl(int port) => $"http://127.0.0.1:{port}/app/screen.html";

    private async Task ShowPageAsync(int port)
    {
        var show = ++_shows;
        _port = port;
        ResetPage();
        Show(Starting, busy: true);
        if (!await (_start ??= StartAsync()))
        {
            _viewProblem ??= "The device screen needs the WebView2 runtime.";
            _viewGone = true;
            Update();
            return;
        }
        if (show != _shows || !_active) return;  // left, or loaded again, while WebView2 started
        try
        {
            var core = View.CoreWebView2;
            if (_filter != null) core.RemoveWebResourceRequestedFilter(_filter, CoreWebView2WebResourceContext.All);
            _filter = $"http://127.0.0.1:{port}/app/*";
            core.AddWebResourceRequestedFilter(_filter, CoreWebView2WebResourceContext.All);
            _navigated = true;
            core.Navigate(PageUrl(port));
        }
        catch (COMException e)
        {
            _viewProblem = "The device screen stopped: " + e.Message;
            _viewGone = true;
            Update();
        }
    }

    /// <summary>Leaves the page (about:blank), so it stops decoding and lets go of keys.</summary>
    private void LeavePage()
    {
        _shows++;
        _port = 0;
        ResetPage();
        if (!_navigated || View.CoreWebView2 is not { } core) return;
        _navigated = false;
        try { core.Navigate(Blank); }
        catch (COMException) { }   // the browser is gone: nothing is shown anyway
    }

    private void ResetPage()
    {
        _pageReady = false;
        _playing = false;
        KeyboardBadge.Visibility = Visibility.Collapsed;
        UpdateButtons();
    }

    private async Task<bool> StartAsync()
    {
        try
        {
            await View.EnsureCoreWebView2Async(await (_environment ??= CreateEnvironmentAsync()));
        }
        catch (Exception e) when (e is COMException or FileNotFoundException or IOException or UnauthorizedAccessException)
        {
            return false;   // no WebView2 runtime, or no data folder
        }

        var core = View.CoreWebView2;
        var settings = core.Settings;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsPinchZoomEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.IsWebMessageEnabled = true;
#if DEBUG
        settings.AreDevToolsEnabled = true;
#else
        settings.AreDevToolsEnabled = false;
#endif
        core.NavigationStarting += (_, e) => { if (e.Uri != Blank && (_port == 0 || e.Uri != PageUrl(_port))) e.Cancel = true; };
        core.FrameNavigationStarting += (_, e) => e.Cancel = true;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.DownloadStarting += (_, e) => { e.Cancel = true; e.Handled = true; };
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.BasicAuthenticationRequested += (_, e) => e.Cancel = true;   // a refused password never prompts
        core.WebResourceRequested += OnResource;
        core.WebMessageReceived += OnMessage;
        core.ProcessFailed += OnProcessFailed;
        return true;
    }

    // Its own folder, and the GPU on: the page decodes HEVC in hardware.
    private static async Task<CoreWebView2Environment> CreateEnvironmentAsync()
    {
        var folder = Path.Combine(AppSettings.DataDir, "screen-webview");
        Directory.CreateDirectory(folder);
        return await CoreWebView2Environment.CreateWithOptionsAsync(null, folder, new CoreWebView2EnvironmentOptions());
    }

    /// <summary>The page's own files, from the app; anything else under /app/ is not found.</summary>
    private void OnResource(CoreWebView2 sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var environment = sender.Environment;
        byte[]? bytes = null;
        string? type = null;
        if (Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri) && ScreenAssets.Resolve(uri, _port) is { } file
            && ScreenAssets.Open(file.Resource) is { } stream)
        {
            using (stream)
            using (var copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                bytes = copy.ToArray();
            }
            type = file.ContentType;
        }
        e.Response = bytes == null
            ? environment.CreateWebResourceResponse(null, 404, "Not Found", "Content-Type: text/plain")
            : environment.CreateWebResourceResponse(new MemoryStream(bytes).AsRandomAccessStream(), 200, "OK",
                $"Content-Type: {type}\r\nCache-Control: no-store");
    }

    private static bool IsFromPage(string source, int port) =>
        port != 0 && Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp &&
        uri.Host == "127.0.0.1" && uri.Port == port;

    private void OnMessage(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!IsFromPage(e.Source, _port)) return;
        switch (ScreenProtocol.Parse(e.WebMessageAsJson))
        {
            case ScreenEvent.Ready:
                SendInit();
                break;
            case ScreenEvent.StateChanged state:
                OnPageState(state.Kind, state.Text);
                break;
            case ScreenEvent.KeyboardChanged keyboard:
                KeyboardBadge.Visibility = keyboard.On ? Visibility.Visible : Visibility.Collapsed;
                break;
            case ScreenEvent.Shot shot:
                _ = SaveShotAsync(shot.Png);
                break;
            case ScreenEvent.Key key:
                RunCommand?.Invoke(key.Command);   // the app's command path decides what it is
                break;
        }
    }

    /// <summary>The server's password, the theme and the app's shortcuts, for the page shown now.</summary>
    private void SendInit()
    {
        var s = ScreenServer.Shared.State;
        if (s.Kind != ScreenServerKind.Ready || s.Port != _port || View.CoreWebView2 is not { } core) return;
        var theme = ActualTheme == ElementTheme.Light ? "light" : "dark";
        core.PostWebMessageAsJson(ScreenProtocol.Init(s.Password, theme, Keys));
        _pageReady = true;
        UpdateButtons();
    }

    private void OnPageState(string kind, string? text)
    {
        _playing = kind == "playing";
        UpdateButtons();
        switch (kind)
        {
            case "playing":
                HevcSupported ??= true;
                Overlay.Visibility = Visibility.Collapsed;
                Busy.IsActive = false;
                SetStatus("Live");
                break;
            case "starting":
                Show(Starting, busy: true);
                break;
            case "offline":
                Show(Offline, busy: false);
                break;
            case "unsupported":
                HevcSupported = false;
                Update();   // leaves the page and lets the server go
                HevcUnsupported?.Invoke();
                break;
            default:
                Show(text ?? "The picture stopped.", busy: false);
                break;
        }
    }

    /// <summary>The page's renderer or browser ended: the picture is gone.</summary>
    private void OnProcessFailed(CoreWebView2 sender, CoreWebView2ProcessFailedEventArgs e)
    {
        var kind = (WebViewProcessFailure)(int)e.ProcessFailedKind;
        if (!EditorHost.LosesPage(kind)) return;
        // Not shown again by itself, so a page that keeps failing doesn't loop: hiding and showing the view retries,
        // unless the browser itself ended.
        _viewGone = kind == WebViewProcessFailure.BrowserProcessExited;
        _viewProblem = _viewGone
            ? "The device screen stopped. Restart iOS Dev Setup to see it again."
            : "The device screen stopped. Hide it and show it again to restart it.";
        _navigated = !_viewGone && _navigated;
        Update();
    }

    // ------------------------------------------------------------------ toolbar

    private void Home_Click(object sender, RoutedEventArgs e) => Post(ScreenProtocol.Button("home"));

    private void Lock_Click(object sender, RoutedEventArgs e) => Post(ScreenProtocol.Button("lock"));

    private void Shot_Click(object sender, RoutedEventArgs e) => Post(ScreenProtocol.Screenshot());

    private void PopOut_Click(object sender, RoutedEventArgs e) => RunCommand?.Invoke("screen-window");

    private void Post(string json)
    {
        if (_pageReady && View.CoreWebView2 is { } core) core.PostWebMessageAsJson(json);
    }

    private void UpdateButtons()
    {
        HomeButton.IsEnabled = LockButton.IsEnabled = _pageReady;
        ShotButton.IsEnabled = _playing;
    }

    /// <summary>Saved like the Screen page's: Pictures\iOS Dev Setup, a line in Output, the status says so.</summary>
    private async Task SaveShotAsync(byte[] png)
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "iOS Dev Setup");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"Screen {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png");
            await File.WriteAllBytesAsync(path, png);
            Log("Saved " + path);
            SetStatus("Screenshot saved");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            SetStatus("Couldn't save the screenshot: " + e.Message);
        }
    }

    // ------------------------------------------------------------------ status

    /// <summary>Covers the picture area with what there is instead of a picture.</summary>
    private void Show(string text, bool busy)
    {
        Overlay.Visibility = Visibility.Visible;
        OverlayText.Text = text;
        Busy.IsActive = busy;
        Busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        SetStatus(text);
    }

    private void SetStatus(string text)
    {
        if (StatusText.Text == text) return;
        StatusText.Text = text;
        FrameworkElementAutomationPeer.CreatePeerForElement(StatusText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}

using IosDevSetup.Controls;
using IosDevSetup.Services;
using IosDevSetup.Services.Screen;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace IosDevSetup.Pages;

/// <summary>Live view of the device screen, streamed by the ScreenCast app (ios/ScreenCast).</summary>
public sealed partial class ScreenPage : Page
{
    /// <summary>This page's channel in the Output panel.</summary>
    private static readonly Action<string> OutLog = Output.To(Output.Screen);

    /// <summary>Runs a window command ("run", "view:device"...): one home per command.</summary>
    public Action<string>? Execute { get; set; }

    /// <summary>The page is in a window of its own (View > Screen in a window).</summary>
    public bool PoppedOut
    {
        get => _poppedOut;
        set
        {
            _poppedOut = value;
            // The window has its own title bar: no heading or description, a tighter margin.
            Heading.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            Layout.Padding = value ? new Thickness(12, 0, 12, 12) : new Thickness(32, 20, 32, 24);
        }
    }

    private bool _poppedOut;

    private static AppState State => AppState.Current;

    private readonly SoftwareBitmapSource _source = new();
    private readonly SemaphoreSlim _frameArrived = new(0, 1);
    private ScreenCastClient? _client;
    private CancellationTokenSource? _renderCts;
    private byte[]? _pending;     // newest frame not shown yet (any thread)
    private byte[]? _shown;       // frame on screen, for Save screenshot
    private int _width, _height;
    private int _framesThisSecond;
    private bool _installing;
    private readonly DispatcherTimer _statsTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    public ScreenPage()
    {
        InitializeComponent();
        ScreenImage.Source = _source;
        _statsTimer.Tick += (_, _) => UpdateStats();

        Remote.CanPopOut = true;
        Remote.RunCommand = c => { Execute?.Invoke(c); return true; };
        Remote.HevcUnsupported += UpdateMode;
        State.StatusChanged += (_, _) => UpdateMode();
        Loaded += (_, _) => UpdateMode();
        UpdateMode();
    }

    /// <summary>The app's shortcuts for the live control (the host's <c>Keybindings.ForScreen()</c>).</summary>
    public IReadOnlyList<(DomChord Chord, string Command)> RemoteKeys { set => Remote.Keys = value; }

    /// <summary>True while the page is in the main window (the live control offers "Open in its own window"), false in the pop-out.</summary>
    public bool RemoteCanPopOut { set => Remote.CanPopOut = value; }

    private bool _hostShown;     // the host shows this page (in the main window or the pop-out)
    private bool _remote;     // the live control replaces the ScreenCast viewer

    /// <summary>The host shows the page (true) or doesn't (false). The live control only runs while shown, and the host
    /// sets false before moving the page to another window so its WebView2 goes through about:blank.</summary>
    public void SetShown(bool shown)
    {
        _hostShown = shown;
        Remote.Active = shown && _remote;
    }

    /// <summary>Picks the live control (iOS 27 or later) or today's ScreenCast page, from the device and the PC.</summary>
    private void UpdateMode()
    {
        _remote = ScreenSupport.RemoteMode(State.Status?.DeviceOs, DeviceScreenView.HevcSupported);
        if (_remote && _client != null) StopViewing();
        var cast = _remote ? Visibility.Collapsed : Visibility.Visible;
        CastControls.Visibility = cast;
        Hint.Visibility = cast;
        CastView.Visibility = cast;
        Remote.Visibility = _remote ? Visibility.Visible : Visibility.Collapsed;
        Description.Text = _remote
            ? "Live view and control of the device over the USB cable. Click to tap, drag to swipe, type to type."
            : CastDescription;
        Remote.Active = _hostShown && _remote;
    }

    private const string CastDescription =
        "Live view of the device screen over the USB cable, sent by the ScreenCast app on the device. View only.";

    public bool IsConnected => _client != null;

    // ------------------------------------------------------------------ connect
    private void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (_client == null) StartViewing();
        else StopViewing();
    }

    private void StartViewing()
    {
        _client = new ScreenCastClient(State.Status?.DeviceUdid);
        _client.FrameReceived += OnFrame;
        _client.StateChanged += (state, detail) => DispatcherQueue.TryEnqueue(() => ShowState(state, detail));
        _renderCts = new CancellationTokenSource();
        _ = RenderLoopAsync(_renderCts.Token);
        _client.Start();
        _statsTimer.Start();
        ConnectText.Text = "Disconnect";
        ConnectIcon.Glyph = "";
    }

    public void StopViewing()
    {
        _client?.Stop();
        _client = null;
        _renderCts?.Cancel();
        _renderCts = null;
        _statsTimer.Stop();
        StatsText.Text = "";
        ConnectText.Text = "Connect";
        ConnectIcon.Glyph = "";
        SetHint(InfoBarSeverity.Informational, "Not connected", "Click Connect to view the device screen.");
    }

    private void ShowState(ScreenCastState state, string? detail)
    {
        if (_client == null) return;
        switch (state)
        {
            case ScreenCastState.Starting:
                SetHint(InfoBarSeverity.Informational, "Connecting...", "");
                break;
            case ScreenCastState.NoService:
                SetHint(InfoBarSeverity.Warning, "Apple's service isn't running",
                    "Start Apple Mobile Device Service from the device menu in the toolbar. Retrying...");
                break;
            case ScreenCastState.NoDevice:
                SetHint(InfoBarSeverity.Warning, "No device", "Plug in the device with a cable and unlock it. Retrying...");
                break;
            case ScreenCastState.WaitingForBroadcast:
                SetHint(InfoBarSeverity.Informational, "Waiting for the broadcast",
                    "On the device, open ScreenCast and tap the button, then Start Broadcast. " +
                    "Not installed yet? Click Install ScreenCast." + (detail != null ? " (" + detail + ")" : ""));
                break;
            case ScreenCastState.Busy:
                SetHint(InfoBarSeverity.Error, "Something else is reading the screen",
                    "ScreenCast serves one client at a time, and another one connected first. If it isn't " +
                    "another copy of iOS Dev Setup, an app on the device may be reading the screen: stop the " +
                    "broadcast on the device now. Retrying...");
                break;
            case ScreenCastState.Streaming:
                SetHint(InfoBarSeverity.Success, "Live", "Stop the broadcast on the device, or click Disconnect.");
                Placeholder.Visibility = Visibility.Collapsed;
                break;
        }
    }

    private void SetHint(InfoBarSeverity severity, string title, string message)
    {
        Hint.ActionButton = null;
        Hint.Severity = severity;
        Hint.Title = title;
        Hint.Message = message;
    }

    // ------------------------------------------------------------------ frames
    private void OnFrame(byte[] jpeg)
    {
        Volatile.Write(ref _pending, jpeg);
        if (_frameArrived.CurrentCount == 0)
        {
            try { _frameArrived.Release(); } catch (SemaphoreFullException) { }
        }
    }

    /// <summary>Decodes off the UI thread and shows only the newest frame, so a slow PC drops frames
    /// instead of falling behind.</summary>
    private async Task RenderLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await _frameArrived.WaitAsync(ct); }
            catch (OperationCanceledException) { break; }
            var jpeg = Interlocked.Exchange(ref _pending, null);
            if (jpeg == null) continue;

            SoftwareBitmap bitmap;
            try { bitmap = await Task.Run(() => DecodeAsync(jpeg), ct); }
            catch { continue; }

            var shown = new TaskCompletionSource();
            var queued = DispatcherQueue.TryEnqueue(async () =>
            {
                try
                {
                    await _source.SetBitmapAsync(bitmap);
                    _shown = jpeg;
                    _width = bitmap.PixelWidth;
                    _height = bitmap.PixelHeight;
                    _framesThisSecond++;
                    SaveButton.IsEnabled = true;
                }
                catch { }
                finally
                {
                    bitmap.Dispose();
                    shown.SetResult();
                }
            });
            if (!queued) { bitmap.Dispose(); break; }
            await shown.Task;
        }
    }

    private static async Task<SoftwareBitmap> DecodeAsync(byte[] jpeg)
    {
        using var stream = new MemoryStream(jpeg).AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(BitmapDecoder.JpegDecoderId, stream);
        return await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
    }

    private void UpdateStats()
    {
        StatsText.Text = _width > 0 ? $"{_framesThisSecond} fps · {_width}×{_height}" : "";
        _framesThisSecond = 0;
    }

    // ------------------------------------------------------------------ screenshot
    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_shown is not { } jpeg) return;
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "iOS Dev Setup");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"Screen {DateTime.Now:yyyy-MM-dd HH.mm.ss}.jpg");
        await File.WriteAllBytesAsync(path, jpeg);
        OutLog("Saved " + path);
        SetHint(InfoBarSeverity.Success, "Screenshot saved", path);
        var open = new Button { Content = "Open folder" };
        open.Click += (_, _) => Ui.Open(folder);
        Hint.ActionButton = open;
    }

    // ------------------------------------------------------------------ install
    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_installing) return;
        if (BuildService.Current.IsRunning)
        {
            SetHint(InfoBarSeverity.Warning, "A build is running", "Wait for it to finish (or stop it with Shift+F5), then install ScreenCast.");
            return;
        }
        var project = await FindProjectAsync();
        if (project == null) return;

        _installing = true;
        InstallButton.IsEnabled = false;
        Output.Reveal?.Invoke(Output.Screen);
        var log = OutLog;
        try
        {
            OutLog("");
            OutLog($"===== Install ScreenCast  {DateTime.Now:HH:mm:ss} =====");
            if (!await Actions.EnsureDeviceAsync(log))
            {
                SetHint(InfoBarSeverity.Error, "Device not ready", "See Output (Screen) and the device menu in the toolbar.");
                return;
            }
            if (State.Status?.SignedIn != true && !await Dialogs.SignInDialog.RunAsync(XamlRoot, log))
            {
                SetHint(InfoBarSeverity.Warning, "Not signed in", "Sign in with your Apple ID to install apps.");
                return;
            }
            // iOS doesn't replace ScreenCast while it broadcasts (or was opened from here): close it first.
            if (await Actions.StopAppAsync(project, log) != null)
                log("If the install stays at \"Installing 0%\", stop the ScreenCast broadcast on the device: iOS waits for it to end.");
            var code = await Actions.RunXtoolAsync("dev run -c release --usb", log, CancellationToken.None, project);
            if (code == 0)
            {
                var problem = await Actions.LaunchAppAsync(project, log);
                if (problem == null && _client == null) StartViewing(); // the page then says what to tap
                else if (problem != null)
                    SetHint(InfoBarSeverity.Success, "ScreenCast installed",
                        $"It couldn't be opened from here ({problem}). Open ScreenCast on the device, then click Connect here.");
            }
            else
                SetHint(InfoBarSeverity.Error, "Install failed", $"xtool exited with code {code}. See Output (Screen).");
        }
        finally
        {
            _installing = false;
            InstallButton.IsEnabled = true;
        }
    }

    /// <summary>The ScreenCast project: the saved one, else ios/ScreenCast of the repository clone the
    /// exe runs from, else ask.</summary>
    private async Task<string?> FindProjectAsync()
    {
        static bool IsProject(string? dir) => !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "xtool.yml"));

        var saved = State.Settings.ScreenCastPath;
        if (IsProject(saved)) return saved;

        // Only inside the repository the exe was built in (out\publish, bin\...): its root is the
        // first parent holding IosDevSetup.slnx. Never look further up: building a project runs its
        // Package.swift, and any user can create folders such as C:\ios (but not files in C:\).
        // In a single-file build AppContext.BaseDirectory is the extraction folder, hence ProcessPath.
        var exeDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        for (var dir = new DirectoryInfo(exeDir); dir != null; dir = dir.Parent)
        {
            if (!File.Exists(Path.Combine(dir.FullName, "IosDevSetup.slnx"))) continue;
            var candidate = Path.Combine(dir.FullName, "ios", "ScreenCast");
            if (IsProject(candidate)) return Remember(candidate);
            break;
        }

        await Ui.MessageAsync(XamlRoot, "Find ScreenCast",
            "Choose the ios\\ScreenCast folder of the iOS Dev Setup source code (it contains xtool.yml).");
        var picked = await Ui.PickFolderAsync();
        if (IsProject(picked)) return Remember(picked!);
        if (picked != null) SetHint(InfoBarSeverity.Error, "Not the ScreenCast folder", "That folder has no xtool.yml.");
        return null;

        static string Remember(string path)
        {
            State.Settings.ScreenCastPath = path;
            State.Settings.Save();
            return path;
        }
    }
}

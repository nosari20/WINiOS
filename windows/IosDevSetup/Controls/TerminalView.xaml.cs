using IosDevSetup.Services;
using IosDevSetup.Services.Terminal;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace IosDevSetup.Controls;

/// <summary>
/// The terminals: a row of tab buttons over the xterm.js page (Terminal\terminal.*) in a WebView2. The shells and
/// their tabs belong to <see cref="TerminalSessions.Shared"/> (call <see cref="TerminalSessions.Init"/> before this
/// view is created); the view draws them, sends keystrokes and sizes to them, and moves their output into the page
/// (<see cref="TerminalPump"/>): as soon as it arrives, then every 16 ms while more is waiting, with flow control. The
/// WebView2 starts with the first terminal.
/// </summary>
public sealed partial class TerminalView : UserControl
{
    private static AppSettings Settings => AppState.Current.Settings;
    private static TerminalSessions Sessions => TerminalSessions.Shared;

    private TerminalBridge _bridge;
    private WebView2 _web;
    private DateTime? _lastRestart;
    private bool _focusWhenReady;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _timer;
    private readonly TerminalPump _pump;
    private Task<bool>? _start;
    private bool _ready;             // the page said ready and got init
    private bool _restarted;         // the page was lost and loaded again: tell the shells
    private bool _viewGone;          // WebView2 is missing or stopped for good
    private string? _currentId;
    private bool _focused;
    private int _fontSize = Settings.EditorFontSize;

    public TerminalView()
    {
        InitializeComponent();
        _web = View;
        _bridge = NewBridge(_web);
        _dispatcher = DispatcherQueue;
        _timer = _dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(16);
        _timer.Tick += (_, _) => Guarded.Run(() => Pump());
        // The wake comes on a session's reader thread: it only posts to the UI thread (TryEnqueue never blocks).
        _pump = new TerminalPump((id, text) => _bridge.Post(TerminalProtocol.Out(id, text)), () => _dispatcher.Post(Pump));
        foreach (var tab in Sessions.Tabs) if (tab.Session is { } session) _pump.Add(tab.Id, session.Output);
        Sessions.Added += OnAdded;
        Sessions.Removed += OnRemoved;
        Sessions.Changed += OnChanged;
        HookFocus(_web);
        ActualThemeChanged += (_, _) => ApplyTheme();
        Loaded += OnLoaded;
        _currentId = Sessions.Tabs.FirstOrDefault()?.Id;
        RebuildStrip();
    }

    /// <summary>The app's shortcuts (the host's <c>Keybindings.ForTerminal()</c>): pressed in the terminal they run the
    /// app command instead of reaching the shell. Applies at once when the page is up.</summary>
    public IReadOnlyList<(DomChord Chord, string Command)> Keys
    {
        get => _keys;
        set { _keys = value; if (_ready) SendInit(); }
    }
    private IReadOnlyList<(DomChord Chord, string Command)> _keys = [];

    /// <summary>Runs an app command for a shortcut pressed in the terminal.</summary>
    public Action<string>? RunCommand { get; set; }

    /// <summary>The terminal's text size (the editor's, from Settings).</summary>
    public int TerminalFontSize
    {
        get => _fontSize;
        set { if (value == _fontSize) return; _fontSize = value; if (_ready) SendInit(); }
    }

    /// <summary>The keyboard focus is in the terminal page.</summary>
    public bool HasKeyboardFocus => _focused;

    /// <summary>Opens a terminal of this kind and shows it.</summary>
    public void NewTerminal(TerminalKind kind)
    {
        EnsureStarted();
        var tab = Sessions.Open(kind);
        Select(tab.Id);
    }

    /// <summary>Puts the keyboard focus in the shown terminal.</summary>
    public void FocusCurrent()
    {
        if (_currentId == null && Sessions.Tabs.Count == 0) return;
        _bridge.Focus();                 // the XAML focus at once, so keys never stay in the button just clicked
        if (_ready) _bridge.Post(TerminalProtocol.Focus());
        else _focusWhenReady = true;     // the page isn't up yet: focus it when it is
    }

    /// <summary>Clears the shown terminal's screen and scrollback.</summary>
    public void ClearCurrent()
    {
        if (_ready && _currentId is { } id) _bridge.Post(TerminalProtocol.Clear(id));
    }

    /// <summary>Follows the app's theme (also done by itself when the view's theme changes).</summary>
    public void ApplyTheme()
    {
        if (_ready) _bridge.Post(TerminalProtocol.Theme(ThemeName));
    }

    private string ThemeName => ActualTheme == ElementTheme.Light ? "light" : "dark";

    // ------------------------------------------------------------------ starting the page

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (Sessions.Tabs.Count > 0) EnsureStarted();
        ApplyTheme();
    }

    private void EnsureStarted()
    {
        if (_start != null) return;
        _start = StartAsync();
    }

    private async Task<bool> StartAsync()
    {
        string? problem = null;
        try
        {
            var root = Path.Combine(AppSettings.DataDir, "editor");
            var assets = await Task.Run(() => EditorAssets.EnsureExtracted(root));
            if (await _bridge.StartAsync(assets, Path.Combine(root, "webview"))) return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            problem = e.Message;
        }
        _viewGone = true;
        ShowOverlay(problem == null ? "The terminal needs the WebView2 runtime" : "The terminal couldn't start: " + problem, buttons: false);
        return false;
    }

    private TerminalBridge NewBridge(WebView2 web)
    {
        var bridge = new TerminalBridge(web);
        bridge.Received += OnReceived;
        bridge.Failed += (_, f) => OnPageLost(f.Kind, f.CoreGone);
        return bridge;
    }

    private void HookFocus(WebView2 web)
    {
        web.GotFocus += (_, _) => _focused = true;
        web.LostFocus += (_, _) => _focused = false;
    }

    private void OnPageLost(WebViewProcessFailure kind, bool coreGone)
    {
        var action = TerminalRecoveryPolicy.Decide(kind, coreGone || _web.CoreWebView2 is null, _lastRestart, DateTime.UtcNow);
        if (action == TerminalRecovery.Ignore) return;
        _ready = false;
        _restarted = true;
        _timer.Stop();
        if (action == TerminalRecovery.GiveUp) { GiveUp(); return; }
        _lastRestart = DateTime.UtcNow;
        if (action == TerminalRecovery.ReloadPage && _bridge.Reload()) return;
        _ = ReplaceViewAsync();
    }

    /// <summary>The WebView2 lost its browser process: a new control in the same place, started the same way. The
    /// page's ready message then rebuilds everything, and the live shells keep running.</summary>
    private async Task ReplaceViewAsync()
    {
        try
        {
            _bridge.Detach();
            var old = _web;
            var index = ViewHost.Children.IndexOf(old);
            _web = new WebView2();
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_web, "Terminal");
            HookFocus(_web);
            ViewHost.Children.Remove(old);
            ViewHost.Children.Insert(Math.Max(0, index), _web);
            try { old.Close(); } catch (Exception) { }
            _bridge = NewBridge(_web);
            _focused = false;
            _start = StartAsync();
            if (await _start) return;
        }
        catch (Exception) { }
        GiveUp();
    }

    private void GiveUp()
    {
        _viewGone = true;
        ShowOverlay("The terminal display stopped. Restart iOS Dev Setup to use terminals here.", buttons: false);
    }

    /// <summary>The page loaded: give it the settings and every terminal, and show the one that is selected.</summary>
    private void OnPageReady()
    {
        _pump.Reset(); // a new page: it holds none of the output sent before
        SendInit();
        _ready = true;
        foreach (var tab in Sessions.Tabs)
        {
            _bridge.Post(TerminalProtocol.Open(tab.Id, tab.Name));
            if (tab.StartError != null) _bridge.Post(TerminalProtocol.Out(tab.Id, TerminalText.StartFailedLine(tab.StartError)));
            else if (tab.ExitCode is { } code)
            {
                _pump.DrainAll(tab.Id);
                _bridge.Post(TerminalProtocol.Out(tab.Id, TerminalText.ExitLine(code)));
            }
            else if (_restarted) _bridge.Post(TerminalProtocol.Out(tab.Id, TerminalText.DisplayRestartedLine));
        }
        _restarted = false;
        if (_currentId != null) _bridge.Post(TerminalProtocol.Show(_currentId));
        UpdateOverlay();
        Pump();
        if (_focusWhenReady) { _focusWhenReady = false; FocusCurrent(); }
    }

    private void SendInit() => _bridge.Post(TerminalProtocol.Init(ThemeName, _fontSize, _keys));

    // ------------------------------------------------------------------ the page's messages

    private void OnReceived(object? sender, TerminalEvent message)
    {
        switch (message)
        {
            case TerminalEvent.Ready:
                OnPageReady();
                break;
            case TerminalEvent.Input input:
                if (Find(input.Id)?.Session is { HasExited: false } live) live.Write(input.Data);
                break;
            case TerminalEvent.Size size:
                if (Find(size.Id)?.Session is { HasExited: false } s)
                    s.Resize((short)Math.Clamp(size.Cols, 1, 1000), (short)Math.Clamp(size.Rows, 1, 1000));
                break;
            case TerminalEvent.Command command:
                RunCommand?.Invoke(command.Name);
                break;
            case TerminalEvent.Copy copy:
                SetClipboard(copy.Text);
                break;
            case TerminalEvent.PasteRequest paste:
                _ = PasteAsync(paste.Id);
                break;
            case TerminalEvent.Ack ack:
                _pump.Acked(ack.Id, ack.Chars);
                break;
        }
    }

    private static TerminalTab? Find(string id) => Sessions.Tabs.FirstOrDefault(t => t.Id == id);

    private static void SetClipboard(string text)
    {
        try
        {
            var data = new DataPackage();
            data.SetText(text);
            Clipboard.SetContent(data);
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
    }

    private async Task PasteAsync(string id)
    {
        try
        {
            var content = Clipboard.GetContent();
            if (!content.Contains(StandardDataFormats.Text)) return;
            var text = await content.GetTextAsync();
            if (!string.IsNullOrEmpty(text) && Find(id) != null) _bridge.Post(TerminalProtocol.Paste(id, text));
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException) { }
    }

    // ------------------------------------------------------------------ terminals coming and going

    private void OnAdded(TerminalTab tab)
    {
        if (tab.Session is { } session) _pump.Add(tab.Id, session.Output);
        if (_currentId == null) _currentId = tab.Id;
        if (_ready)
        {
            _bridge.Post(TerminalProtocol.Open(tab.Id, tab.Name));
            if (tab.StartError != null) _bridge.Post(TerminalProtocol.Out(tab.Id, TerminalText.StartFailedLine(tab.StartError)));
        }
        else if (!_viewGone) EnsureStarted();
        if (_currentId == tab.Id && _ready) _bridge.Post(TerminalProtocol.Show(tab.Id));
        RebuildStrip();
        UpdateOverlay();
        Pump();
    }

    private void OnRemoved(TerminalTab tab)
    {
        _pump.Remove(tab.Id);
        if (_ready) _bridge.Post(TerminalProtocol.Close(tab.Id));
        if (_currentId == tab.Id)
        {
            _currentId = Sessions.Tabs.LastOrDefault()?.Id;
            if (_ready && _currentId != null) _bridge.Post(TerminalProtocol.Show(_currentId));
        }
        RebuildStrip();
        UpdateOverlay();
        Pump();
    }

    /// <summary>A shell ended with a code other than 0: show the rest of its output, then the exit line.</summary>
    private void OnChanged(TerminalTab tab)
    {
        if (tab.ExitCode is { } code && _ready)
        {
            _pump.DrainAll(tab.Id);
            _bridge.Post(TerminalProtocol.Out(tab.Id, TerminalText.ExitLine(code)));
        }
        RebuildStrip();
    }

    private void Select(string id)
    {
        _currentId = id;
        if (_ready) _bridge.Post(TerminalProtocol.Show(id));
        RebuildStrip();
    }

    // ------------------------------------------------------------------ output

    /// <summary>Moves output to the page: run at once when output reaches an idle pump (an echo), then on the 16 ms
    /// timer while more is waiting; the timer stops when nothing is. Before the page is up it holds, and the page's
    /// ready message pumps.</summary>
    private void Pump()
    {
        if (!_ready)
        {
            _timer.Stop();
            _pump.Hold();
            return;
        }
        if (_pump.Drain()) { if (!_timer.IsRunning) _timer.Start(); }
        else _timer.Stop();
    }

    // ------------------------------------------------------------------ the strip and the empty state

    private void RebuildStrip()
    {
        TabStrip.Children.Clear();
        foreach (var tab in Sessions.Tabs)
        {
            var selected = tab.Id == _currentId;
            var id = tab.Id;
            var name = new Button
            {
                Content = new TextBlock { Text = tab.Name, FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal },
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(8, 4, 4, 4),
                AllowFocusOnInteraction = false,
            };
            name.Click += (_, _) => { Select(id); FocusCurrent(); };
            var close = new Button
            {
                Content = new FontIcon { Glyph = "", FontSize = 10 },
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(4),
                AllowFocusOnInteraction = false,
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(close, "Close " + tab.Name);
            ToolTipService.SetToolTip(close, "Close " + tab.Name);
            close.Click += (_, _) => { Sessions.Close(id); FocusCurrent(); };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(name);
            row.Children.Add(close);
            TabStrip.Children.Add(new Border
            {
                Child = row,
                CornerRadius = new CornerRadius(4),
                Background = selected ? (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"] : new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            });
        }
    }

    private void UpdateOverlay()
    {
        if (_viewGone) return;
        if (Sessions.Tabs.Count == 0) ShowOverlay("No terminal", buttons: true);
        else Overlay.Visibility = Visibility.Collapsed;
    }

    private void ShowOverlay(string text, bool buttons)
    {
        OverlayText.Text = text;
        OverlayButtons.Visibility = buttons ? Visibility.Visible : Visibility.Collapsed;
        Overlay.Visibility = Visibility.Visible;
    }

    private void New_Click(SplitButton sender, SplitButtonClickEventArgs args) => NewAndFocus(TerminalKind.PowerShell);
    private void NewPowerShell_Click(object sender, RoutedEventArgs e) => NewAndFocus(TerminalKind.PowerShell);
    private void NewBash_Click(object sender, RoutedEventArgs e) => NewAndFocus(TerminalKind.Bash);

    private void NewAndFocus(TerminalKind kind)
    {
        NewTerminal(kind);
        FocusCurrent();
    }
}

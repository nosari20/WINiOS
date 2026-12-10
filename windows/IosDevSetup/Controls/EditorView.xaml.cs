using System.Globalization;
using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace IosDevSetup.Controls;

/// <summary>
/// The Code view: open files as tabs over one Monaco editor in a WebView2. Project files are editable; build
/// output and files elsewhere open read-only; what the editor can't show goes to the external editor.
/// WebView2 and Monaco start with the first file, not before.
/// </summary>
public sealed partial class EditorView : UserControl
{
    private readonly EditorBridge _bridge;
    private readonly List<EditorDocument> _docs = [];
    private int _nextId;
    private Task<bool>? _start;
    private bool _selecting;

    public EditorView()
    {
        InitializeComponent();
        _bridge = new EditorBridge(View);
        _bridge.Received += OnReceived;
        _bridge.Failed += (_, _) => OnStopped();
        ActualThemeChanged += (_, _) => { if (_start != null) _bridge.Post(EditorProtocol.Theme(ThemeName)); };
        ShowEmpty();
    }

    /// <summary>WebView2 couldn't start: files open in the external editor.</summary>
    public bool RuntimeMissing { get; private set; }

    /// <summary>The file in the selected tab.</summary>
    public EditorDocument? Current => (Tabs.SelectedItem as TabViewItem)?.Tag as EditorDocument;

    public IReadOnlyList<EditorDocument> Documents => _docs;

    /// <summary>The app's shortcuts, passed on from the page while it has the focus.</summary>
    public IReadOnlyList<(DomChord Chord, string Command)> Keys { get; set; } = [];

    /// <summary>An app shortcut pressed in the editor: the command to run.</summary>
    public event EventHandler<string>? CommandRequested;

    /// <summary>A tab opened, closed, was selected, or its unsaved state changed.</summary>
    public event EventHandler? DocumentsChanged;

    public event EventHandler<(string Title, string Message)>? Notice;

    private string ThemeName => ActualTheme == ElementTheme.Dark ? "vs-dark" : "vs";

    /// <summary>
    /// Shows a file at a line (1-based; 0 keeps the tab's place). Decides at once: false means the built-in
    /// editor won't take it (not a local path, too big, binary, not UTF-8 or UTF-16, or WebView2 missing) and
    /// the caller should use the external editor.
    /// </summary>
    public bool TryOpen(string path, int line, int column)
    {
        if (RuntimeMissing) return false;
        string key;
        try
        {
            key = EditorPolicy.Key(path);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
        if (_docs.FirstOrDefault(d => d.Key == key) is { } open)
        {
            Select(open);
            if (line > 0) _bridge.Post(EditorProtocol.Show(open.Id, line, column));
            _bridge.Focus();
            return true;
        }

        var decision = EditorPolicy.Decide(path, Workspace.Current.IsOpen ? Workspace.Current.Path : null);
        if (decision.Mode is OpenMode.Refused or OpenMode.External) return false;
        TextFileContent? content;
        try
        {
            if (!File.Exists(path) || !TextFile.TryRead(path, out content, out _)) return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        var doc = new EditorDocument((++_nextId).ToString(CultureInfo.InvariantCulture), path, content!, decision)
        {
            Line = Math.Max(line, 1),
            Column = Math.Max(column, 1),
        };
        _docs.Add(doc);
        EnsureStarted();
        _bridge.Post(EditorProtocol.Open(doc.Id, content!.Text, EditorProtocol.LanguageFor(path), doc.IsReadOnly, line, column));
        var tab = new TabViewItem { Tag = doc };
        UpdateHeader(doc, tab);
        Tabs.TabItems.Add(tab);
        Select(doc);
        _bridge.Focus();
        return true;
    }

    private void EnsureStarted()
    {
        View.Visibility = Visibility.Visible;
        EmptyText.Visibility = Visibility.Collapsed;
        if (_start != null) return;
        _bridge.Post(EditorProtocol.Init(ThemeName, 14, Keys));
        _start = StartAsync();
    }

    private async Task<bool> StartAsync()
    {
        string? problem = null;
        try
        {
            var root = Path.Combine(AppSettings.DataDir, "editor");
            var assets = await Task.Run(() => EditorAssets.EnsureExtracted(root));
            if (await _bridge.StartAsync(assets, Path.Combine(root, "webview")))
            {
                _bridge.Post(EditorProtocol.Theme(ThemeName));  // now that the view is in the window
                return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            problem = e.Message;
        }
        RuntimeMissing = true;
        Notice?.Invoke(this, problem == null
            ? ("The built-in editor needs the WebView2 runtime", "Files open in your editor instead.")
            : ("The built-in editor couldn't start", problem + " Files open in your editor instead."));
        var docs = _docs.ToList();
        RemoveAll();
        foreach (var doc in docs) EditorLauncher.OpenExternal(doc.Path, doc.Line, doc.Column);
        return false;
    }

    private void OnStopped()
    {
        var unsaved = _docs.Where(d => d.IsDirty).Select(d => d.FileName).ToList();
        RuntimeMissing = true;
        RemoveAll();
        Notice?.Invoke(this, ("The built-in editor stopped", unsaved.Count == 0
            ? "Files open in your editor until iOS Dev Setup restarts."
            : $"Unsaved changes to {string.Join(", ", unsaved)} were lost. Files open in your editor until iOS Dev Setup restarts."));
    }

    private void RemoveAll()
    {
        _docs.Clear();
        Tabs.TabItems.Clear();
        ShowEmpty();
        DocumentsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowEmpty()
    {
        View.Visibility = Visibility.Collapsed;
        EmptyText.Visibility = Visibility.Visible;
        Bar.IsOpen = false;
    }

    /// <summary>Closes a tab (its unsaved changes are dropped).</summary>
    public void Close(EditorDocument doc)
    {
        if (TabFor(doc) is { } tab) Tabs.TabItems.Remove(tab);
        _docs.Remove(doc);
        _bridge.Post(EditorProtocol.Close(doc.Id));
        if (_docs.Count == 0) ShowEmpty();
        DocumentsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Tabs_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
    {
        if (args.Tab.Tag is EditorDocument doc) Close(doc);
    }

    private void Select(EditorDocument doc)
    {
        if (TabFor(doc) is not { } tab || ReferenceEquals(Tabs.SelectedItem, tab)) return;
        _selecting = true;
        Tabs.SelectedItem = tab;
        _selecting = false;
        OnSelected(postShow: true);
    }

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_selecting) OnSelected(postShow: true);
    }

    private void OnSelected(bool postShow)
    {
        var doc = Current;
        if (doc != null && postShow) _bridge.Post(EditorProtocol.Show(doc.Id, 0, 0));
        UpdateBar();
        DocumentsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateBar()
    {
        if (Current is { IsReadOnly: true } doc)
        {
            Bar.Severity = InfoBarSeverity.Informational;
            Bar.Title = doc.ReadOnlyReason ?? "Read-only.";
            Bar.Message = "";
            Bar.IsOpen = true;
        }
        else
        {
            Bar.IsOpen = false;
        }
    }

    private TabViewItem? TabFor(EditorDocument doc) =>
        Tabs.TabItems.OfType<TabViewItem>().FirstOrDefault(t => ReferenceEquals(t.Tag, doc));

    private EditorDocument? Find(string id) => _docs.FirstOrDefault(d => d.Id == id);

    private void UpdateHeader(EditorDocument doc, TabViewItem? tab = null)
    {
        tab ??= TabFor(doc);
        if (tab == null) return;
        tab.Header = doc.IsDirty ? doc.FileName + " ●" : doc.FileName;
        AutomationProperties.SetName(tab, doc.IsDirty ? doc.FileName + ", unsaved changes" : doc.FileName);
        tab.IconSource = doc.IsReadOnly ? new FontIconSource { Glyph = "" } : null;
        var tip = ScreenshotMode.Text(doc.Path);
        if (doc.IsReadOnly && doc.ReadOnlyReason != null) tip += "\n" + doc.ReadOnlyReason;
        if (doc.Format.MixedLineEndings)
            tip += $"\nMixed line endings: saving writes {(doc.Format.LineEnding == "\r\n" ? "CRLF" : "LF")} everywhere.";
        ToolTipService.SetToolTip(tab, tip);
    }

    private void OnReceived(object? sender, EditorEvent e)
    {
        switch (e)
        {
            case EditorEvent.Changed changed when Find(changed.Id) is { } doc:
                doc.IsDirty = changed.Dirty;
                UpdateHeader(doc);
                DocumentsChanged?.Invoke(this, EventArgs.Empty);
                break;
            case EditorEvent.Key key:
                CommandRequested?.Invoke(this, key.Command);
                break;
            case EditorEvent.Cursor cursor when Find(cursor.Id) is { } doc:
                doc.Line = cursor.Line;
                doc.Column = cursor.Column;
                break;
        }
    }

#if DEBUG
    /// <summary>Runs script in the editor page (checks only).</summary>
    public Task<string> EvalAsync(string script) => _bridge.EvalAsync(script);
#endif
}

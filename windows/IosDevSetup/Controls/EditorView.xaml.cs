using System.Globalization;
using IosDevSetup.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace IosDevSetup.Controls;

/// <summary>
/// The Code view: open files as tabs over one Monaco editor in a WebView2. Project files are editable; build
/// output and files elsewhere open read-only; what the editor can't show goes to the external editor.
/// WebView2 and Monaco start with the first file shown, not before. Unsaved changes are never dropped
/// without asking.
/// </summary>
public sealed partial class EditorView : UserControl
{
    private static readonly TimeSpan PageTimeout = TimeSpan.FromSeconds(5);

    private readonly EditorBridge _bridge;
    private readonly PendingRequests _requests = new();
    private readonly List<EditorDocument> _docs = [];
    private int _nextId;
    private Task<bool>? _start;
    private bool _selecting;
    private bool _asking;
    private bool _focusWhenLoaded;
    private DiskWatcher? _watcher;
    private IReadOnlyList<Issue> _issues = [];
    private IReadOnlyList<TestFailure> _failures = [];

    public EditorView()
    {
        InitializeComponent();
        _bridge = new EditorBridge(View);
        _bridge.Received += OnReceived;
        _bridge.Failed += (_, _) => OnStopped();
        ActualThemeChanged += (_, _) => { if (_start != null) _bridge.Post(EditorProtocol.Theme(ThemeName)); };
        Loaded += (_, _) =>
        {
            // Out of the window (another view shown), the view misses theme changes: catch up.
            if (_start != null) _bridge.Post(EditorProtocol.Theme(ThemeName));
            if (Current is { InPage: false } doc) Load(doc, 0, 0);
            if (_focusWhenLoaded) { _focusWhenLoaded = false; _bridge.Focus(); }
        };
        ShowEmpty();
    }

    /// <summary>WebView2 couldn't start: files open in the external editor.</summary>
    public bool RuntimeMissing { get; private set; }

    /// <summary>The file in the selected tab.</summary>
    public EditorDocument? Current => (Tabs.SelectedItem as TabViewItem)?.Tag as EditorDocument;

    public IReadOnlyList<EditorDocument> Documents => _docs;

    /// <summary>Some tab has changes that aren't saved.</summary>
    public bool HasUnsaved => _docs.Any(d => d.IsDirty);

    /// <summary>The app's shortcuts, passed on from the page while it has the focus.</summary>
    public IReadOnlyList<(DomChord Chord, string Command)> Keys
    {
        get => _keys;
        set
        {
            _keys = value;
            if (_start != null) _bridge.Post(EditorProtocol.Keys(value));
        }
    }
    private IReadOnlyList<(DomChord Chord, string Command)> _keys = [];

    /// <summary>The editor's text size (Settings, or zoomed in the editor).</summary>
    public int EditorFontSize
    {
        get => _fontSize;
        set
        {
            value = EditorProtocol.ClampFontSize(value);
            if (value == _fontSize) return;
            _fontSize = value;
            if (_start != null) _bridge.Post(EditorProtocol.FontSize(value));
        }
    }
    private int _fontSize = EditorProtocol.DefaultFontSize;

    /// <summary>Compact mode: a lower tab strip.</summary>
    public bool Compact
    {
        get => _compact;
        set
        {
            _compact = value;
            Tabs.Height = value ? 32 : double.NaN;
        }
    }
    private bool _compact;

    /// <summary>The shortcut shown on "Open in VS Code".</summary>
    public string? OpenExternalShortcut
    {
        set => ToolTipService.SetToolTip(OpenExternalButton,
            "Open this file in VS Code at the cursor" + (value is { Length: > 0 } ? $" ({value})" : ""));
    }

    /// <summary>The user zoomed in the editor (Ctrl+= / Ctrl+-): the new size, to keep.</summary>
    public event EventHandler<int>? Zoomed;

    /// <summary>Where to show the "Save changes?" dialog (the window's root, even when this view is hidden).</summary>
    public Func<XamlRoot?>? DialogRoot { get; set; }

    /// <summary>An app shortcut pressed in the editor: the command to run.</summary>
    public event EventHandler<string>? CommandRequested;

    /// <summary>A tab opened, closed, was selected, or its unsaved state changed.</summary>
    public event EventHandler? DocumentsChanged;

    /// <summary>The cursor moved in the current tab (its Line and Column).</summary>
    public event EventHandler? CursorChanged;

    /// <summary>A file was written from the editor.</summary>
    public event EventHandler<EditorDocument>? Saved;

    public event EventHandler<(string Title, string Message)>? Notice;

    private string ThemeName => ActualTheme == ElementTheme.Dark ? "vs-dark" : "vs";

    // ------------------------------------------------------------------ opening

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
            if (!open.InPage) Load(open, line, column);
            else if (line > 0) _bridge.Post(EditorProtocol.Show(open.Id, line, column));
            FocusPage();
            return true;
        }

        if (Create(path) is not { } doc) return false;
        AddTab(doc);
        Load(doc, line, column);
        Select(doc);
        FocusPage();
        return true;
    }

    /// <summary>Gives the editor the keyboard focus: now, or when the view is back in the window. A file opened
    /// from the Issues panel on another view is opened before the window shows this one, and focus asked for
    /// while the view is out of the window is lost.</summary>
    private void FocusPage()
    {
        if (IsLoaded) _bridge.Focus();
        else _focusWhenLoaded = true;
    }

    /// <summary>A document for a file the editor can show, or null.</summary>
    private EditorDocument? Create(string path)
    {
        var decision = EditorPolicy.Decide(path, Workspace.Current.IsOpen ? Workspace.Current.Path : null);
        if (decision.Mode is OpenMode.Refused or OpenMode.External) return null;
        if (Read(path) is not { } content) return null;
        return new EditorDocument((++_nextId).ToString(CultureInfo.InvariantCulture), path, content, decision);
    }

    private static TextFileContent? Read(string path)
    {
        try
        {
            return File.Exists(path) && TextFile.TryRead(path, out var content, out _) ? content : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void AddTab(EditorDocument doc)
    {
        _docs.Add(doc);
        var tab = new TabViewItem { Tag = doc };
        UpdateHeader(doc, tab);
        Tabs.TabItems.Add(tab);
    }

    /// <summary>Puts a document's text in the page (read again now: a restored tab may be old).</summary>
    private void Load(EditorDocument doc, int line, int column)
    {
        if (Read(doc.Path) is not { } content)
        {
            Close(doc);
            Notice?.Invoke(this, ($"Couldn't open {doc.FileName}", "It was moved, deleted, or can't be read any more."));
            return;
        }
        doc.Format = content.Format;
        (doc.StampTime, doc.StampLength) = (content.LastWriteUtc, content.Length);
        if (line > 0) (doc.Line, doc.Column) = (line, Math.Max(column, 1));
        EnsureStarted();
        EnsureWatching();
        _bridge.Post(EditorProtocol.Open(doc.Id, content.Text, EditorProtocol.LanguageFor(doc.Path), doc.IsReadOnly, doc.Line, doc.Column));
        doc.InPage = true;
        PostMarkers(doc);
        UpdateHeader(doc);
    }

    // ------------------------------------------------------------------ problems

    /// <summary>The last build's issues and test failures: squiggles in every open file, now and later.</summary>
    public void SetProblems(IReadOnlyList<Issue> issues, IReadOnlyList<TestFailure> failures)
    {
        _issues = issues;
        _failures = failures;
        foreach (var doc in _docs.Where(d => d.InPage)) PostMarkers(doc);
    }

    private void PostMarkers(EditorDocument doc) =>
        _bridge.Post(EditorProtocol.Markers(doc.Id, EditorMarkers.For(doc.Path, _issues, _failures)));

    // ------------------------------------------------------------------ changes on disk

    /// <summary>Watches the open project's folder while tabs are open.</summary>
    private void EnsureWatching()
    {
        var root = Workspace.Current.IsOpen ? Workspace.Current.Path : null;
        if (_watcher?.Root == root) return;
        _watcher?.Dispose();
        _watcher = null;
        if (root == null) return;
        try
        {
            _watcher = new DiskWatcher(root, CheckDisk);
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // No watching (a folder that went away): window activation still checks.
        }
    }

    private void StopWatching()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    /// <summary>
    /// Compares open files with the disk (all of them, or those among <paramref name="paths"/>): a clean
    /// tab takes the new text, a tab with changes gets the "Changed on disk" bar, a deleted file says so.
    /// </summary>
    public void CheckDisk(IReadOnlyCollection<string>? paths = null)
    {
        HashSet<string>? keys = null;
        if (paths is { Count: > 0 })
        {
            keys = [];
            foreach (var path in paths)
            {
                try { keys.Add(EditorPolicy.Key(path)); }
                catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { }
            }
        }
        foreach (var doc in _docs.ToList())
        {
            if (!doc.InPage || doc.PendingReload || keys != null && !keys.Contains(doc.Key)) continue;
            var before = (doc.ConflictOnDisk, doc.DeletedOnDisk);
            if (EditorDocument.Check(doc, TextFile.Stamp(doc.Path)) == DiskState.Changed && !doc.IsDirty) ReloadFromDisk(doc, force: false);
            if (before != (doc.ConflictOnDisk, doc.DeletedOnDisk)) UpdateHeader(doc);
            if (ReferenceEquals(doc, Current)) UpdateBar();
        }
    }

    /// <summary>Puts the file's text in the tab. Unless forced, the page keeps edits the app hadn't heard of.</summary>
    private void ReloadFromDisk(EditorDocument doc, bool force)
    {
        if (Read(doc.Path) is not { } content) return;
        doc.Format = content.Format;
        (doc.StampTime, doc.StampLength) = (content.LastWriteUtc, content.Length);
        doc.PendingReload = true;
        _bridge.Post(EditorProtocol.Reload(doc.Id, content.Text, force));
    }

    private void EnsureStarted()
    {
        View.Visibility = Visibility.Visible;
        EmptyText.Visibility = Visibility.Collapsed;
        OpenExternalButton.Visibility = Visibility.Visible;
        if (_start != null) return;
        _bridge.Post(EditorProtocol.Init(ThemeName, EditorFontSize, Keys));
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

    // ------------------------------------------------------------------ restoring

    /// <summary>The open tabs, in order, for the next start.</summary>
    public IReadOnlyList<OpenFileState> TabState() =>
        Tabs.TabItems.OfType<TabViewItem>().Select(t => t.Tag).OfType<EditorDocument>()
            .Select(d => new OpenFileState { Path = d.Path, Line = d.Line, Column = d.Column }).ToList();

    /// <summary>Brings back a project's tabs. Nothing loads until the Code view shows one.</summary>
    public void Restore(IReadOnlyList<OpenFileState> tabs)
    {
        if (RuntimeMissing) return;
        foreach (var state in tabs)
        {
            if (!LocalPath.IsSafe(state.Path) || _docs.Any(d => d.Key == EditorPolicy.Key(state.Path))) continue;
            if (Create(state.Path) is not { } doc) continue;
            (doc.Line, doc.Column) = (Math.Max(state.Line, 1), Math.Max(state.Column, 1));
            AddTab(doc);
        }
        if (Current == null && _docs.Count > 0)
        {
            _selecting = true;
            Tabs.SelectedIndex = 0;
            _selecting = false;
            if (IsLoaded) OnSelected();
            UpdateBar();
        }
        DocumentsChanged?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ saving

    /// <summary>Saves one tab. False keeps it unsaved (and says why in a notice).</summary>
    public async Task<bool> SaveAsync(EditorDocument doc)
    {
        if (doc.IsReadOnly || !doc.IsDirty) return true;
        var texts = await RequestTextsAsync([doc.Id]);
        return texts != null && texts.TryGetValue(doc.Id, out var text) && Write(doc, text);
    }

    /// <summary>Saves every tab with changes. True when all of them were written.</summary>
    public async Task<bool> SaveAllAsync()
    {
        var dirty = _docs.Where(d => d.IsDirty && !d.IsReadOnly).ToList();
        if (dirty.Count == 0) return true;
        var texts = await RequestTextsAsync(dirty.Select(d => d.Id).ToList());
        if (texts == null) return false;
        var ok = true;
        foreach (var doc in dirty) ok &= texts.TryGetValue(doc.Id, out var text) && Write(doc, text);
        return ok;
    }

    private async Task<IReadOnlyDictionary<string, string>?> RequestTextsAsync(IReadOnlyList<string> ids)
    {
        var (id, result) = _requests.Start(PageTimeout);
        _bridge.Post(EditorProtocol.RequestTexts(id, ids));
        var texts = await result;
        if (texts == null) Notice?.Invoke(this, ("Couldn't save", "The editor didn't answer. Try again."));
        return texts;
    }

    /// <summary>Writes a tab's text to its file. The tab turns clean when the page confirms nothing was typed since.</summary>
    private bool Write(EditorDocument doc, string text)
    {
        if (doc.IsReadOnly) return false;
        if (!doc.MayWrite(TextFile.Stamp(doc.Path)))
        {
            if (ReferenceEquals(doc, Current)) UpdateBar();
            Notice?.Invoke(this, ($"{doc.FileName} not saved: it changed on disk",
                "Choose Reload, Keep mine or Compare above the editor first."));
            return false;
        }
        try
        {
            TextFile.Save(doc.Path, text, doc.Format);
            if (TextFile.Stamp(doc.Path) is { } stamp) (doc.StampTime, doc.StampLength) = stamp;
            doc.DeletedOnDisk = false;
            if (ReferenceEquals(doc, Current)) UpdateBar();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Notice?.Invoke(this, ($"Couldn't save {doc.FileName}", e.Message));
            return false;
        }
        _bridge.Post(EditorProtocol.Saved(doc.Id));
        Announce($"Saved {doc.FileName}");
        Saved?.Invoke(this, doc);
        return true;
    }

    private void Announce(string text) =>
        FrameworkElementAutomationPeer.FromElement(this)?.RaiseNotificationEvent(
            AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.MostRecent, text, "EditorSaved");

    // ------------------------------------------------------------------ closing

    private enum Answer { Save, DontSave, Cancel }

    /// <summary>Asks to save the tabs with changes, and saves them when told to. True to go on (saved or
    /// discarded), false when cancelled or a save failed.</summary>
    public async Task<bool> ConfirmUnsavedAsync() => await ConfirmAsync(_docs.Where(d => d.IsDirty).ToList());

    private async Task<bool> ConfirmAsync(List<EditorDocument> dirty)
    {
        if (dirty.Count == 0) return true;
        switch (await AskAsync(dirty))
        {
            case Answer.Cancel:
                return false;
            case Answer.Save:
                var ok = true;
                var texts = await RequestTextsAsync(dirty.Select(d => d.Id).ToList());
                if (texts == null) return false;
                foreach (var doc in dirty) ok &= texts.TryGetValue(doc.Id, out var text) && Write(doc, text);
                return ok;
            default:
                return true;
        }
    }

    private async Task<Answer> AskAsync(List<EditorDocument> dirty)
    {
        var root = DialogRoot?.Invoke() ?? XamlRoot;
        if (root == null || _asking) return Answer.Cancel;
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = dirty.Count == 1 ? $"Save changes to {dirty[0].FileName}?" : $"Save changes to {dirty.Count} files?",
            Content = new TextBlock
            {
                Text = (dirty.Count == 1 ? "" : string.Join("\n", dirty.Select(d => d.FileName)) + "\n\n") +
                       "Your changes are lost if you don't save them.",
                TextWrapping = TextWrapping.Wrap,
            },
            PrimaryButtonText = "Save",
            SecondaryButtonText = "Don't save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        _asking = true;
        try
        {
            return await dialog.ShowAsync() switch
            {
                ContentDialogResult.Primary => Answer.Save,
                ContentDialogResult.Secondary => Answer.DontSave,
                _ => Answer.Cancel,
            };
        }
        finally
        {
            _asking = false;
        }
    }

    /// <summary>Closes a tab, asking first when it has changes. False when cancelled.</summary>
    public async Task<bool> CloseTabAsync(EditorDocument doc)
    {
        if (doc.IsDirty && !await ConfirmAsync([doc])) return false;
        Close(doc);
        return true;
    }

    /// <summary>Closes every tab, asking first about changes. False when cancelled.</summary>
    public async Task<bool> CloseAllAsync()
    {
        if (!await ConfirmUnsavedAsync()) return false;
        foreach (var doc in _docs.ToList()) Close(doc);
        return true;
    }

    /// <summary>Closes a tab now (its unsaved changes are dropped).</summary>
    private void Close(EditorDocument doc)
    {
        if (TabFor(doc) is { } tab) Tabs.TabItems.Remove(tab);
        _docs.Remove(doc);
        if (doc.InPage) _bridge.Post(EditorProtocol.Close(doc.Id));
        if (_docs.Count == 0)
        {
            ShowEmpty();
            StopWatching();
        }
        DocumentsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RemoveAll()
    {
        StopWatching();
        _docs.Clear();
        Tabs.TabItems.Clear();
        ShowEmpty();
        DocumentsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowEmpty()
    {
        View.Visibility = Visibility.Collapsed;
        EmptyText.Visibility = Visibility.Visible;
        OpenExternalButton.Visibility = Visibility.Collapsed;
        Bar.IsOpen = false;
    }

    // ------------------------------------------------------------------ focus and hand-off

    /// <summary>Puts the caret in the editor (F6, or after opening a file).</summary>
    public void FocusEditor()
    {
        if (_start == null || Current == null) return;
        FocusPage();
        _bridge.Post(EditorProtocol.Focus());
    }

    /// <summary>Opens the current file in VS Code (the editor set in Settings) at the cursor, saving it first.</summary>
    public async Task OpenExternalAsync()
    {
        if (Current is not { } doc) return;
        if (doc.IsDirty && !await SaveAsync(doc)) return;  // the save said why
        if (!EditorLauncher.OpenExternal(doc.Path, doc.Line, doc.Column))
            Notice?.Invoke(this, ($"Couldn't open {doc.FileName} in VS Code", "Check the code editor in Settings."));
    }

    private void OpenExternal_Click(object sender, RoutedEventArgs e) => _ = OpenExternalAsync();

    private async void Tabs_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
    {
        if (args.Tab.Tag is EditorDocument doc) await CloseTabAsync(doc);
    }

    // ------------------------------------------------------------------ tabs

    private void Select(EditorDocument doc)
    {
        if (TabFor(doc) is not { } tab || ReferenceEquals(Tabs.SelectedItem, tab)) return;
        _selecting = true;
        Tabs.SelectedItem = tab;
        _selecting = false;
        OnSelected();
    }

    /// <summary>Ctrl+Tab and Ctrl+Shift+Tab: the next or previous tab, around.</summary>
    public void SelectNextTab(bool forward)
    {
        var count = Tabs.TabItems.Count;
        if (count < 2) return;
        var index = Math.Max(0, Tabs.SelectedIndex);
        Tabs.SelectedIndex = (index + (forward ? 1 : count - 1)) % count;
    }

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_selecting) OnSelected();
    }

    private void OnSelected()
    {
        if (Current is { } doc)
        {
            if (!doc.InPage) Load(doc, 0, 0);
            else _bridge.Post(EditorProtocol.Show(doc.Id, 0, 0));
        }
        UpdateBar();
        DocumentsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateBar()
    {
        Bar.Content = null;
        switch (Current)
        {
            case { DeletedOnDisk: true }:
                ShowBar(InfoBarSeverity.Warning, "Deleted on disk", "Save puts it back.");
                break;
            case { ConflictOnDisk: true } doc:
                ShowBar(InfoBarSeverity.Warning, "Changed on disk", "Another program changed this file while you were editing it.");
                Bar.Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    Margin = new Thickness(0, 0, 0, 8),
                    Children =
                    {
                        BarButton("Reload", "Discard your changes and take the file on disk", () =>
                        {
                            doc.KeepMine();  // ends the conflict; the forced reload takes the disk text
                            ReloadFromDisk(doc, force: true);
                            UpdateBar();
                        }),
                        BarButton("Keep mine", "Keep your version: the next save replaces the file on disk", () =>
                        {
                            doc.KeepMine();
                            UpdateBar();
                        }),
                        BarButton("Compare", "Show the file on disk next to your version", () =>
                        {
                            if (Read(doc.Path) is { } disk) _bridge.Post(EditorProtocol.Compare(doc.Id, disk.Text));
                        }),
                    },
                };
                break;
            case { IsReadOnly: true } doc:
                ShowBar(InfoBarSeverity.Informational, doc.ReadOnlyReason ?? "Read-only.", "");
                break;
            default:
                Bar.IsOpen = false;
                break;
        }
    }

    private void ShowBar(InfoBarSeverity severity, string title, string message)
    {
        Bar.Severity = severity;
        Bar.Title = title;
        Bar.Message = message;
        Bar.IsOpen = true;
    }

    private static Button BarButton(string label, string tip, Action click)
    {
        var button = new Button { Content = label };
        ToolTipService.SetToolTip(button, tip);
        button.Click += (_, _) => click();
        return button;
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
        AutomationProperties.SetHelpText(tab, tip);  // screen readers get the path and the reason too
    }

    // ------------------------------------------------------------------ page events

    private void OnReceived(object? sender, EditorEvent e)
    {
        switch (e)
        {
            case EditorEvent.Changed changed when Find(changed.Id) is { } doc:
                doc.IsDirty = changed.Dirty;
                if (doc.PendingReload)
                {
                    // The answer to a reload: refused (the user had typed) makes it a conflict.
                    doc.PendingReload = false;
                    if (changed.Dirty) doc.MarkConflict();
                    if (ReferenceEquals(doc, Current)) UpdateBar();
                }
                UpdateHeader(doc);
                DocumentsChanged?.Invoke(this, EventArgs.Empty);
                break;
            case EditorEvent.Save save when Find(save.Id) is { } doc:
                Write(doc, save.Text);
                break;
            case EditorEvent.Texts texts:
                _requests.Complete(texts.RequestId, texts.ById);
                break;
            case EditorEvent.Key key:
                CommandRequested?.Invoke(this, key.Command);
                break;
            case EditorEvent.Cursor cursor when Find(cursor.Id) is { } doc:
                doc.Line = cursor.Line;
                doc.Column = cursor.Column;
                if (ReferenceEquals(doc, Current)) CursorChanged?.Invoke(this, EventArgs.Empty);
                break;
            case EditorEvent.FontSizeChanged zoom:
                _fontSize = EditorProtocol.ClampFontSize(zoom.Size);
                Zoomed?.Invoke(this, _fontSize);
                break;
        }
    }

#if DEBUG
    /// <summary>Runs script in the editor page (checks only).</summary>
    public Task<string> EvalAsync(string script) => _bridge.EvalAsync(script);
#endif
}

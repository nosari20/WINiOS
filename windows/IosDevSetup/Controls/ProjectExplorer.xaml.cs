using System.Collections.ObjectModel;
using IosDevSetup.Models;
using IosDevSetup.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;

namespace IosDevSetup.Controls;

/// <summary>
/// Read-only tree of the project folder. Double-click or Enter opens a file in the code editor.
/// Follows changes on disk; build output folders are left out.
/// </summary>
public sealed partial class ProjectExplorer : UserControl
{
    private readonly DispatcherQueueTimer _syncTimer;
    private FileSystemWatcher? _watcher;
    private string? _root;

    public ObservableCollection<FileNode> Roots { get; } = [];

    /// <summary>The user asked to open a folder or create a project (handled by the window).</summary>
    public event EventHandler? OpenRequested;
    public event EventHandler? NewRequested;

    /// <summary>A message for the status line, e.g. when no editor could be started.</summary>
    public event EventHandler<string>? Notice;

    /// <summary>A source file of the project was saved (debounced): for Settings > Build on save.</summary>
    public event EventHandler? SourceSaved;

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _savedTimer;

    public ProjectExplorer()
    {
        InitializeComponent();
        _syncTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _syncTimer.Interval = TimeSpan.FromMilliseconds(400);
        _syncTimer.IsRepeating = false;
        _syncTimer.Tick += (_, _) => SyncAll();
        Workspace.Current.Changed += (_, _) => Load();
        AppState.Current.StatusChanged += (_, _) => UpdateHeader();
        Unloaded += (_, _) => StopWatching();
        Loaded += (_, _) => { if (_root == null) Load(); };
    }

    // ------------------------------------------------------------------ loading
    /// <summary>Puts the keyboard focus in the file tree (F6).</summary>
    public bool FocusTree() =>
        Tree.Visibility == Visibility.Visible ? Tree.Focus(FocusState.Keyboard) : EditorButton.Focus(FocusState.Keyboard);

    private void Load()
    {
        var ws = Workspace.Current;
        var root = ws.IsOpen ? ws.Path : null;
        UpdateHeader();
        if (string.Equals(root, _root, StringComparison.OrdinalIgnoreCase) && root != null) return;

        _root = root;
        StopWatching();
        Roots.Clear();
        var open = root != null;
        Tree.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        EmptyPanel.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        EmptyText.Text = Settings.ProjectPath.Length > 0 && !open
            ? $"The project folder is gone: {Settings.ProjectPath}"
            : "No project open. Open an xtool project folder (Package.swift and xtool.yml) or create one.";
        if (!open) return;

        foreach (var node in ReadFolder(root!, atRoot: true)) Roots.Add(node);
        // Sources is where the code is: open it, and the app's own folder inside it.
        if (Roots.FirstOrDefault(n => n.IsFolder && n.Name == "Sources") is { } sources)
        {
            sources.IsExpanded = true;
            LoadChildren(sources);
            if (sources.Children.Count == 1 && sources.Children[0].IsFolder)
            {
                sources.Children[0].IsExpanded = true;
                LoadChildren(sources.Children[0]);
            }
        }
        StartWatching(root!);
    }

    private static AppSettings Settings => AppState.Current.Settings;

    private void UpdateHeader()
    {
        var ws = Workspace.Current;
        ProjectTitle.Text = ws.IsOpen ? ws.Name : "";
        ToolTipService.SetToolTip(ProjectTitle, ws.IsOpen ? ws.Path : null);
        var editor = EditorLauncher.EditorName();
        var tip = editor != null ? $"Open the project in {editor}" : "Open the project folder";
        ToolTipService.SetToolTip(EditorButton, tip);
        AutomationProperties_SetName(EditorButton, tip);
        EditorButton.IsEnabled = RefreshButton.IsEnabled = CollapseButton.IsEnabled = ws.IsOpen;
    }

    private static void AutomationProperties_SetName(DependencyObject element, string name) =>
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(element, name);

    private static List<FileNode> ReadFolder(string folder, bool atRoot)
    {
        var nodes = new List<FileNode>();
        try
        {
            var dir = new DirectoryInfo(folder);
            // A link to another computer's share is left out: opening it signs in there as the user.
            foreach (var d in dir.EnumerateDirectories().Where(d => !ExplorerFilter.IsHidden(d.Name, atRoot) && IsShown(d)).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
                nodes.Add(new FileNode(d.FullName, isFolder: true));
            foreach (var f in dir.EnumerateFiles().Where(f => !ExplorerFilter.IsHidden(f.Name, atRoot) && IsShown(f)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
                nodes.Add(new FileNode(f.FullName, isFolder: false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return nodes;
    }

    private static bool IsShown(FileSystemInfo item) =>
        !item.Attributes.HasFlag(FileAttributes.ReparsePoint) || LocalPath.IsSafe(item.FullName);

    private static void LoadChildren(FileNode node)
    {
        if (!node.IsFolder || node.IsLoaded) return;
        node.IsLoaded = true;
        foreach (var child in ReadFolder(node.Path, atRoot: false)) node.Children.Add(child);
        node.HasUnrealizedChildren = false;
    }

    // ------------------------------------------------------------------ following changes
    private void StartWatching(string root)
    {
        try
        {
            _watcher = new FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
            };
            _watcher.Changed += OnSourceChanged;
            _watcher.Created += OnDiskChange;
            _watcher.Deleted += OnDiskChange;
            _watcher.Renamed += OnDiskChange;
            _watcher.Error += (_, _) => DispatcherQueue.TryEnqueue(() => _syncTimer.Start());
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            _watcher = null;  // the Refresh button still works
        }
    }

    private void StopWatching()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    // Any thread: a write to a Swift file outside the build folders. Editors write several times per save.
    private void OnSourceChanged(object sender, FileSystemEventArgs e)
    {
        var relative = e.Name ?? "";
        if (!relative.EndsWith(".swift", StringComparison.OrdinalIgnoreCase)) return;
        if (ExplorerFilter.IsHiddenPath(relative)) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_savedTimer == null)
            {
                _savedTimer = DispatcherQueue.CreateTimer();
                _savedTimer.Interval = TimeSpan.FromMilliseconds(700);
                _savedTimer.IsRepeating = false;
                _savedTimer.Tick += (_, _) => SourceSaved?.Invoke(this, EventArgs.Empty);
            }
            _savedTimer.Stop();
            _savedTimer.Start();
        });
    }

    // Any thread. Changes under hidden folders (the build) are ignored.
    private void OnDiskChange(object sender, FileSystemEventArgs e)
    {
        var relative = e.Name ?? "";
        if (ExplorerFilter.IsHiddenPath(relative)) return;
        DispatcherQueue.TryEnqueue(() => { _syncTimer.Stop(); _syncTimer.Start(); });
    }

    /// <summary>Brings every loaded folder in line with the disk, keeping what is expanded.</summary>
    /// <summary>
    /// Reads the tree again for a project inside WSL (\\wsl.localhost\...): Windows reports no file
    /// changes there, so the window calls this when it comes back to the front.
    /// </summary>
    public void RefreshIfUnwatched()
    {
        if (_root != null && PathMap.IsOnWslShare(_root)) SyncAll();
    }

    private void SyncAll()
    {
        if (_root == null) return;
        if (!Directory.Exists(_root)) { _root = null; Load(); return; }
        Sync(_root, Roots, atRoot: true);
    }

    private static void Sync(string folder, ObservableCollection<FileNode> items, bool atRoot = false)
    {
        var fresh = ReadFolder(folder, atRoot);
        var keep = new HashSet<string>(fresh.Select(Key), StringComparer.OrdinalIgnoreCase);
        for (var i = items.Count - 1; i >= 0; i--)
            if (!keep.Contains(Key(items[i]))) items.RemoveAt(i);
        for (var i = 0; i < fresh.Count; i++)
        {
            if (i < items.Count && string.Equals(Key(items[i]), Key(fresh[i]), StringComparison.OrdinalIgnoreCase)) continue;
            items.Insert(i, fresh[i]);
        }
        foreach (var node in items.Where(n => n.IsFolder && n.IsLoaded))
            Sync(node.Path, node.Children);

        static string Key(FileNode n) => (n.IsFolder ? "d:" : "f:") + n.Name;
    }

    // ------------------------------------------------------------------ tree events
    private void Tree_Expanding(TreeView sender, TreeViewExpandingEventArgs args)
    {
        if (args.Item is FileNode node)
        {
            LoadChildren(node);
            node.IsExpanded = true;
        }
    }

    private void Tree_Collapsed(TreeView sender, TreeViewCollapsedEventArgs args)
    {
        if (args.Item is FileNode node) node.IsExpanded = false;
    }

    private void Tree_ItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        if (args.InvokedItem is FileNode { IsFolder: true } folder)
        {
            if (!folder.IsExpanded) LoadChildren(folder);
            folder.IsExpanded = !folder.IsExpanded;
        }
    }

    private void Tree_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is FileNode { IsFolder: false } file)
        {
            OpenFile(file);
            e.Handled = true;
        }
    }

    private void Tree_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter && Tree.SelectedItem is FileNode { IsFolder: false } file)
        {
            OpenFile(file);
            e.Handled = true;
        }
    }

    private void OpenFile(FileNode file)
    {
        if (!EditorLauncher.OpenFile(file.Path))
            Notice?.Invoke(this, $"Couldn't open {file.Name}.");
    }

    // Right-click: actions on the item under the pointer.
    private void Tree_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if ((args.OriginalSource as FrameworkElement)?.DataContext is not FileNode node) return;
        args.Handled = true;

        var menu = new MenuFlyout();
        if (!node.IsFolder)
            menu.Items.Add(Item("Open in editor", "", () => OpenFile(node)));
        menu.Items.Add(Item("Reveal in File Explorer", "", () => Reveal(node.Path)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item("Copy path", "", () => Copy(node.Path)));
        if (_root != null)
            menu.Items.Add(Item("Copy relative path", "", () => Copy(Path.GetRelativePath(_root, node.Path).Replace('\\', '/'))));

        if (args.TryGetPosition(sender, out var point))
            menu.ShowAt(sender, point);
        else
            menu.ShowAt(args.OriginalSource as FrameworkElement ?? (FrameworkElement)sender);
    }

    private static MenuFlyoutItem Item(string text, string glyph, Action action)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
        item.Click += (_, _) => action();
        return item;
    }

    public static void Reveal(string path)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("explorer.exe")
            {
                // Windows paths can't contain quotes, so this can't be broken out of.
                Arguments = $"/select,\"{path}\"",
                UseShellExecute = false,
            };
            System.Diagnostics.Process.Start(psi)?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    private static void Copy(string text)
    {
        var data = new DataPackage();
        data.SetText(text);
        Clipboard.SetContent(data);
    }

    // ------------------------------------------------------------------ header buttons
    private void Refresh_Click(object sender, RoutedEventArgs e) => SyncAll();

    private void CollapseAll_Click(object sender, RoutedEventArgs e)
    {
        static void Collapse(IEnumerable<FileNode> nodes)
        {
            foreach (var n in nodes.Where(n => n.IsFolder))
            {
                Collapse(n.Children);
                n.IsExpanded = false;
            }
        }
        Collapse(Roots);
    }

    private void OpenProjectInEditor_Click(object sender, RoutedEventArgs e)
    {
        if (Workspace.Current.IsOpen && !EditorLauncher.OpenFolder(Workspace.Current.Path))
            Notice?.Invoke(this, "Couldn't open the project folder.");
    }

    private void Open_Click(object sender, RoutedEventArgs e) => OpenRequested?.Invoke(this, EventArgs.Empty);

    private void New_Click(object sender, RoutedEventArgs e) => NewRequested?.Invoke(this, EventArgs.Empty);
}

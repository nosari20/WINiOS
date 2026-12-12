using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using IosDevSetup.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Windows.UI.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using VirtualKey = Windows.System.VirtualKey;
using VirtualKeyModifiers = Windows.System.VirtualKeyModifiers;

namespace IosDevSetup.Controls;

/// <summary>
/// Read-only output pane: a virtualized list of lines (fast with long logs), with find, wrap, follow
/// (scroll lock when off or when scrolled up), copy and save. Lines that mention a source location
/// (file:line) open in the editor on double-click or Enter. <see cref="Append"/> may be called from any thread.
/// </summary>
public sealed partial class ConsoleView : UserControl
{
    private readonly ConcurrentQueue<string> _pending = new();
    private readonly DispatcherQueueTimer _timer;
    private readonly ObservableCollection<ConsoleLine> _lines = [];
    private ScrollViewer? _scroller;
    private int _findIndex = -1;

    /// <summary>Lines kept; older ones are dropped.</summary>
    public int MaxLines { get; set; } = 20000;

    /// <summary>Folder that relative paths in the output are relative to (the project).</summary>
    public Func<string?>? BaseDir { get; set; }

    /// <summary>Opens a source location (file, line, column) mentioned in a line.</summary>
    public Action<string, int, int>? OpenFile { get; set; }

    public ConsoleView()
    {
        InitializeComponent();
        List.ItemsSource = _lines;
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(100);
        _timer.Tick += (_, _) => Guarded.Run(() => Flush());
        _timer.Start();

        var find = new KeyboardAccelerator { Key = VirtualKey.F, Modifiers = VirtualKeyModifiers.Control };
        find.Invoked += (_, args) => { args.Handled = true; ShowToolbar = true; FindBox.Focus(FocusState.Keyboard); FindBox.SelectAll(); };
        KeyboardAccelerators.Add(find);
        KeyboardAcceleratorPlacementMode = Microsoft.UI.Xaml.Input.KeyboardAcceleratorPlacementMode.Hidden;
        Loaded += (_, _) =>
        {
            _scroller ??= FindScrollViewer(List);
            if (_scroller != null) _scroller.ViewChanged += (_, e) => { if (!e.IsIntermediate) NoteScroll(); };
        };
    }

    /// <summary>Adds a line of output (thread-safe).</summary>
    public void Append(string line) => _pending.Enqueue(line);

    /// <summary>A delegate to pass to operations as their log.</summary>
    public Action<string> Writer => Append;

    /// <summary>Shows the find/wrap/follow/copy/save bar.</summary>
    public bool ShowToolbar
    {
        get => Bar.Visibility == Visibility.Visible;
        set => Bar.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>What the empty console says (what will appear here and when).</summary>
    public string Placeholder
    {
        get => EmptyText.Text;
        set => EmptyText.Text = value;
    }

    public int Count => _lines.Count;

    public void Clear()
    {
        while (_pending.TryDequeue(out _)) { }
        _lines.Clear();
        _findIndex = -1;
        MatchText.Text = "";
        EmptyText.Visibility = Visibility.Visible;
    }

    /// <summary>All text, one line per line.</summary>
    public string AllText() => string.Join(Environment.NewLine, _lines.Select(l => l.Text));

    // ------------------------------------------------------------------ appearance (x:Bind functions)
    public static FontWeight WeightOf(LineKind kind) => kind == LineKind.Header ? FontWeights.SemiBold : FontWeights.Normal;

    public static Brush BrushOf(LineKind kind, bool hasFile) => (Brush)Application.Current.Resources[kind switch
    {
        LineKind.Error => "SystemFillColorCriticalBrush",
        LineKind.Warning => "SystemFillColorCautionBrush",
        LineKind.Success => "SystemFillColorSuccessBrush",
        LineKind.Command => "TextFillColorSecondaryBrush",
        _ when hasFile => "AccentTextFillColorPrimaryBrush",
        _ => "TextFillColorPrimaryBrush",
    }];

    // ------------------------------------------------------------------ adding lines
    private void Flush()
    {
        if (_pending.IsEmpty) return;
        var follow = Following();
        var baseDir = BaseDir?.Invoke();
        var distro = AppState.Current.Settings.Distro;
        while (_pending.TryDequeue(out var text))
        {
            if (_lines.Count > 0 && ConsoleLine.Replaces(_lines[^1].Text, text))
                _lines[^1] = ConsoleLine.Parse(text, baseDir, distro);
            else
                _lines.Add(ConsoleLine.Parse(text, baseDir, distro));
        }
        var excess = _lines.Count - MaxLines;
        for (var i = 0; i < excess; i++) _lines.RemoveAt(0);
        if (excess > 0) _findIndex = Math.Max(-1, _findIndex - excess);
        EmptyText.Visibility = _lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (follow && _lines.Count > 0) List.ScrollIntoView(_lines[^1], ScrollIntoViewAlignment.Leading);
    }

    // Follow new output unless turned off, or the user scrolled up to read.
    private bool _scrolledUp;

    private bool Following() => FollowButton.IsChecked == true && !_scrolledUp;

    private void NoteScroll()
    {
        if (_scroller == null) return;
        _scrolledUp = _scroller.VerticalOffset < _scroller.ScrollableHeight - 24;
    }

    private void Follow_Click(object sender, RoutedEventArgs e)
    {
        _scrolledUp = false;
        if (FollowButton.IsChecked == true && _lines.Count > 0) List.ScrollIntoView(_lines[^1]);
    }

    private void Wrap_Click(object sender, RoutedEventArgs e)
    {
        var wrap = WrapButton.IsChecked == true;
        List.ItemTemplate = (DataTemplate)Resources[wrap ? "WrapTemplate" : "NoWrapTemplate"];
        ScrollViewer.SetHorizontalScrollMode(List, wrap ? ScrollMode.Disabled : ScrollMode.Enabled);
        ScrollViewer.SetHorizontalScrollBarVisibility(List, wrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);
    }

    // ------------------------------------------------------------------ find
    private void FindBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _findIndex = -1;
        UpdateMatchCount();
        if (FindBox.Text.Length > 0) Find(+1);
    }

    private void FindBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            Find(shift ? -1 : +1);
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Escape)
        {
            FindBox.Text = "";
            List.Focus(FocusState.Keyboard);
            e.Handled = true;
        }
    }

    private void FindNext_Click(object sender, RoutedEventArgs e) => Find(+1);
    private void FindPrevious_Click(object sender, RoutedEventArgs e) => Find(-1);

    private void UpdateMatchCount()
    {
        var query = FindBox.Text;
        if (query.Length == 0) { MatchText.Text = ""; return; }
        var count = _lines.Count(l => l.Text.Contains(query, StringComparison.OrdinalIgnoreCase));
        MatchText.Text = count == 0 ? "No results" : count == 1 ? "1 match" : $"{count} matches";
    }

    private void Find(int direction)
    {
        var query = FindBox.Text;
        if (query.Length == 0 || _lines.Count == 0) return;
        var start = _findIndex < 0 ? (direction > 0 ? 0 : _lines.Count - 1) : _findIndex + direction;
        for (var n = 0; n < _lines.Count; n++)
        {
            var i = ((start + n * direction) % _lines.Count + _lines.Count) % _lines.Count;
            if (!_lines[i].Text.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            _findIndex = i;
            FollowButton.IsChecked = false;  // reading back: stop following
            List.SelectedIndex = i;
            List.ScrollIntoView(_lines[i], ScrollIntoViewAlignment.Leading);
            UpdateMatchCount();
            return;
        }
        MatchText.Text = "No results";
    }

    // ------------------------------------------------------------------ open, copy, save
    private void Open(ConsoleLine? line)
    {
        if (line?.File == null) return;
        OpenFile?.Invoke(line.File, line.Line, line.Column);
    }

    private void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e) =>
        Open((e.OriginalSource as FrameworkElement)?.DataContext as ConsoleLine);

    private void List_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (e.Key == VirtualKey.Enter) { Open(List.SelectedItem as ConsoleLine); e.Handled = true; }
        else if (ctrl && e.Key == VirtualKey.C) { CopySelected(); e.Handled = true; }
        else if (ctrl && e.Key == VirtualKey.A) { List.SelectAll(); e.Handled = true; }
    }

    private void CopySelected()
    {
        var selected = List.SelectedItems.OfType<ConsoleLine>().OrderBy(l => _lines.IndexOf(l)).Select(l => l.Text).ToList();
        if (selected.Count > 0) Copy(string.Join(Environment.NewLine, selected));
    }

    private void CopyAll_Click(object sender, RoutedEventArgs e) => Copy(AllText());

    private static void Copy(string text)
    {
        var data = new DataPackage();
        data.SetText(text);
        Clipboard.SetContent(data);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var picker = new Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = $"output-{DateTime.Now:yyyyMMdd-HHmmss}" };
        picker.FileTypeChoices.Add("Text", [".txt", ".log"]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.WindowHandle);
        if (await picker.PickSaveFileAsync() is { } file)
            await File.WriteAllTextAsync(file.Path, AllText());
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer sv) return sv;
            if (FindScrollViewer(child) is { } found) return found;
        }
        return null;
    }
}

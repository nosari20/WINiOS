using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace IosDevSetup.Controls;

/// <summary>Read-only, auto-scrolling output pane. <see cref="Append"/> may be called from any thread.</summary>
public sealed partial class ConsoleView : UserControl
{
    private const int MaxLines = 5000;
    private readonly ConcurrentQueue<string> _pending = new();
    private readonly List<string> _lines = new();
    private readonly DispatcherQueueTimer _timer;
    private ScrollViewer? _scroller;

    public ConsoleView()
    {
        InitializeComponent();
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(120);
        _timer.Tick += (_, _) => Flush();
        _timer.Start();
    }

    /// <summary>Adds a line of output (thread-safe).</summary>
    public void Append(string line) => _pending.Enqueue(line);

    /// <summary>False where a surrounding panel has its own Clear button.</summary>
    public bool ShowClearButton
    {
        get => ClearButton.Visibility == Visibility.Visible;
        set => ClearButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A delegate to pass to operations as their log.</summary>
    public Action<string> Writer => Append;

    public void Clear()
    {
        while (_pending.TryDequeue(out _)) { }
        _lines.Clear();
        Box.Text = string.Empty;
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => Clear();

    [GeneratedRegex(@"\d+(\.\d+)?\s?%")]
    private static partial Regex ProgressRegex();

    private static bool IsProgress(string line) => line.Length < 240 && ProgressRegex().IsMatch(line);

    private void Flush()
    {
        if (_pending.IsEmpty) return;
        while (_pending.TryDequeue(out var line))
        {
            // Progress bars print many lines: keep only the latest one.
            if (_lines.Count > 0 && IsProgress(line) && IsProgress(_lines[^1])
                && line.Length > 6 && _lines[^1].StartsWith(line[..6], StringComparison.Ordinal))
                _lines[^1] = line;
            else
                _lines.Add(line);
        }
        if (_lines.Count > MaxLines) _lines.RemoveRange(0, _lines.Count - MaxLines);

        Box.Text = string.Join("\n", _lines);
        _scroller ??= FindScrollViewer(Box);
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low,
            () => _scroller?.ChangeView(0, _scroller.ScrollableHeight, null, true));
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

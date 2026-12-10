using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace IosDevSetup.Controls;

/// <summary>A thin bar that resizes the panes on either side of it when dragged.</summary>
public sealed partial class Splitter : Grid
{
    private bool _dragging;
    private double _last;

    /// <summary>Vertical: a bar between columns (drag left/right). Horizontal: between rows.</summary>
    public Orientation Orientation { get; set; } = Orientation.Vertical;

    /// <summary>Raised while dragging with the distance moved since the last event, in pixels (DIPs).</summary>
    public event Action<double>? Dragged;

    /// <summary>Raised when the drag ends (to save the new size).</summary>
    public event Action? DragCompleted;

    public Splitter()
    {
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        Loaded += (_, _) => ProtectedCursor = InputSystemCursor.Create(
            Orientation == Orientation.Vertical ? InputSystemCursorShape.SizeWestEast : InputSystemCursorShape.SizeNorthSouth);
        PointerEntered += (_, _) => Highlight(true);
        PointerExited += (_, _) => { if (!_dragging) Highlight(false); };
        PointerPressed += OnPressed;
        PointerMoved += OnMoved;
        PointerReleased += OnReleased;
        PointerCaptureLost += (_, _) => Finish();
    }

    private void Highlight(bool on) => Background = on
        ? (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"]
        : new SolidColorBrush(Microsoft.UI.Colors.Transparent);

    private double Position(PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(null).Position;
        return Orientation == Orientation.Vertical ? p.X : p.Y;
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragging = CapturePointer(e.Pointer);
        _last = Position(e);
        e.Handled = true;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;
        var now = Position(e);
        var delta = now - _last;
        if (Math.Abs(delta) < 0.5) return;
        _last = now;
        Dragged?.Invoke(delta);
        e.Handled = true;
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;
        ReleasePointerCapture(e.Pointer);
        Finish();
        e.Handled = true;
    }

    private void Finish()
    {
        if (!_dragging) return;
        _dragging = false;
        Highlight(false);
        DragCompleted?.Invoke();
    }
}

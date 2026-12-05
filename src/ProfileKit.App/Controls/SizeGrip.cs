using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace ProfileKit.App.Controls;

/// <summary>
/// Waagerechter Ziehgriff mit Größenänderungs-Mauszeiger. Meldet beim Ziehen die senkrechte Verschiebung
/// seit Beginn in DIPs (positiv = nach unten). Gemessen wird gegen das Fenster, nicht gegen den Griff selbst –
/// der Griff wandert beim Ziehen mit.
/// </summary>
public sealed partial class SizeGrip : Grid
{
    private double? _startY;

    public event Action? DragStarted;
    public event Action<double>? Dragging;
    public event Action? DragCompleted;

    public SizeGrip()
    {
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeNorthSouth);
        PointerPressed += OnPressed;
        PointerMoved += OnMoved;
        PointerReleased += (_, e) => End(e);
        PointerCaptureLost += (_, e) => End(e);
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (!CapturePointer(e.Pointer)) return;
        _startY = e.GetCurrentPoint(null).Position.Y;
        DragStarted?.Invoke();
        e.Handled = true;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_startY is not { } start) return;
        Dragging?.Invoke(e.GetCurrentPoint(null).Position.Y - start);
        e.Handled = true;
    }

    private void End(PointerRoutedEventArgs e)
    {
        if (_startY is null) return;
        _startY = null;
        ReleasePointerCapture(e.Pointer);
        DragCompleted?.Invoke();
        e.Handled = true;
    }
}

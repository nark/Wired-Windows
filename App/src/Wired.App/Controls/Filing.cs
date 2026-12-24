using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Wired.Desktop.Controls;

/// <summary>Small choices of the files that the XAML asks for.</summary>
public static class Filing
{
    public static Thickness Indent(int level) => new(Math.Min(level, 24) * 20, 0, 0, 0);
    public static float Turn(bool isUnfolded) => isUnfolded ? 90 : 0;
    /// <summary>Kept in its place, so that the names stay in line.</summary>
    public static double Seen(bool isThere) => isThere ? 1 : 0;

    /// <summary>The colour of a label, from 1 to 7. Its name is said by the row.</summary>
    public static Brush Mark(uint label) => new SolidColorBrush(label switch
    {
        1 => Windows.UI.Color.FromArgb(255, 0xE8, 0x3B, 0x3B), 2 => Windows.UI.Color.FromArgb(255, 0xE8, 0x83, 0x1D), 3 => Windows.UI.Color.FromArgb(255, 0xD9, 0xB0, 0x10), 4 => Windows.UI.Color.FromArgb(255, 0x35, 0xA8, 0x4C),
        5 => Windows.UI.Color.FromArgb(255, 0x2E, 0x7F, 0xE8), 6 => Windows.UI.Color.FromArgb(255, 0x9A, 0x55, 0xD8), 7 => Windows.UI.Color.FromArgb(255, 0x8A, 0x8A, 0x8A), _ => Microsoft.UI.Colors.Transparent,
    });
}

/// <summary>The edge of a column, to be pulled. Two clicks give it back the width of its names.</summary>
public sealed partial class Grip : Grid
{
    private double? from;
    public event Action<double>? Moved;
    public event Action? Reset;
    /// <summary>Let go, after it moved.</summary>
    public event Action? Ended;

    public Grip()
    {
        Width = 9;
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        Children.Add(new Border { Width = 1, HorizontalAlignment = HorizontalAlignment.Center, Background = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"] });
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        PointerPressed += (_, e) => { from = At(e); CapturePointer(e.Pointer); e.Handled = true; };
        PointerMoved += (_, e) => { if (from is not { } before) return; var now = At(e); from = now; if (now != before) Moved?.Invoke(now - before); };
        PointerReleased += (_, e) => { if (from is not null) Ended?.Invoke(); from = null; ReleasePointerCapture(e.Pointer); };
        PointerCaptureLost += (_, _) => from = null;
        DoubleTapped += (_, e) => { e.Handled = true; Reset?.Invoke(); };
    }

    /// <summary>In the window: the grip itself moves with the column.</summary>
    private static double At(PointerRoutedEventArgs e) => e.GetCurrentPoint(null).Position.X;
}

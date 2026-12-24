using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Wired.Desktop.Controls;

/// <summary>
/// A list and what is chosen in it: side by side when there is room, one at a time otherwise. The
/// first child is the list, the second the detail.
/// </summary>
public sealed partial class ListDetail : Panel
{
    public static readonly DependencyProperty IsDetailShownProperty = DependencyProperty.Register(nameof(IsDetailShown), typeof(bool), typeof(ListDetail), new(false, Changed));
    public static readonly DependencyProperty HasListProperty = DependencyProperty.Register(nameof(HasList), typeof(bool), typeof(ListDetail), new(true, Changed));
    public static readonly DependencyProperty ListWidthProperty = DependencyProperty.Register(nameof(ListWidth), typeof(double), typeof(ListDetail), new(260.0, Changed));
    public static readonly DependencyProperty NeededWidthProperty = DependencyProperty.Register(nameof(NeededWidth), typeof(double), typeof(ListDetail), new(620.0, Changed));
    public static readonly DependencyProperty IsNarrowProperty = DependencyProperty.Register(nameof(IsNarrow), typeof(bool), typeof(ListDetail), new(false));

    /// <summary>In a narrow window: the detail rather than the list.</summary>
    public bool IsDetailShown { get => (bool)GetValue(IsDetailShownProperty); set => SetValue(IsDetailShownProperty, value); }
    /// <summary>False when there is nothing to choose.</summary>
    public bool HasList { get => (bool)GetValue(HasListProperty); set => SetValue(HasListProperty, value); }
    public double ListWidth { get => (double)GetValue(ListWidthProperty); set => SetValue(ListWidthProperty, value); }
    /// <summary>Under this width, one at a time.</summary>
    public double NeededWidth { get => (double)GetValue(NeededWidthProperty); set => SetValue(NeededWidthProperty, value); }
    /// <summary>One at a time: the detail then has a way back.</summary>
    public bool IsNarrow { get => (bool)GetValue(IsNarrowProperty); private set => SetValue(IsNarrowProperty, value); }

    /// <summary>The name under which its width is kept. Without one, the edge does not move.</summary>
    public string Key { get; set { field = value; if (value.Length > 0) Pull(); } } = "";

    private Grip? edge;
    private double? pulled;

    private void Pull()
    {
        pulled = Desk.WidthOf(Key);
        // Made last, over the two others: the first children stay the list and the detail.
        Loaded += (_, _) =>
        {
            if (edge is not null) return;
            edge = new Grip();
            edge.Moved += by => { pulled = Math.Clamp((pulled ?? ListWidth) + by, 120, Math.Max(120, ActualWidth / 2)); InvalidateMeasure(); };
            edge.Ended += () => Desk.KeepWidth(Key, pulled);
            edge.Reset += () => { pulled = null; Desk.KeepWidth(Key, null); InvalidateMeasure(); };
            Children.Add(edge);
        };
    }

    private static void Changed(DependencyObject panel, DependencyPropertyChangedEventArgs e) => ((ListDetail)panel).InvalidateMeasure();

    private (Rect List, Rect Detail) Places(Size size)
    {
        var (whole, none) = (new Rect(0, 0, size.Width, size.Height), new Rect(0, 0, 0, 0));
        if (!HasList) return (none, whole);
        if (size.Width < NeededWidth) return IsDetailShown ? (none, whole) : (whole, none);
        var width = Math.Min(pulled ?? ListWidth, size.Width / 2);
        return (new(0, 0, width, size.Height), new(width, 0, size.Width - width, size.Height));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count < 2 || double.IsInfinity(availableSize.Width) || double.IsInfinity(availableSize.Height)) return new(0, 0);
        IsNarrow = HasList && availableSize.Width < NeededWidth;
        var (list, detail) = Places(availableSize);
        foreach (var (child, place) in new[] { (Children[0], list), (Children[1], detail) })
        {
            // Out of sight, and out of the way of the keyboard and of the screen readers.
            child.Visibility = place.Width > 0 ? Visibility.Visible : Visibility.Collapsed;
            child.Measure(new(place.Width, place.Height));
        }
        if (edge is not null) { edge.Visibility = list.Width > 0 && detail.Width > 0 ? Visibility.Visible : Visibility.Collapsed; edge.Measure(new(edge.Width, availableSize.Height)); }
        return availableSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count < 2) return finalSize;
        var (list, detail) = Places(finalSize);
        Children[0].Arrange(list);
        Children[1].Arrange(detail);
        edge?.Arrange(new(Math.Max(0, list.Width - edge.Width / 2), 0, edge.Width, finalSize.Height));
        return finalSize;
    }
}

using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Wired.Desktop.Controls;

/// <summary>
/// A list whose new lines come at the top. Windows keeps in place what is under the eyes: for someone who is at the top,
/// the new line would come above it, out of sight or cut in two. They stay at the top; who has gone down is left where they are.
/// </summary>
public static class TopList
{
    private const double Near = 12;

    public static readonly DependencyProperty IsOnProperty = DependencyProperty.RegisterAttached("IsOn", typeof(bool), typeof(TopList), new(false, (target, e) => { if (e.NewValue is true) Watch((ListViewBase)target); }));
    public static bool GetIsOn(DependencyObject target) => (bool)target.GetValue(IsOnProperty);
    public static void SetIsOn(DependencyObject target, bool value) => target.SetValue(IsOnProperty, value);

    private static void Watch(ListViewBase list)
    {
        ScrollViewer? scroller = null;
        var isComing = false;
        list.Items.VectorChanged += (_, _) =>
        {
            scroller ??= Find(list);
            // Before the list has measured anything: where the user left it.
            if (isComing || scroller is null || scroller.VerticalOffset > Near) return;
            isComing = true;
            list.DispatcherQueue.Later(() => { isComing = false; scroller.ChangeView(null, 0, null, disableAnimation: true); }, "the top of a list", DispatcherQueuePriority.Low);
        };
    }

    internal static ScrollViewer? Find(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if ((child as ScrollViewer ?? Find(child)) is { } found) return found;
        }
        return null;
    }
}

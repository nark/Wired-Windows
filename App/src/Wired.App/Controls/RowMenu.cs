using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Wired.Desktop.Controls;

/// <summary>
/// The menu of a row, by the keyboard too. The menu key and Shift+F10 are given to the row the list
/// made, not to what is in it: a menu set inside would only open for the mouse.
/// </summary>
public static class RowMenu
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.RegisterAttached("IsOn", typeof(bool), typeof(RowMenu), new(false, (target, e) =>
    {
        var list = (ListViewBase)target;
        list.ContextRequested -= Requested;
        if (e.NewValue is true) list.ContextRequested += Requested;
    }));
    public static bool GetIsOn(DependencyObject target) => (bool)target.GetValue(IsOnProperty);
    public static void SetIsOn(DependencyObject target, bool value) => target.SetValue(IsOnProperty, value);

    private static void Requested(UIElement sender, ContextRequestedEventArgs e)
    {
        if (e.OriginalSource is not SelectorItem { ContentTemplateRoot: FrameworkElement { ContextFlyout: { } menu } row }) return;
        menu.ShowAt(row);
        e.Handled = true;
    }
}

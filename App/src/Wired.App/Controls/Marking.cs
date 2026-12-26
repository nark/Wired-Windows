using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>
/// The ground and the edge of a message: those of any other, a stronger edge for one that names the user, or the colour of
/// the word they watch. Under it the text stays easy to read; in a contrast theme, only the edge says it.
/// </summary>
public static class Marking
{
    /// <summary>0: ordinary. -1: it names the user. From 1: the colour of a watched word.</summary>
    public static readonly DependencyProperty OfProperty = DependencyProperty.RegisterAttached("Of", typeof(int), typeof(Marking), new(int.MinValue, (target, _) => Draw((Border)target)));
    public static int GetOf(DependencyObject target) => (int)target.GetValue(OfProperty);
    public static void SetOf(DependencyObject target, int value) => target.SetValue(OfProperty, value);

    /// <summary>It names the user, whatever the words it holds: with an edge of its own, thicker on the side.</summary>
    public static readonly DependencyProperty IsMentionProperty = DependencyProperty.RegisterAttached("IsMention", typeof(bool), typeof(Marking), new(false, (target, _) => Draw((Border)target)));
    public static bool GetIsMention(DependencyObject target) => (bool)target.GetValue(IsMentionProperty);
    public static void SetIsMention(DependencyObject target, bool value) => target.SetValue(IsMentionProperty, value);

    private static readonly DependencyProperty IsFollowedProperty = DependencyProperty.RegisterAttached("IsFollowed", typeof(bool), typeof(Marking), new(false));

    private static void Draw(Border border)
    {
        if (!(bool)border.GetValue(IsFollowedProperty))
        {
            border.SetValue(IsFollowedProperty, true);
            border.ActualThemeChanged += (sender, _) => Draw((Border)sender);
            border.Loaded += (sender, _) => Draw((Border)sender);
        }
        var (mark, isDark) = (GetOf(border), border.ActualTheme == ElementTheme.Dark);
        var isTinted = mark > 0 && mark <= WatchTint.Grounds.Count && !Paint.IsHighContrast;
        border.Background = isTinted ? Paint.Solid(WatchTint.Grounds[mark - 1].For(isDark)) : (Brush)Application.Current.Resources["CardBackgroundFillColorDefaultBrush"];
        border.BorderBrush = isTinted ? Paint.Solid(WatchTint.Edges[mark - 1].For(isDark)) : (Brush)Application.Current.Resources[mark != 0 ? "AccentFillColorDefaultBrush" : "CardStrokeColorDefaultBrush"];
        border.BorderThickness = new(mark != 0 ? 2 : 1);
        if (!GetIsMention(border)) return;
        if (!isTinted && !Paint.IsHighContrast) border.Background = Paint.Solid(MentionTint.Ground.For(isDark));
        border.BorderBrush = Paint.IsHighContrast ? Paint.Mention() : Paint.Solid(MentionTint.Edge.For(isDark));
        border.BorderThickness = new(5, 1, 1, 1);
    }
}

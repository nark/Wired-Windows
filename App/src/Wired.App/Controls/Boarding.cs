using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>A board, or the title above those of another server.</summary>
public sealed partial class BoardTemplates : DataTemplateSelector
{
    public DataTemplate? Board { get; set; }
    public DataTemplate? Section { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item is BoardModel { IsShareRoot: true } ? Section : Board;
    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}

/// <summary>A chat, or the title above those of another server.</summary>
public sealed partial class ChatTemplates : DataTemplateSelector
{
    public DataTemplate? Chat { get; set; }
    public DataTemplate? Section { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item is ChatSection ? Section : Chat;
    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}

/// <summary>Small choices of the boards that the XAML asks for.</summary>
public static class Boarding
{
    public static Thickness Indent(int level) => new(Math.Min(level, 6) * 18, 0, 0, 0);
    /// <summary>Those of a server that does not answer are paler.</summary>
    public static double Presence(bool isAway) => isAway ? 0.5 : 1;
    public static float Turn(bool isFolded) => isFolded ? -90 : 0;
    public static Brush Tile(string path) => Paint.Portrait(path);
    public static Brush TileInk() => Paint.PortraitInk();
    public static FontWeight Weight(bool isUnread) => isUnread ? FontWeights.SemiBold : FontWeights.Normal;
    public static Visibility Neither(bool first, bool second) => first || second ? Visibility.Collapsed : Visibility.Visible;
    public static Visibility Between(bool hasFirst, bool hasSecond) => hasFirst && !hasSecond ? Visibility.Visible : Visibility.Collapsed;
}

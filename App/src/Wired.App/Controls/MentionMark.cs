using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Wired.Desktop.Controls;

/// <summary>An "@" on a disc, where something that is not read names the user. The name of the row says it too, for a screen reader.</summary>
public sealed partial class MentionMark : Grid
{
    private readonly Border disc = new() { CornerRadius = new(9), MinWidth = 18, Height = 18, Padding = new(3, 0, 3, 0) };
    private readonly TextBlock sign = new() { Text = "@", FontSize = 11, FontWeight = FontWeights.Bold, IsTextScaleFactorEnabled = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, -1, 0, 0) };

    public MentionMark()
    {
        disc.Child = sign;
        Children.Add(disc);
        VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAccessibilityView(sign, AccessibilityView.Raw);
        ToolTipService.SetToolTip(disc, Desk.Texts["Mention_Mark"]);
        Colour();
        ActualThemeChanged += (_, _) => Colour();
        Loaded += (_, _) => Colour();
    }

    private void Colour() => (disc.Background, sign.Foreground) = (Paint.Mention(), Paint.MentionInk());
}

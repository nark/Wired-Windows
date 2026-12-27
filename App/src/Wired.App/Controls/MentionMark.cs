using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Wired.Desktop.Controls;

/// <summary>
/// An "@" beside the count of what is not read, when something of it names the user, and how many when there are several. The
/// name of the row says it too, for a screen reader.
/// </summary>
public sealed partial class MentionMark : Grid
{
    private readonly TextBlock sign = new() { Text = "@", FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    public MentionMark()
    {
        Children.Add(sign);
        VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetAccessibilityView(sign, AccessibilityView.Raw);
        ToolTipService.SetToolTip(this, Desk.Texts["Mention_Mark"]);
        Colour();
        ActualThemeChanged += (_, _) => Colour();
        Loaded += (_, _) => Colour();
    }

    public static readonly DependencyProperty CountProperty = DependencyProperty.Register(nameof(Count), typeof(int), typeof(MentionMark), new(1, (target, _) => ((MentionMark)target).Write()));
    /// <summary>Not given where it is not known.</summary>
    public int Count { get => (int)GetValue(CountProperty); set => SetValue(CountProperty, value); }

    public static readonly DependencyProperty IsOnIconProperty = DependencyProperty.Register(nameof(IsOnIcon), typeof(bool), typeof(MentionMark), new(false, (target, _) => ((MentionMark)target).Colour()));
    /// <summary>In the corner of the icon of a server: on a small disc of the ground of the window, to be read on any colour.</summary>
    public bool IsOnIcon { get => (bool)GetValue(IsOnIconProperty); set => SetValue(IsOnIconProperty, value); }

    /// <summary>For the button that goes to the next one too.</summary>
    internal static string Written(int count) => count <= 1 ? "@" : count > 99 ? "@ 99+" : $"@ {count}";
    private void Write() => sign.Text = IsOnIcon ? "@" : Written(Count);

    private void Colour()
    {
        Write();
        sign.Foreground = Paint.Mention(ActualTheme);
        if (!IsOnIcon) return;
        (Width, Height, CornerRadius) = (18, 18, new(9));
        Background = Paint.WindowGround(ActualTheme);
        (sign.FontSize, sign.IsTextScaleFactorEnabled, sign.Margin) = (12, false, new(0, -2, 0, 0));
    }
}

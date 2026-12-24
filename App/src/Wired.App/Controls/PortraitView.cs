using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>The picture of someone in a circle, or their initial in their colour. The name beside it says who: a screen reader skips it.</summary>
public sealed partial class PortraitView : Grid
{
    private readonly Ellipse ground = new();
    private readonly TextBlock initial = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, IsTextScaleFactorEnabled = false };

    public static readonly DependencyProperty PortraitProperty = DependencyProperty.Register(nameof(Portrait), typeof(object), typeof(PortraitView), new(null, (view, _) => ((PortraitView)view).Draw()));
    public static readonly DependencyProperty DiameterProperty = DependencyProperty.Register(nameof(Diameter), typeof(double), typeof(PortraitView), new(32.0, (view, _) => ((PortraitView)view).Draw()));

    public object? Portrait { get => GetValue(PortraitProperty); set => SetValue(PortraitProperty, value); }
    public double Diameter { get => (double)GetValue(DiameterProperty); set => SetValue(DiameterProperty, value); }

    public PortraitView()
    {
        Children.Add(ground);
        Children.Add(initial);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(this, AccessibilityView.Raw);
        Draw();
    }

    private async void Draw()
    {
        (Width, Height, initial.FontSize) = (Diameter, Diameter, Diameter * 0.42);
        var shown = Portrait as Portrait;
        initial.Text = shown?.Initial ?? "";
        ground.Fill = Paint.Portrait(shown?.Nick ?? "");
        initial.Foreground = Paint.PortraitInk();
        if (shown?.Picture is not { } data) return;
        var picture = await Pictured.Of(data);
        // Another person may have taken this place while the picture was read.
        if (picture is null || !ReferenceEquals((Portrait as Portrait)?.Picture, data)) return;
        ground.Fill = new ImageBrush { ImageSource = picture, Stretch = Stretch.UniformToFill };
        initial.Text = "";
    }
}

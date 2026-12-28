using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>A thread, a post, a file or a folder shared in a message. A double click opens it, as its button does.</summary>
public sealed partial class SharedCardView : UserControl
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(object), typeof(SharedCardView), new(null, (view, e) => ((SharedCardView)view).Changed(e.OldValue as SharedCard)));

    public SharedCardView()
    {
        InitializeComponent();
        // A view leaves the screen when one scrolls: it stops listening, or what it shows would keep it.
        Loaded += (_, _) => { if (Model is { } model) { model.PropertyChanged -= ModelChanged; model.PropertyChanged += ModelChanged; Draw(); } };
        Unloaded += (_, _) => { if (Model is { } model) model.PropertyChanged -= ModelChanged; };
        ActualThemeChanged += (_, _) => Draw();
    }

    public object? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    private SharedCard? Model => Source as SharedCard;

    private void Changed(SharedCard? former)
    {
        if (former is not null) former.PropertyChanged -= ModelChanged;
        if (Model is { } model && IsLoaded) model.PropertyChanged += ModelChanged;
        Draw();
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e) => Draw();

    private void Draw()
    {
        if (Model is not { } model) return;
        var isOut = model.IsUnavailable;
        (Dashes.Visibility, Card.BorderThickness) = (Paint.ShownIf(isOut), new(isOut ? 0 : 1));
        Icon.Glyph = model.Glyph;
        Icon.Foreground = (Brush)Application.Current.Resources[isOut ? "TextFillColorSecondaryBrush" : "AccentTextFillColorPrimaryBrush"];
        IconGround.Background = isOut || Paint.IsHighContrast ? (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"]
            : new SolidColorBrush((Windows.UI.Color)Application.Current.Resources["SystemAccentColor"]) { Opacity = 0.14 };
        (Trail.Text, Trail.Visibility) = (model.Trail, Paint.ShownIf(model.HasTrail));
        Heading.Text = model.Heading;
        (Busy.IsActive, Busy.Visibility) = (model.IsLoading, Paint.ShownIf(model.IsLoading));
        (Detail.Text, Detail.Visibility) = (model.Detail, Paint.ShownIf(model.HasDetail));
        Foot.Visibility = Paint.ShownIf(model.ShowsThreadFoot || model.ShowsFileFoot);
        (Replies.Text, Replies.Visibility) = (model.Replies, Paint.ShownIf(model.ShowsThreadFoot));
        (Open.Content, Open.Visibility) = (model.OpenText, Paint.ShownIf(model.ShowsThreadFoot));
        (Show.Content, Show.Visibility) = (model.OpenText, Paint.ShownIf(model.ShowsFileFoot));
        (Download.Content, Download.Visibility) = (model.DownloadText, Paint.ShownIf(model.CanDownload));
        AutomationProperties.SetName(Card, model.Spoken);
    }

    private void OpenClicked(object sender, RoutedEventArgs e) => Model?.Open();

    private void CardDoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
    {
        if (Model is not { CanOpen: true } model) return;
        e.Handled = true;
        model.Open();
    }

    /// <summary>A file already downloaded is shown where it is rather than downloaded again.</summary>
    private void DownloadClicked(object sender, RoutedEventArgs e)
    {
        if (Model is not { } model) return;
        var there = Path.Combine(Desk.Downloads, model.Name);
        if (model.Name.Length > 0 && File.Exists(there)) Desk.ShowInFolder(there); else model.Download(Desk.Downloads);
    }

    private void MenuOpening(object? sender, object e)
    {
        var menu = (MenuFlyout)sender!;
        menu.Items.Clear();
        if (Model is not { } model) return;
        void Item(string text, string glyph, Action action)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        if (model.CanOpen) Item(model.OpenText, "\uE8A7", model.Open);
        Item(model.CopyText, "\uE71B", () => Desk.Copy(model.LinkText));
    }
}

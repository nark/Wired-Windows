using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>A picture of the web, under the message that names it: a button that says which site would be asked, then the picture.</summary>
public sealed partial class WebPictureView : UserControl
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(object), typeof(WebPictureView), new(null, (view, e) => ((WebPictureView)view).SourceChanged(e.OldValue as WebPicture)));

    public WebPictureView()
    {
        InitializeComponent();
        // As an attachment: out of the screen, it stops listening.
        Loaded += (_, _) => { if (Model is { } model) { model.PropertyChanged -= ModelChanged; model.PropertyChanged += ModelChanged; model.Seen(); Draw(); } };
        Unloaded += (_, _) => { if (Model is { } model) model.PropertyChanged -= ModelChanged; };
    }

    public object? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    private WebPicture? Model => Source as WebPicture;

    private void SourceChanged(WebPicture? former)
    {
        if (former is not null) former.PropertyChanged -= ModelChanged;
        Drawing.Source = null;
        if (Model is { } model && IsLoaded) { model.PropertyChanged += ModelChanged; model.Seen(); }
        Draw();
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e) => Draw();

    private async void Draw()
    {
        if (Model is not { } model) return;
        (Words.Text, Problem.Text, Problem.Visibility) = (model.ButtonText, model.Problem ?? "", Paint.Shown(model.Problem));
        AutomationProperties.SetName(Ask, model.ButtonText);
        AutomationProperties.SetName(Picture, model.AccessibleName);
        ToolTipService.SetToolTip(Ask, model.Address.AbsoluteUri);
        Ask.Visibility = Paint.ShownIf(model.CanShow);
        (Coming.IsActive, Coming.Visibility) = (model.IsLoading, Paint.ShownIf(model.IsLoading));
        Picture.Visibility = Paint.ShownIf(model.IsShown);
        if (model.Data is not { } data) { Drawing.Source = null; return; }
        var picture = await Pictured.Large(data);
        // Another one may have taken this place while the picture was read.
        if (Model != model) return;
        if (picture is null) model.Unreadable(); else Drawing.Source = picture;
    }

    private void AskClicked(object sender, RoutedEventArgs e) => Model?.Show();
    private void PictureClicked(object sender, RoutedEventArgs e) { if (Model is { } model) Desk.Show(model); }
}

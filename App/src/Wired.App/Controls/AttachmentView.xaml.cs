using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>A picture, in a place of its own size before it comes; or a file, to be saved. Nothing is opened from here.</summary>
public sealed partial class AttachmentView : UserControl
{
    private const double Widest = 320, Highest = 260;

    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(object), typeof(AttachmentView), new(null, (view, e) => ((AttachmentView)view).Changed(e.OldValue as AttachmentModel)));

    public AttachmentView()
    {
        InitializeComponent();
        // A view leaves the screen when one scrolls: it stops listening, or what it shows would keep it.
        Loaded += (_, _) => { if (Model is { } model) { model.PropertyChanged -= ModelChanged; model.PropertyChanged += ModelChanged; model.Show(); Draw(); } };
        Unloaded += (_, _) => { if (Model is { } model) model.PropertyChanged -= ModelChanged; };
    }

    public object? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    private AttachmentModel? Model => Source as AttachmentModel;

    private void Changed(AttachmentModel? former)
    {
        if (former is not null) former.PropertyChanged -= ModelChanged;
        Drawing.Source = null;
        if (Model is { } model && IsLoaded) { model.PropertyChanged += ModelChanged; model.Show(); }
        Draw();
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e) => Draw();

    private async void Draw()
    {
        if (Model is not { } model) return;
        (Picture.Visibility, File.Visibility) = (Paint.ShownIf(model.ShowsPicture), Paint.ShownIf(model.ShowsFile));
        (Title.Text, Detail.Text) = (model.Name, model.Detail);
        (Busy.IsActive, Busy.Visibility) = (model.IsBusy, Paint.ShownIf(model.IsBusy));
        Again.Visibility = Paint.ShownIf(model.CanTryAgain);
        Save.Visibility = Paint.ShownIf(!model.IsBusy && !model.IsSaved && !model.CanTryAgain && !model.IsGone);
        Open.Visibility = Paint.ShownIf(!model.IsBusy && model.IsSaved);
        AutomationProperties.SetName(Picture, model.AccessibleName);
        var width = Math.Min(Widest, Highest * model.Ratio);
        (Frame.Width, Frame.Height) = (width, width / model.Ratio);
        if (!model.ShowsPicture || model.Preview is not { } data) { Coming.IsActive = model.ShowsPicture; return; }
        var picture = await Pictured.Large(data);
        // Another one may have taken this place while the picture was read.
        if (Model != model) return;
        (Coming.IsActive, Drawing.Source) = (false, picture);
        if (picture is null) return;
        // Its true shape, when the message did not say it.
        var ratio = Math.Clamp((double)picture.PixelWidth / Math.Max(1, picture.PixelHeight), 0.4, 3);
        width = Math.Min(Widest, Highest * ratio);
        if (Math.Abs(Frame.Width - width) > 1 || Math.Abs(Frame.Height - width / ratio) > 1) (Frame.Width, Frame.Height) = (width, width / ratio);
    }

    private void PictureClicked(object sender, RoutedEventArgs e) { if (Model is { } model) Desk.Show(model); }
    private void SaveClicked(object sender, RoutedEventArgs e) => Model?.Save(Desk.Downloads);
    private void AgainClicked(object sender, RoutedEventArgs e) => Model?.TryAgain();
    private async void SaveAsClicked(object sender, RoutedEventArgs e) { if (Model is { } model && await Desk.PickNewFile(AttachmentStore.SafeName(model.Name)) is { } path) model.SaveAs(path); }
    private void FolderClicked(object sender, RoutedEventArgs e) { if (Model?.SavedPath is { } path) Desk.ShowInFolder(path); }
}

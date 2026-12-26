using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

/// <summary>A new version, what it changes, and its installation. Nothing starts here without a click.</summary>
public sealed partial class UpdateView : UserControl, ISheet
{
    internal Updates Updates { get; }

    internal UpdateView(Updates updates)
    {
        Updates = updates;
        InitializeComponent();
        Now.Text = Desk.Texts.Format(updates.IsPortable ? "Update_NowPortable" : "Update_Now", Desk.Version);
        Install.Visibility = Paint.ShownIf(!updates.IsPortable);
        updates.PropertyChanged += Follow;
        Show();
    }

    private void Follow(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName is nameof(Updates.Found) or nameof(Updates.State)) Show(); }

    private void Show()
    {
        Notes.ItemsSource = Updates.Found?.Notes;
        // The way by hand: always for a folder that was extracted, and for one that was installed when it did not work.
        Page.Visibility = Paint.ShownIf(Updates.Found is not null && (Updates.IsPortable || Updates.State == UpdateState.Failed));
    }

#pragma warning disable CA1822 // The code made from the XAML calls it on the view.
    private async void PageClicked(object sender, RoutedEventArgs e) => await Windows.System.Launcher.LaunchUriAsync(Wired.ViewModels.Updates.Page);
#pragma warning restore CA1822

    string ISheet.Title => Desk.Texts["Update_Title"];
    bool ISheet.HasChanges => false;
#pragma warning disable CS0067 // Its window is closed by the user, or with the main one.
    public event Action? Done;
#pragma warning restore CS0067
    void ISheet.Gone() => Updates.PropertyChanged -= Follow;
}

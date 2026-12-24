using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>The files that wait beside a text, and the question about those that may tell where they were taken.</summary>
public sealed partial class DraftFilesView : UserControl
{
    private DraftFiles? files;

    public DraftFilesView() => InitializeComponent();

    public DraftFiles? Files { get => files; set { if (files == value) return; files = value; Bindings.Update(); } }

    private void AcceptClicked(object sender, RoutedEventArgs e) => files?.Accept();
    private void RefuseClicked(object sender, RoutedEventArgs e) => files?.Refuse();
    private void RemoveFileClicked(object sender, RoutedEventArgs e) => files?.Remove((DraftFile)((FrameworkElement)sender).Tag);
}

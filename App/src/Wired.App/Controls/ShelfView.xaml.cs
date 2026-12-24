using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

public sealed partial class ShelfView : UserControl
{
    private Shelf? shelf;
    public ShelfView() => InitializeComponent();
    public Shelf? Shelf { get => shelf; set { shelf = value; Bindings.Update(); } }
    private void WayClicked(object sender, RoutedEventArgs e) => shelf?.TakeWay();
    private void RetryClicked(object sender, RoutedEventArgs e) => shelf?.Load();
}

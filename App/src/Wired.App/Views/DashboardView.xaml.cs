using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wired.Desktop.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

/// <summary>How the server is doing, and what to look at: the first part of the administration.</summary>
public sealed partial class DashboardView : UserControl
{
    private ServerModel? server;

    /// <summary>A figure or a line leads to the part that tells more.</summary>
    internal event Action<AdministrationPart>? PartAsked;
    internal event Action<string>? BanAsked;

    public DashboardView() => InitializeComponent();

    private DashboardModel? Model => server?.Administration.Dashboard;

    internal ServerModel? Server
    {
        get => server;
        set
        {
            if (server == value) return;
            if (Model is { } former) former.PropertyChanged -= Changed;
            server = value;
            if (Model is { } model) model.PropertyChanged += Changed;
            Show();
        }
    }

    private void Changed(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName is nameof(DashboardModel.HasNotChecked)) Show(); }

    internal void Show()
    {
        if (Model is not { } model || server is null) return;
        ServerName.Text = server.ServerName;
        ServerLine.Text = model.ServerLine;
        Updated.Text = model.Updated;
        Tiles.ItemsSource = model.Tiles;
        Concerns.ItemsSource = model.Concerns;
        (NotChecked.Text, NotChecked.Visibility) = (model.NotChecked, Paint.ShownIf(model.HasNotChecked));
        Days.ItemsSource = model.MayActs ? model.Days : null;
        (Days.Visibility, ChartMissing.Visibility) = (Paint.ShownIf(model.MayActs), Paint.HiddenIf(model.MayActs));
        var connected = model.Connected;
        Connected.ItemsSource = connected;
        (More.Text, More.Visibility) = (model.More, Paint.Shown(model.More));
        Nobody.Visibility = Paint.ShownIf(connected.Count == 0);
        PeopleCard.Visibility = Paint.ShownIf(model.MayActivity);
        var recent = model.Recent;
        Recent.ItemsSource = recent;
        NoRecent.Visibility = Paint.ShownIf(recent.Count == 0);
        RecentCard.Visibility = WeekCard.Visibility = Paint.ShownIf(model.MayActs);
        Week.ItemsSource = model.Week;
        Arrange(ActualWidth);
    }

    /// <summary>Side by side when there is room, one under the other when the window is narrow.</summary>
    private void Arrange(double width)
    {
        var isWide = width >= 760;
        Cards.ColumnDefinitions[1].Width = isWide ? new GridLength(280) : new GridLength(0);
        Cards.ColumnSpacing = isWide ? 12 : 0;
        foreach (var (card, wideRow, narrowRow, isSide) in new (FrameworkElement, int, int, bool)[] { (ChartCard, 0, 0, false), (PeopleCard, 0, 1, true), (RecentCard, 1, 2, false), (WeekCard, 1, 3, true) })
        {
            Grid.SetRow(card, isWide ? wideRow : narrowRow);
            Grid.SetColumn(card, isWide && isSide ? 1 : 0);
        }
    }

    private void SizeWasChanged(object sender, SizeChangedEventArgs e) => Arrange(e.NewSize.Width);
    private void RefreshClicked(object sender, RoutedEventArgs e) => Model?.Shelf.Load();
    private void TileClicked(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).DataContext is TileModel { Part: { } part }) PartAsked?.Invoke(part); }
    private void ConcernClicked(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).DataContext is ConcernModel { Part: { } part }) PartAsked?.Invoke(part); }
    private void BanClicked(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).DataContext is ConcernModel { Address: { } address }) BanAsked?.Invoke(address); }
    private void AllActsClicked(object sender, RoutedEventArgs e) => PartAsked?.Invoke(AdministrationPart.Acts);
}

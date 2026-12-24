using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

/// <summary>What comes and goes, on all the servers: under the button of the main window, or in a window of its own.</summary>
public sealed partial class TransfersView : UserControl, ISheet
{
    private readonly bool isApart;
    internal TransfersCenter Center { get; }

    internal TransfersView(TransfersCenter center, bool isApart)
    {
        (Center, this.isApart) = (center, isApart);
        InitializeComponent();
        Apart.Visibility = Paint.HiddenIf(isApart);
    }

    string ISheet.Title => Desk.Texts["Transfers_Word"];
    bool ISheet.HasChanges => false;
    public event Action? Done;
    void ISheet.Gone() { }

    internal event Action? ApartAsked;
    private void ApartClicked(object sender, RoutedEventArgs e) { Done?.Invoke(); ApartAsked?.Invoke(); }
#pragma warning disable CA1822 // The code made from the XAML calls them on the view.
    private void FolderClicked(object sender, RoutedEventArgs e) => Desk.OpenFolder(Desk.Downloads);
    private void ShowClicked(object sender, RoutedEventArgs e) => Desk.ShowInFolder(((TransferModel)((FrameworkElement)sender).Tag).LocalPath);
#pragma warning restore CA1822

    private void ServerClicked(object sender, RoutedEventArgs e) => ShowOnServer((TransferModel)((FrameworkElement)sender).Tag);

    /// <summary>In the main window, which comes forward: this may be another one.</summary>
    private void ShowOnServer(TransferModel transfer)
    {
        if (!isApart) Done?.Invoke();
        transfer.ShowOnServer();
    }

    private void CancelClicked(object sender, RoutedEventArgs e) => GiveUp((FrameworkElement)sender, [(TransferModel)((FrameworkElement)sender).Tag]);

    /// <summary>At once when nothing is lost; otherwise asked beside the row, where the hand is.</summary>
    private static void GiveUp(FrameworkElement at, List<TransferModel> all)
    {
        void Do() { foreach (var transfer in all) if (transfer.CanGiveUp) transfer.Cancel.Execute(null); }
        if (!all.Any(transfer => transfer.CanGiveUp && transfer.HasMuch)) { Do(); return; }
        var sure = new Button { Content = Desk.Texts["Transfers_GiveUpButton"], HorizontalAlignment = HorizontalAlignment.Right };
        var question = new Flyout { Content = new StackPanel { Spacing = 12, MaxWidth = 280, Children = { new TextBlock { Text = all.Count == 1 ? Desk.Texts["Transfers_GiveUp"] : Desk.Texts.Format("Transfers_GiveUpMany", all.Count), TextWrapping = TextWrapping.Wrap }, sure } } };
        sure.Click += (_, _) => { question.Hide(); Do(); };
        question.ShowAt(at);
    }

    private List<TransferModel> Chosen => [.. List.SelectedItems.OfType<TransferModel>()];

    private void ListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var chosen = Chosen;
        switch (e.Key)
        {
            case VirtualKey.Space: foreach (var transfer in chosen) if (transfer.IsOver) transfer.Retry.Execute(null); else transfer.Pause.Execute(null); break;
            case VirtualKey.Delete: if (chosen.Count > 0) GiveUp(List.ContainerFromItem(chosen[0]) as FrameworkElement ?? List, chosen); break;
            case VirtualKey.Enter when chosen is [{ CanShowFile: true } one]: Desk.ShowInFolder(one.LocalPath); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>About all that is chosen, or the row alone when it is not part of it.</summary>
    private void MenuOpening(object? sender, object e)
    {
        var menu = (MenuFlyout)sender!;
        menu.Items.Clear();
        if (menu.Target.DataContext is not TransferModel row) return;
        var all = Chosen.Contains(row) ? Chosen : [row];
        void Item(string key, bool isPossible, Action<TransferModel> act)
        {
            if (!isPossible) return;
            var item = new MenuFlyoutItem { Text = Desk.Texts[key] };
            item.Click += (_, _) => { foreach (var transfer in all) act(transfer); };
            menu.Items.Add(item);
        }
        Item("TransferMenu_Pause", all.Exists(transfer => !transfer.IsOver), transfer => transfer.Pause.Execute(null));
        Item("TransferMenu_Resume", all.Exists(transfer => transfer.CanRetry), transfer => transfer.Retry.Execute(null));
        Item("TransferMenu_Folder", all is [{ CanShowFile: true }], transfer => Desk.ShowInFolder(transfer.LocalPath));
        Item("TransferMenu_Server", all is [{ CanShowOnServer: true }], ShowOnServer);
        if (all.Exists(transfer => transfer.CanGiveUp))
        {
            var item = new MenuFlyoutItem { Text = Desk.Texts["TransferMenu_Cancel"] };
            var target = menu.Target;
            item.Click += (_, _) => GiveUp(target, all);
            menu.Items.Add(item);
        }
        Item("TransferMenu_Remove", all.TrueForAll(transfer => transfer.IsFinished), transfer => transfer.Forget());
    }
}

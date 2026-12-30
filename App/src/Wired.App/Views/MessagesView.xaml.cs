using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

public sealed partial class MessagesView : UserControl
{
    private ServerModel? server;
    private ConversationModel? talk;

    internal event Action<ConversationsModel>? NewAsked;
    internal event Action<ConversationsModel, ConversationModel>? RemoveAsked;
    internal event Action<ServerModel, Concerned>? ReportAsked;
    private void Report(ServerModel here, Concerned person) => ReportAsked?.Invoke(here, person);
    internal ITexts? Texts { get; set; }

    public MessagesView()
    {
        InitializeComponent();
        Composer.TakeDrops();
        Lines.MenuFilled += (menu, line) => { if (server is { } here && talk is { } shown) Controls.PersonActs.Add(menu, here, here.About(shown, line), Report); };
        finder = new(FindField, text => { server?.MessageSearch.Find(text); Found.Visibility = Paint.ShownIf(text.Trim().Length > 0); });
        Panes.SizeChanged += (_, _) => ChooseFirst();
    }

    private readonly Controls.Finder finder;
    /// <summary>Ctrl+F.</summary>
    internal void FocusSearch() => FindField.Focus(FocusState.Keyboard);
    /// <summary>Where the answer to the conversation shown is written.</summary>
    internal void Reply() => Composer.FocusInput();

    internal ConversationsModel? Messages => server?.Messages;
    internal ConversationModel? Talk => talk;

    internal ServerModel? Server
    {
        get => server;
        set
        {
            if (server == value) return;
            if (server is not null) { server.PropertyChanged -= ServerChanged; server.Messages.PropertyChanged -= MessagesChanged; }
            server = value;
            if (server is not null) { server.PropertyChanged += ServerChanged; server.Messages.PropertyChanged += MessagesChanged; }
            Lines.Palette = server?.Palette;
            Found.Source = server?.MessageSearch;
            FindField.Text = server?.MessageSearch.Words ?? "";
            Found.Visibility = Paint.ShownIf(server is { MessageSearch.IsSearching: true });
            Show();
        }
    }

    private void ServerChanged(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName is nameof(ServerModel.Palette) or "") Lines.Palette = server?.Palette; }
    private void MessagesChanged(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName is nameof(ConversationsModel.Selected) or "") Show(); }
    private void TalkChanged(object? sender, PropertyChangedEventArgs e) => ShowPresence();

    private void Show()
    {
        if (talk is not null) talk.PropertyChanged -= TalkChanged;
        talk = Messages?.Selected;
        if (talk is not null) talk.PropertyChanged += TalkChanged;
        Bindings.Update();
        Lines.Transcript = talk?.Transcript;
        Composer.Source = talk;
        All.SelectedItem = talk;
        ShowPresence();
        ChooseFirst();
    }

    /// <summary>With room for both, something to read stands beside the list. In a narrow window, the list comes first.</summary>
    private void ChooseFirst()
    {
        if (server is { Section: Section.Messages, Messages: { Selected: null, All: [var first, ..] } messages } && Panes.ActualWidth >= Panes.NeededWidth) messages.Selected = first;
    }

    private void ShowPresence() => PresenceText.Text = talk?.Presence switch
    {
        Presence.Connected => Texts?["Person_Connected"], Presence.Absent => Texts?["Person_NotConnected"], _ => "",
    } ?? "";

    private void ConversationChosen(object sender, SelectionChangedEventArgs e) { if (Messages is not null && All.SelectedItem is ConversationModel chosen) Messages.Selected = chosen; }
    private void BackClicked(object sender, RoutedEventArgs e) { if (Messages is not null) Messages.Selected = null; }
    private void AnnouncementsClicked(object sender, RoutedEventArgs e) => Messages?.ShowAnnouncements();
    private void NewClicked(object sender, RoutedEventArgs e) { if (Messages is not null) NewAsked?.Invoke(Messages); }
    private void TalkMenuOpening(object? sender, object e)
    {
        var menu = (MenuFlyout)sender!;
        while (menu.Items.Count > 1) menu.Items.RemoveAt(1);
        if (server is { } here && menu.Items[0].Tag is ConversationModel chosen) Controls.PersonActs.Add(menu, here, here.About(chosen), Report);
    }
    private void RemoveClicked(object sender, RoutedEventArgs e) { if (Messages is not null) RemoveAsked?.Invoke(Messages, (ConversationModel)((FrameworkElement)sender).Tag); }
}

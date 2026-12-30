using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Wired.Desktop.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

public sealed partial class ChatView : UserControl
{
    private const double UsualPeople = 210;
    /// <summary>Under this width, the people come over the chat instead of beside it.</summary>
    private const double RoomForPeople = 600;

    private ServerModel? server;
    private ChatModel? chat;
    private bool wantsPeople;

    internal event Action<PersonModel>? AboutAsked;
    internal event Action<ServerModel, Concerned>? ReportAsked;
    private void Report(ServerModel here, Concerned person) => ReportAsked?.Invoke(here, person);
    internal event Action<ChatModel>? TopicAsked;
    internal event Action<ChatModel>? GuestAsked;
    internal event Action<ServerModel>? PublicChatAsked;
    internal event Action<ChatModel>? DeleteChatAsked;
    internal event Action<ChatModel>? ShareChatAsked;
    internal event Action<ChatSection>? HideChatsAsked;
    internal event Action<ServerModel, PersonModel, ChatModel, ModerationKind>? ModerationAsked;

    public ChatView()
    {
        InitializeComponent();
        Listen(People, () => { });
        Lines.MenuFilled += (menu, line) => { if (server is { } here && chat is { } shown) PersonActs.Add(menu, here, here.About(shown, line), Report); };
        Composer.TakeDrops();
        wantsPeople = Desk.WidthOf("no people") is null;
        People.Width = Desk.WidthOf("people") ?? UsualPeople;
        PeopleEdge.Moved += by => People.Width = Math.Clamp(People.Width - by, 140, 420);
        PeopleEdge.Ended += () => Desk.KeepWidth("people", People.Width);
        PeopleEdge.Reset += () => { People.Width = UsualPeople; Desk.KeepWidth("people", null); };
        finder = new(FindField, text => server?.ChatSearch.Find(text));
        Found.Opened += () => Find(isShown: false);
    }

    // Looking for something that was said

    private readonly Finder finder;

    /// <summary>Ctrl+F.</summary>
    internal void FocusSearch() => Find(isShown: true);

    private void Find(bool isShown)
    {
        (Finding.Visibility, FindToggle.IsChecked) = (Paint.ShownIf(isShown), isShown);
        if (isShown) FindField.Focus(FocusState.Keyboard);
    }

    private void FindClicked(object sender, RoutedEventArgs e) => Find(FindToggle.IsChecked == true);
    private void FindingKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Escape) return;
        e.Handled = true;
        Find(isShown: false);
        Composer.FocusInput();
    }

    internal ChatModel? Chat => chat;
    internal TranscriptView Transcript => Lines;

    internal ServerModel? Server
    {
        get => server;
        set
        {
            if (server == value) return;
            if (server is not null) { server.PropertyChanged -= ServerChanged; server.ChatsListed -= Choose; }
            server = value;
            if (server is not null) { server.PropertyChanged += ServerChanged; server.ChatsListed += Choose; }
            Lines.Palette = server?.Palette;
            Found.Source = server?.ChatSearch;
            FindField.Text = server?.ChatSearch.Words ?? "";
            Find(isShown: false);
            Show();
        }
    }

    private void ServerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ServerModel.SelectedChat) or "") Show();
        if (e.PropertyName is nameof(ServerModel.Palette) or "") Lines.Palette = server?.Palette;
    }

    private void Show()
    {
        chat = server?.SelectedChat;
        Bindings.Update();
        Lines.Transcript = chat?.Transcript;
        Composer.Source = chat;
        People.Chat = chat;
        Choose();
        ShowPeople();
    }

    /// <summary>Under a folded title, none is the chosen one.</summary>
    private void Choose() => Chats.SelectedItem = chat is not null && server?.ListedChats.Contains(chat) == true ? chat : null;

    // The titles of the other servers

    private void SectionTapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        // Its buttons do what they say.
        for (var at = e.OriginalSource as DependencyObject; at is not null && !ReferenceEquals(at, sender); at = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(at)) if (at is Button) return;
        if (((FrameworkElement)sender).DataContext is ChatSection section) server?.Fold(section, !section.IsFolded);
    }

    private void FoldClicked(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).Tag is ChatSection section) server?.Fold(section, !section.IsFolded); }

    private void SectionMenuOpening(object? sender, object e)
    {
        var menu = (MenuFlyout)sender!;
        menu.Items.Clear();
        if (menu.Target.DataContext is not ChatSection { CanHide: true } section) return;
        var item = new MenuFlyoutItem { Text = Desk.Texts["BoardMenu_Hide"] };
        item.Click += (_, _) => HideChatsAsked?.Invoke(section);
        menu.Items.Add(item);
    }

    private void ShareClicked(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.DataContext is ChatModel here) ShareChatAsked?.Invoke(here); }

    private void ChatChosen(object sender, SelectionChangedEventArgs e)
    {
        // A title is passed by: what is read stays the chosen one.
        if (Chats.SelectedItem is ChatSection) { DispatcherQueue.Later(Choose, "a title of the chats"); return; }
        if (server is null || Chats.SelectedItem is not ChatModel chosen || !server.Chats.Contains(chosen)) return;
        if (chosen != chat) Panes.IsDetailShown = true;
        server.SelectedChat = chosen;
    }

    private void Listen(PeopleList list, Action done)
    {
        list.WriteAsked += person => { done(); Write(person); };
        list.ReportAsked += (here, person) => { done(); Report(here, person); };
        list.AboutAsked += person => { done(); AboutAsked?.Invoke(person); };
        list.InviteAsked += person => { done(); server?.CreatePrivate(person); };
        list.ModerationAsked += (person, where, kind) => { done(); if (server is not null) ModerationAsked?.Invoke(server, person, where, kind); };
    }

    private void MoreOpening(object? sender, object e)
    {
        var menu = (MenuFlyout)sender!;
        menu.Items.Clear();
        if (server is not { } here || chat is not { } shown) return;
        void Item(string key, bool isShown, Action action)
        {
            if (!isShown) return;
            var item = new MenuFlyoutItem { Text = Desk.Texts[key] };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Item("ChatMenu_Topic", !shown.IsPrivate, () => TopicAsked?.Invoke(shown));
        Item("ChatMenu_Invite", shown.CanInvite, () => GuestAsked?.Invoke(shown));
        Item("ChatMenu_History", !shown.IsPrivate, () => Desk.ShowHistory(shown));
        if (shown.CanJoinAtStart)
        {
            var start = new ToggleMenuFlyoutItem { Text = Desk.Texts["ChatMenu_AtStart"], IsChecked = shown.JoinsAtStart };
            start.Click += (_, _) => shown.JoinsAtStart = !shown.JoinsAtStart;
            menu.Items.Add(start);
        }
        Item("BoardMenu_Share", shown.CanShare, () => ShareChatAsked?.Invoke(shown));
        Item("ChatMenu_Leave", shown.Leave.CanExecute(null), () => shown.Leave.Execute(null));
        Item("ChatMenu_Delete", shown.CanDelete, () => DeleteChatAsked?.Invoke(shown));
        if (here.CanCreatePrivate || here.CanCreatePublic) menu.Items.Add(new MenuFlyoutSeparator());
        Item("ChatMenu_NewPrivate", here.CanCreatePrivate, () => here.CreatePrivate());
        Item("ChatMenu_NewPublic", here.CanCreatePublic, () => PublicChatAsked?.Invoke(here));
    }

    // Someone let go on a private chat is invited to it

    private void PersonOver(object sender, DragEventArgs e)
    {
        if (PeopleList.Held is null || (sender as FrameworkElement)?.DataContext is not ChatModel { CanInvite: true } there) return;
        (e.AcceptedOperation, e.Handled) = (Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy, true);
        (e.DragUIOverride.Caption, e.DragUIOverride.IsCaptionVisible) = (Desk.Texts.Format("Drop_Invite", there.Name), true);
    }

    private void PersonDropped(object sender, DragEventArgs e)
    {
        if (PeopleList.Held is not { } person || (sender as FrameworkElement)?.DataContext is not ChatModel { CanInvite: true } there) return;
        e.Handled = true;
        there.Invite(person.Id, problem => { if (problem is not null) server?.Say(problem); });
    }

    private void BackClicked(object sender, RoutedEventArgs e) => Panes.IsDetailShown = false;
    private void CloseClicked(object sender, RoutedEventArgs e) { if (server is not null && chat is not null) server.CloseChat(chat); }
    private void SubjectClicked(object sender, RoutedEventArgs e) { if (chat is not null) TopicAsked?.Invoke(chat); }
    private void Write(PersonModel person) => server?.WriteTo(person);

    // The people

    private bool HasRoom => Detail.ActualWidth >= RoomForPeople;
    private void DetailSizeChanged(object sender, SizeChangedEventArgs e) => ShowPeople();

    private void ShowPeople()
    {
        People.Visibility = PeopleEdge.Visibility = Paint.ShownIf(wantsPeople && HasRoom);
        PeopleToggle.IsChecked = wantsPeople && HasRoom;
    }

    /// <summary>From the menus, as from its button.</summary>
    internal void TogglePeople() { PeopleToggle.IsChecked = !PeopleToggle.IsChecked; PeopleClicked(PeopleToggle, new RoutedEventArgs()); }

    private void PeopleClicked(object sender, RoutedEventArgs e)
    {
        if (HasRoom)
        {
            wantsPeople = !wantsPeople;
            Desk.KeepWidth("no people", wantsPeople ? null : 1);
            ShowPeople();
            return;
        }
        PeopleToggle.IsChecked = false;
        var list = new PeopleList { Chat = chat, Width = 260, MaxHeight = 420 };
        var flyout = new Flyout { Content = list, Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        Listen(list, flyout.Hide);
        flyout.ShowAt(PeopleToggle);
    }
}

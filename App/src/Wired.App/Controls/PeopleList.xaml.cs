using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>Those who are in a chat. A click on someone writes to them, as Enter does.</summary>
public sealed partial class PeopleList : UserControl
{
    private ChatModel? chat;
    public PeopleList() => InitializeComponent();
    public ChatModel? Chat
    {
        get => chat;
        set
        {
            if (chat == value) return;
            if (chat is not null) chat.AbsentChanged -= ShowAway;
            chat = value;
            if (chat is not null) chat.AbsentChanged += ShowAway;
            Bindings.Update();
            ShowAway();
        }
    }

    private void ShowAway()
    {
        var away = chat?.Absent ?? [];
        Away.Visibility = Paint.ShownIf(away.Count > 0);
        Away.Header = Desk.Texts.Format("People_Absent", away.Count);
        if (AwayList.ItemsSource is not IReadOnlyList<Recipient> shown || !shown.Select(person => (person.Login, person.Nick)).SequenceEqual(away.Select(person => (person.Login, person.Nick)))) AwayList.ItemsSource = away;
        AwayList.IsItemClickEnabled = chat is { CanWriteToAbsent: true };
    }

    private void AbsentClicked(object sender, ItemClickEventArgs e) { if (e.ClickedItem is Recipient person) chat?.WriteTo(person); }

    /// <summary>Who the mouse holds, to be let go on a private chat.</summary>
    internal static PersonModel? Held { get; private set; }

    private void PersonTaken(object sender, DragItemsStartingEventArgs e)
    {
        if (e.Items is not [PersonModel { CanBeInvited: true } person]) { e.Cancel = true; return; }
        Held = person;
        e.Data.SetText(person.Nick);
        e.Data.RequestedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
    }

#pragma warning disable CA1822 // The code made from the XAML calls it on the view.
    private void PersonLetGo(ListViewBase sender, DragItemsCompletedEventArgs e) => Held = null;
#pragma warning restore CA1822

    internal event Action<ServerModel, Concerned>? ReportAsked;
    internal event Action<PersonModel>? WriteAsked;
    internal event Action<PersonModel>? AboutAsked;

    private void PersonClicked(object sender, ItemClickEventArgs e) { if (e.ClickedItem is PersonModel { CanBeWritten: true } person) WriteAsked?.Invoke(person); }
    private void MenuOpening(object? sender, object e)
    {
        var menu = (MenuFlyout)sender!;
        menu.Items.Clear();
        if (chat is not { } here || menu.Target.DataContext is not PersonModel person) return;
        void Item(string key, bool isShown, Action action)
        {
            if (!isShown) return;
            var item = new MenuFlyoutItem { Text = Desk.Texts[key] };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Item("PersonMenu_Write", person.CanBeWritten, () => WriteAsked?.Invoke(person));
        Item("PersonMenu_About", true, () => AboutAsked?.Invoke(person));
        Item("PersonMenu_Invite", person.CanBeInvited, () => InviteAsked?.Invoke(person));
        var acts = new[] { (ModerationKind.Kick, person.CanBeKicked(here)), (ModerationKind.Disconnect, person.CanBeDisconnected), (ModerationKind.Ban, person.CanBeBanned) }.Where(act => act.Item2).ToList();
        if (acts.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
        foreach (var (kind, _) in acts) Item($"PersonMenu_{kind}", true, () => ModerationAsked?.Invoke(person, here, kind));
        PersonActs.Add(menu, here.On, here.On.About(person), (server, concerned) => ReportAsked?.Invoke(server, concerned));
    }

    internal event Action<PersonModel>? InviteAsked;
    internal event Action<PersonModel, ChatModel, ModerationKind>? ModerationAsked;
}

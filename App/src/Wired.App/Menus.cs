using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Wired.Desktop.Views;
using Wired.ViewModels;

namespace Wired.Desktop;

/// <summary>What an action does, and whether it can now.</summary>
internal readonly record struct Act(Func<bool> Can, Action Do);

/// <summary>
/// The menus of a window that shows servers, under its title bar, and its shortcuts: both made from the catalogue of the
/// actions (actions.json, shared by every client), with the shortcuts the user chose, which count at once. The menus act on
/// the server of this window. An action of a section (boards, files…) works only while that section is shown, from its menu
/// as from its key: elsewhere it is greyed.
/// </summary>
internal sealed class Menus
{
    private readonly AppModel model;
    private readonly Hands hands;
    private readonly ServerView view;
    private readonly Window? window;
    private readonly FrameworkElement root;
    private readonly MenuBar bar;
    private readonly bool isMain;
    private readonly Action close;
    private readonly Action<int>? move;
    private readonly ITexts texts = Desk.Texts;
    private readonly Dictionary<string, Act> acts;
    private readonly List<(CatalogAction Action, MenuFlyoutItem Item)> items = [];
    private readonly List<(MenuFlyoutItem Item, Func<TextBox, bool> Can, Action<TextBox> Do)> editing = [];
    private readonly List<KeyboardAccelerator> keys = [];
    private readonly Dictionary<string, Action<ServerModel>> lists;
    private readonly List<(string Id, MenuFlyoutSubItem Item)> submenus = [];
    /// <summary>What the catalogue does not hold yet: in the menus alone, without a shortcut.</summary>
    private readonly List<(MenuFlyoutItem Item, Act Act)> others = [];
    /// <summary>The field the user was writing in before going to the menus.</summary>
    private WeakReference<TextBox>? writing;

    /// <param name="close">Closes the window.</param>
    /// <param name="move">To the next server of the window, or the one before; none in the window of one server.</param>
    public Menus(AppModel model, Hands hands, ServerView view, Window? window, FrameworkElement root, MenuBar bar, Action close, Action<int>? move)
    {
        (this.model, this.hands, this.view, this.window, this.root, this.bar, this.close, this.move) = (model, hands, view, window, root, bar, close, move);
        isMain = move is not null;
        acts = Table();
        lists = Lists();
        Make();
        Bind();
        model.Shortcuts.Changed += Rebind;
        bar.PointerEntered += (_, _) => Refresh();
        bar.GotFocus += (_, _) => Refresh();
        root.GotFocus += Focused;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(bar, texts["MenuBar_Name"]);
    }

    /// <summary>The window is closed: what is chosen later is not for it.</summary>
    public void Gone() => model.Shortcuts.Changed -= Rebind;

    private ServerModel? Server => view.Server;
    private string Language => texts["Keys_Language"];
    private bool In(Section section) => Server is { } server && server.Section == section && model.CanConnect;
    private bool MayShow(Section section) => Server is { ShowsEmpty: false } server && model.CanConnect && (section != Section.Administration || server.Administration.IsAllowed);
    private void Show(Section section) { if (MayShow(section)) Server!.Section = section; }
    private ChatModel? Chat => In(Section.Chat) ? Server!.SelectedChat : null;
    private FilesModel? Files => In(Section.Files) ? Server!.Files : null;
    private BoardsModel? Boards => In(Section.Boards) ? Server!.Boards : null;
    private ConversationsModel? Messages => In(Section.Messages) ? Server!.Messages : null;
    private static readonly string LicencesPath = Path.Combine(AppContext.BaseDirectory, "licenses");

    /// <summary>
    /// Every action of the catalogue for Windows that this client has. Those it lacks are in ClientActions.NotYet, with why;
    /// a test checks that each is in one or the other.
    /// </summary>
    private Dictionary<string, Act> Table() => new()
    {
        ["connection.new"] = new(() => model.CanConnect, () => hands.Edit(model.NewDraft())),
        // Here, a server is in one window at a time: a new window is that of the server shown.
        ["connection.new_window"] = new(() => isMain && model.Selected is not null, () => { if (model.Selected is { } server) model.TakeApart(server); }),
        ["connection.connect"] = new(() => Server?.Connect.CanExecute(null) == true, () => Server?.Connect.Execute(null)),
        ["connection.disconnect"] = new(() => Server?.Disconnect.CanExecute(null) == true, () => Server?.Disconnect.Execute(null)),
        ["connection.server_info"] = new(() => MayShow(Section.About), () => Show(Section.About)),
        ["connection.change_password"] = new(() => Server is { CanChangePassword: true }, view.AskPassword),
        ["connection.add_bookmark"] = new(() => Server is { IsTemporary: true }, () => Server?.KeepAsFavourite()),
        ["connection.copy_address"] = new(() => Server is not null, () => { if (Server is { } server) Desk.Copy($"wired://{server.Address}"); }),
        ["connection.next_server"] = new(() => isMain && model.Servers.Count(server => !server.IsApart) > 1, () => move?.Invoke(1)),
        ["connection.previous_server"] = new(() => isMain && model.Servers.Count(server => !server.IsApart) > 1, () => move?.Invoke(-1)),
        ["connection.settings"] = new(() => model.CanConnect, () => hands.ShowPreferences()),
        ["connection.close_window"] = new(() => true, close),
        ["connection.quit"] = new(() => true, () => Desk.Quit()),

        ["edit.copy_link"] = new(() => view.Selection() is not null, () => { if (Server is { } server && view.Selection() is { } item) Desk.Copy(server.LinkTo(item.Link)); }),
        ["edit.chat_about"] = new(() => Server is { IsOnline: true } && view.Selection() is not null, view.ChatAboutSelection),
        ["edit.find"] = new(() => Server is not null && model.CanConnect, view.FocusSearch),
        ["edit.search_everywhere"] = new(() => model.CanConnect, Desk.ShowSearch),

        ["view.section.chats"] = new(() => MayShow(Section.Chat), () => Show(Section.Chat)),
        ["view.section.messages"] = new(() => MayShow(Section.Messages), () => Show(Section.Messages)),
        ["view.section.boards"] = new(() => MayShow(Section.Boards), () => Show(Section.Boards)),
        ["view.section.files"] = new(() => MayShow(Section.Files), () => Show(Section.Files)),
        ["view.section.administration"] = new(() => MayShow(Section.Administration), () => Show(Section.Administration)),
        ["view.section.info"] = new(() => MayShow(Section.About), () => Show(Section.About)),
        ["view.toggle_sections"] = new(() => Server is not null, view.TogglePane),
        // The list of the people is that of the chat on screen.
        ["view.toggle_users"] = new(() => Chat is not null, view.ChatShown.TogglePeople),
        ["view.transfers"] = new(() => model.CanConnect, hands.LookAtTransfers),
        ["view.chat_history"] = new(() => model.CanConnect, () => hands.ShowHistory(Server?.SelectedChat)),
        ["view.errors"] = new(() => true, hands.ShowErrors),
        ["view.full_screen"] = new(() => true, FullScreen),

        ["chats.new_public"] = new(() => Server is { CanCreatePublic: true }, view.AskPublicChat),
        ["chats.new_private"] = new(() => Server is { CanCreatePrivate: true }, () => Server?.CreatePrivate()),
        ["chats.invite"] = new(() => Chat is { CanInvite: true }, view.AskGuest),
        ["chats.leave"] = new(() => Chat?.Leave.CanExecute(null) == true, () => Chat?.Leave.Execute(null)),
        ["chats.topic"] = new(() => Server?.SelectedChat is { CanSetTopic: true }, view.AskTopic),
        ["chats.next_mention"] = new(() => Server is not null, () => Server?.GoToMention()),
        ["chats.broadcast"] = new(() => Server is { Messages.CanAnnounce: true }, () => Server?.Messages.ShowAnnouncements()),

        ["messages.new"] = new(() => Messages is { CanStart: true }, view.AskNewMessage),
        ["messages.reply"] = new(() => Messages?.Selected is { CanWrite: true }, () => view.MessagesShown?.Reply()),
        ["messages.delete_conversation"] = new(() => Messages?.Selected is not null, view.AskRemoveTalk),

        ["boards.new_thread"] = new(() => Boards is { CanStart: true }, view.AskNewThread),
        ["boards.reply"] = new(() => Boards is { CanReply: true }, () => view.BoardsShown?.Reply()),
        ["boards.quote"] = new(() => Boards is { CanReply: true, Posts.Count: > 0 }, () => view.BoardsShown?.Quote()),
        ["boards.edit"] = new(() => Boards is { SelectedThread: { } thread } boards && boards.CanEditThread(thread), () => { if (Boards is { SelectedThread: { } thread } boards) boards.WithFirstPost(thread, view.AskEdit); }),
        ["boards.move"] = new(() => Boards is { SelectedThread: { } thread } boards && boards.CanMoveThread(thread), () => { if (Boards?.SelectedThread is { } thread) view.AskMove(thread); }),
        ["boards.delete"] = new(() => Boards is { SelectedThread: { } thread } boards && boards.CanDeleteThread(thread), () => { if (Boards?.SelectedThread is { } thread) view.AskDelete(thread); }),
        ["boards.mark_all_read"] = new(() => Boards is { Unread: > 0 }, () => Boards?.MarkAllRead()),
        ["boards.new_board"] = new(() => Boards is { CanCreateBoard: true }, () => view.AskBoard(null, "new")),
        ["boards.permissions"] = new(() => Boards is { SelectedBoard: { } board } boards && boards.CanSeeRightsOf(board), () => view.AskBoard(Boards?.SelectedBoard, "rights")),

        ["files.download"] = new(() => Files?.Selection.Any(file => file.CanDownload) == true, () => { if (Files is { } files) files.Download([.. files.Selection.Where(file => file.CanDownload)], Desk.Downloads); }),
        ["files.upload"] = new(() => Files is { CanUpload: true }, () => view.FilesShown?.SendFiles()),
        ["files.new_folder"] = new(() => Files is { CanCreate: true }, view.AskFolder),
        ["files.rename"] = new(() => Files?.Shown is { CanRename: true }, () => { if (Files?.Shown is { } file) view.AskRename(file); }),
        ["files.get_info"] = new(() => Files?.Shown is { CanLook: true }, () => { if (Files?.Shown is { } file) view.AskCard(file); }),
        ["files.quick_look"] = new(() => Files?.Selection.Any(file => file.CanPreview) == true, () => { if (Files?.Selection.FirstOrDefault(file => file.CanPreview) is { } file) view.AskPreview(file); }),
        ["files.delete"] = new(() => Files is { Selection: { Count: > 0 } chosen } && chosen.All(file => file.CanDelete), () => { if (Files is { } files) view.AskDelete(files.Selection); }),
        ["files.back"] = new(() => Files is { CanGoBack: true }, () => Files?.GoBack()),
        ["files.forward"] = new(() => Files is { CanGoForward: true }, () => Files?.GoForward()),
        ["files.parent"] = new(() => Files is { CanGoUp: true }, () => Files?.GoUp()),
        ["files.reload"] = new(() => Files is not null, () => Files?.Reload()),
        ["files.as_columns"] = new(() => Files is { Layout: FilesLayout.List }, () => { if (Files is { } files) files.Layout = FilesLayout.Columns; }),
        ["files.as_list"] = new(() => Files is { Layout: FilesLayout.Columns }, () => { if (Files is { } files) files.Layout = FilesLayout.List; }),

        ["help.shortcuts"] = new(() => model.CanConnect, () => hands.ShowPreferences("Keyboard")),
        ["help.licenses"] = new(() => Directory.Exists(LicencesPath), () => Desk.OpenFolder(LicencesPath)),
        ["help.check_updates"] = new(() => App.Updates is not null, () => { if (App.Updates is { } updates) { updates.Check.Execute(null); MainWindow.ShowUpdate(updates); } }),
        ["help.about"] = new(() => model.CanConnect, () => hands.ShowPreferences("About")),
    };

    /// <summary>The submenus of the catalogue: what each does with the favourite chosen in it.</summary>
    private Dictionary<string, Action<ServerModel>> Lists() => new()
    {
        // In the main window, or in its own if it has one; connected if it is not.
        ["connection.open_bookmark"] = server => { model.Bring(server); Connect(server); },
        ["connection.open_bookmark_new_window"] = server => { model.TakeApart(server); Connect(server); },
    };

    private static void Connect(ServerModel server) { if (server.Connect.CanExecute(null)) server.Connect.Execute(null); }

    /// <summary>Those kept in the list of servers, in its order.</summary>
    private List<ServerModel> Favourites => [.. model.Servers.Where(server => !server.IsTemporary)];

    private void FullScreen()
    {
        if (window?.AppWindow is { } shown) shown.SetPresenter(shown.Presenter.Kind == AppWindowPresenterKind.FullScreen ? AppWindowPresenterKind.Overlapped : AppWindowPresenterKind.FullScreen);
    }

    // The menus

    private void Make()
    {
        var table = model.Shortcuts;
        foreach (var menu in table.Catalog.Menus.Where(menu => menu.IsOn(ActionCatalog.Windows)))
        {
            var shown = new MenuBarItem { Title = menu.Title(Language, ActionCatalog.Windows) };
            int? group = null;
            void Separate(int now) { if (group is { } former && former != now) shown.Items.Add(new MenuFlyoutSeparator()); group = now; }
            // Those of Windows for the text being written, first, as in every program.
            if (menu.Id == "edit") { MakeEditing(shown); group = 0; }
            foreach (var action in table.Catalog.ActionsOn(ActionCatalog.Windows).Where(action => action.Menu == menu.Id && (acts.ContainsKey(action.Id) || lists.ContainsKey(action.Id))))
            {
                Separate(action.Group);
                if (action.IsSubmenu)
                {
                    var list = new MenuFlyoutSubItem { Text = action.Title(Language) };
                    submenus.Add((action.Id, list));
                    shown.Items.Add(list);
                    continue;
                }
                var item = new MenuFlyoutItem { Text = action.Title(Language) };
                var act = acts[action.Id];
                item.Click += (_, _) => { if (act.Can()) Trouble.Guard(act.Do, $"the menu {action.Id}"); };
                items.Add((action, item));
                shown.Items.Add(item);
            }
            if (menu.Id == "boards") Other(shown, "BoardMenu_Share", new(() => Boards is { SelectedBoard: { } board } boards && boards.CanShare(board), () => view.AskBoard(Boards?.SelectedBoard, "share")));
            if (menu.Id == "files") Other(shown, "BoardMenu_Share", new(() => Files is { Shown: { } one } files && files.CanShare(one), () => { if (Files is { Shown: { } one } files) view.AskShare(files, one); }));
            if (shown.Items.Count > 0) bar.Items.Add(shown);
        }
        ShowKeys();
    }

    private void Other(MenuBarItem menu, string key, Act act)
    {
        var item = new MenuFlyoutItem { Text = texts[key] };
        item.Click += (_, _) => { if (act.Can()) Trouble.Guard(act.Do, $"the menu {key}"); };
        others.Add((item, act));
        menu.Items.Add(item);
    }

    private void MakeEditing(MenuBarItem menu)
    {
        void Item(string key, string shortcut, Func<TextBox, bool> can, Action<TextBox> act)
        {
            var item = new MenuFlyoutItem { Text = texts[key], KeyboardAcceleratorTextOverride = Shortcut.Parse(shortcut)?.Display(texts) ?? "" };
            item.Click += (_, _) => { if (Writing is { } field && can(field)) { act(field); field.Focus(FocusState.Programmatic); } };
            editing.Add((item, can, act));
            menu.Items.Add(item);
        }
        Item("MenuBar_Undo", "ctrl+Z", field => field.CanUndo, field => field.Undo());
        Item("MenuBar_Redo", "ctrl+Y", field => field.CanRedo, field => field.Redo());
        menu.Items.Add(new MenuFlyoutSeparator());
        Item("MenuBar_Cut", "ctrl+X", field => field.SelectionLength > 0 && !field.IsReadOnly, field => field.CutSelectionToClipboard());
        Item("MenuBar_Copy", "ctrl+C", field => field.SelectionLength > 0, field => field.CopySelectionToClipboard());
        Item("MenuBar_Paste", "ctrl+V", field => field.CanPasteClipboardContent, field => field.PasteFromClipboard());
        Item("MenuBar_SelectAll", "ctrl+A", field => field.Text.Length > 0, field => field.SelectAll());
    }

    private TextBox? Writing => writing is not null && writing.TryGetTarget(out var shown) && shown.XamlRoot is not null ? shown : null;

    /// <summary>What has the keyboard, away from the menus themselves.</summary>
    private void Focused(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && IsInBar(source)) return;
        writing = e.OriginalSource is TextBox field ? new(field) : null;
    }

    private bool IsInBar(DependencyObject? element)
    {
        for (; element is not null; element = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element)) if (element == bar) return true;
        return false;
    }

    /// <summary>Greyed when it cannot be done now. Asked when the menus are reached, by the mouse or the keyboard.</summary>
    private void Refresh()
    {
        foreach (var (action, item) in items) item.IsEnabled = Trouble.Guard(acts[action.Id].Can, "what the menus can do");
        foreach (var (item, act) in others) item.IsEnabled = Trouble.Guard(act.Can, "what the menus can do");
        foreach (var (id, list) in submenus) Fill(list, lists[id]);
        var field = Writing;
        foreach (var (item, can, _) in editing) item.IsEnabled = field is not null && can(field);
    }

    private void Fill(MenuFlyoutSubItem list, Action<ServerModel> open)
    {
        list.Items.Clear();
        var favourites = model.CanConnect ? Favourites : [];
        foreach (var server in favourites)
        {
            var item = new MenuFlyoutItem { Text = server.Name };
            item.Click += (_, _) => { if (model.Servers.Contains(server)) Trouble.Guard(() => open(server), "a favourite of the menus"); };
            list.Items.Add(item);
        }
        list.IsEnabled = favourites.Count > 0;
    }

    /// <summary>For the checks of the screens: how many can be done now.</summary>
    internal int Weigh()
    {
        Refresh();
        return items.Count(one => one.Item.IsEnabled) + submenus.Sum(one => one.Item.Items.Count);
    }

    /// <summary>For the checks of the screens: the shortcut said beside an action, and the number of keys listened for.</summary>
    internal (string Said, int Keys) Look(string id) => (items.FirstOrDefault(one => one.Action.Id == id).Item?.KeyboardAcceleratorTextOverride ?? "?", keys.Count);

    private void ShowKeys()
    {
        foreach (var (action, item) in items) item.KeyboardAcceleratorTextOverride = model.Shortcuts.Of(action.Id)?.Display(texts) ?? "";
    }

    // The keys

    /// <summary>One key for each shortcut: shared by actions of two sections, it does what can be done where one is.</summary>
    private void Bind()
    {
        foreach (var key in keys) root.KeyboardAccelerators.Remove(key);
        keys.Clear();
        var table = model.Shortcuts;
        var actions = table.Actions.Where(action => acts.ContainsKey(action.Id)).Select(action => (action.Id, Shortcut: table.Of(action.Id))).Where(one => one.Shortcut is { Code: not null }).ToList();
        foreach (var same in actions.GroupBy(one => one.Shortcut!.Value.ToString().Replace("Return", "Enter", StringComparison.Ordinal)))
        {
            var shortcut = same.First().Shortcut!.Value;
            var key = new KeyboardAccelerator { Key = (VirtualKey)shortcut.Code!.Value, Modifiers = (VirtualKeyModifiers)(int)shortcut.Modifiers };
            var ids = same.Select(one => one.Id).ToList();
            key.Invoked += (_, e) => Pressed(shortcut, ids, e);
            root.KeyboardAccelerators.Add(key);
            keys.Add(key);
        }
    }

    private void Rebind() { Bind(); ShowKeys(); }

    private void Pressed(Shortcut shortcut, List<string> ids, KeyboardAcceleratorInvokedEventArgs e)
    {
        if (OneDialog.IsOpen || IsForTheField(shortcut)) return;
        foreach (var id in ids)
        {
            var act = acts[id];
            if (!Trouble.Guard(act.Can, "what a key can do")) continue;
            e.Handled = true;
            Trouble.Guard(act.Do, $"the key of {id}");
            return;
        }
    }

    /// <summary>
    /// A key without Ctrl nor Alt, or with both (AltGr writes letters in many languages), is for the field being written in.
    /// Space and Enter alone are for the button that has the keyboard.
    /// </summary>
    private bool IsForTheField(Shortcut shortcut)
    {
        var (control, alt) = (shortcut.Has(KeyModifiers.Ctrl), shortcut.Has(KeyModifiers.Alt));
        if (control != alt && control | alt) return false;
        var focused = FocusManager.GetFocusedElement(root.XamlRoot);
        if (focused is TextBox or RichEditBox or PasswordBox or AutoSuggestBox or NumberBox || shortcut.Key == "Space" && !control && Controls.FileActs.IsTyping) return true;
        return !control && shortcut.Key is "Space" or "Enter" or "Return" && focused is ButtonBase or ToggleSwitch or ComboBox;
    }
}

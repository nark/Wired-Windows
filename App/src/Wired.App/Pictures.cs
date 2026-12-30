#if PICTURES
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Desktop;

/// <summary>"--demo --pictures folder": draws each server of the demonstration, light and dark, and ends. Not a capture of the screen. Needs a session
/// with a desktop: WinUI ends any program after some seconds in a session without one, such as a remote shell.</summary>
internal static class Pictures
{
    private static string? Folder => Environment.GetCommandLineArgs().SkipWhile(argument => argument != "--pictures").Skip(1).FirstOrDefault();

    /// <summary>The system ends the program for some errors without a word: they are written as they happen.</summary>
    public static void Note(Exception error)
    {
        Mark($"{error.GetType().Name}: {error.Message}");
        if (Folder is { } folder) Put(Path.Combine(folder, "errors.txt"), $"{error}\n{error.StackTrace}\n\n");
    }

    private static readonly System.Collections.Concurrent.ConcurrentQueue<(string Path, string Text)> Lines = new();
    private static int writing;

    /// <summary>From any thread, in the middle of an error too: it never waits, and never makes another error, which .NET would not survive there.</summary>
    private static void Put(string path, string text)
    {
        Lines.Enqueue((path, text));
        while (!Lines.IsEmpty && Interlocked.CompareExchange(ref writing, 1, 0) == 0)
        {
            try { while (Lines.TryDequeue(out var line)) File.AppendAllText(line.Path, line.Text); }
            catch (IOException) { }
            finally { Volatile.Write(ref writing, 0); }
        }
    }

    /// <summary>How far a "--check" went, for one that never ends.</summary>
    public static void Mark(string where)
    {
        if (CheckPath is { } path) Put(path, $"-- {DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime:ss\\.ff} {where}\n");
    }

    private static string? CheckPath => Environment.GetCommandLineArgs().SkipWhile(argument => argument != "--check").Skip(1).FirstOrDefault();

    public static void Fail(Exception error)
    {
        if (Folder is { } folder) File.WriteAllText(Path.Combine(folder, "error.txt"), $"{error}");
        Environment.Exit(3);
    }

    /// <summary>
    /// "--demo --check file": makes each screen and each dialog once, and says which ones fail. A wrong name in
    /// the XAML is seen by no compiler. It takes less than the seconds Windows gives to such a program without a desktop.
    /// </summary>
    public static bool Check(AppModel model, Func<object> makeWindow)
    {
        if (CheckPath is not { } path) return false;
        // First, while nothing of the screens is there: without a window, Windows ends a program that has made some.
        CheckTroubles(path, () => CheckScreens(path, model, makeWindow));
        return true;
    }

    private static void CheckScreens(string path, AppModel model, Func<object> makeWindow)
    {
        var results = new List<string>();
        void Try(string name, Func<object> make)
        {
#pragma warning disable CA1031 // All that goes wrong is what is looked for.
            try { make(); results.Add($"ok     {name}"); } catch (Exception error) { results.Add($"FAULT  {name}: {error}"); }
#pragma warning restore CA1031
            Put(path, results[^1] + "\n");
        }
        model.Servers[0].Connect.Execute(null);
        var server = model.Servers[0];
        var person = new PersonModel(server, new(3, "Oskar", "", false, 0));
        var chat = new ChatModel(server, new(1, "Salon", true, false, false));
        var picture = new AttachmentModel(server, new("1", "a.png", "image/png", 10, "", true));
        var file = new FileModel(server, new("/a.txt", "a.txt", "file", 10, 0, true, true));
        var post = new PostModel(server, new("p", "Oskar", "Texte", false, 0, []), new(server, new("t", "Jardin", "Sujet", "Oskar", false, 0, 0)));
        Try("ServerView", () => new Views.ServerView { Texts = Desk.Texts, Server = server });
        Try("ChatView", () => new Views.ChatView { Server = server });
        Try("MessagesView", () => new Views.MessagesView { Texts = Desk.Texts, Server = server });
        Try("BoardsView", () => new Views.BoardsView { Texts = Desk.Texts, Server = server });
        var page = new Views.FilesView { Texts = Desk.Texts, Server = server };
        Try("FilesView, columns", () => { server.Files.Layout = FilesLayout.Columns; return new Views.FilesView { Texts = Desk.Texts, Server = server }; });
        Try("FilesView, menu of a file", () => Many(page.Menu([file], null), 0));
        Try("FilesView, menu of a folder", () => Many(page.Menu([], server.Files.FolderAt("/")), 1));
        var theirs = new FileModel(server, new("/Shared by A", "Shared by A", "folder", 0, 1, true, true, Origin: "A"));
        Try("FilesView, menu of another server", () => Many(page.Menu([theirs], null), 0));
        Try("ShareDialog, a folder", () => new Views.ShareDialog(new ShareDraft(server, new FileModel(server, new("/A", "A", "folder", 0, 1, true, true)), [], true)));
        Try("FileColumn", () => new Controls.FileColumn(server.Files.Folder, page));
        Try("FilesView, list", () => { server.Files.Layout = FilesLayout.List; return new Views.FilesView { Texts = Desk.Texts, Server = server }; });
        server.Files.Layout = FilesLayout.Columns;
        static Microsoft.UI.Xaml.Controls.MenuFlyout Many(Microsoft.UI.Xaml.Controls.MenuFlyout menu, int least) => menu.Items.Count >= least ? menu : throw new InvalidOperationException("an empty menu");
        Try("AttachmentView", () => new Controls.AttachmentView { Source = picture });
        static WebPicture Of(ServerModel server, string text) => WebPicture.In(server, text)[0];
        Try("WebPictureView", () => new Controls.WebPictureView { Source = Of(server, "voir https://example.org/a.png") });
        Try("PictureView, web", () => new Views.PictureView(Of(server, "https://example.org/a.png")));
        Try("ReactionsBar", () => new Controls.ReactionsBar { Source = post.Reactions, IsAlwaysShown = true });
        Try("DraftFilesView", () => new Controls.DraftFilesView { Files = server.Boards.NewFiles() });
        Try("PeopleList", () => new Controls.PeopleList { Chat = chat });
        Try("PreferencesView", () => new Views.PreferencesView(model));
        Try("UpdateView", () => new Views.UpdateView(new(model, new(new("https://example.org/feed"), ""), new UpdateWeb(), new UpdateHost(() => Task.FromResult(false), () => { }), "", 1, "x64", isBeta: true)));
        Row("a note", () => In(new Views.UpdateView(new(model, new(new("https://example.org/feed"), ""), new UpdateWeb(), new UpdateHost(() => Task.FromResult(false), () => { }), "", 1, "x64", isBeta: true)), "Notes"), new UpdateNote(false, true, [new("Un point", TextStyle.Bold)]));
        Try("TransfersView", () => new Views.TransfersView(model.Transfers, false));
        Try("ServerEditor, new", () => new Views.ServerEditor(model.NewDraft(), _ => true));
        Try("ServerEditor, known", () => new Views.ServerEditor(model.DraftOf(server), _ => true));
        Try("ModerationDialog", () => new Views.ModerationDialog(new(server, person, chat, ModerationKind.Ban)));
        Try("PostEditor, known", () => new Views.PostEditor(post));
        Try("PasswordDialog", () => new Views.PasswordDialog(server));
        Try("ChatNameDialog", () => new Views.ChatNameDialog(server));
        Try("ConfirmDialog", () => new Views.ConfirmDialog("a", "b", "c"));
        Try("PictureView, file", () => new Views.PictureView(server.Files, file));
        Try("PictureView", () => new Views.PictureView(picture));
        Try("FileNameDialog", () => new Views.FileNameDialog(server.Files, file, Desk.Texts));
        Try("FileNameDialog, new", () => new Views.FileNameDialog(server.Files, "/", Desk.Texts, true));
        Try("DeleteFilesDialog", () => new Views.DeleteFilesDialog([file], Desk.Texts));
        Try("RecipientDialog", () => new Views.RecipientDialog(server.Messages));
        Try("RecipientDialog, guests", () => new Views.RecipientDialog(chat));
        Try("PostEditor, new", () => new Views.PostEditor(server.Boards));
        foreach (var count in new[] { "1", "42", "99+" }) Try($"the number of the taskbar, {count}", () => Taskbar.Draw(count) != 0 ? count : throw new InvalidOperationException("no icon"));
        Try("EmojiPicker", () => new Controls.EmojiPicker());
        Try("ArchiveView", () => new Views.ArchiveView(new ArchiveModel(model, server)));
        Try("FindView", () => new Controls.FindView { Source = server.ChatSearch });
        Try("TopicDialog", () => new Views.TopicDialog(chat));
        var draft = new AccountDraft(server, new("zoe", false, "Zoé", "", "", [], 0, 0, 0, 0, "", 0, 0, 0, 0, [], ["wired.account.chat.set_topic", "wired.account.board.add_boards", "wired.account.board.delete_boards"], [new("wired.account.transfer.download_limit", 2), new("wired.account.transfer.upload_speed_limit", 500)]), false, ["jardiniers"]);
        Try("AdministrationView", () => new Views.AdministrationView { Server = server });
        Try("RightsEditor", () => new Controls.RightsEditor { Rights = BoardsModel.UsualRights("admin") });
        Try("AccountEditor", () => new Views.AccountEditor(draft));
        Try("BanDialog", () => new Views.BanDialog(server.Administration));
        Try("BoardDialog", () => new Views.BoardDialog(server.Boards, null, server.Boards.NewRights));
        Try("SmartBoardDialog", () => new Views.SmartBoardDialog(server.Boards, null));
        Try("SmartBoardDialog, known", () => new Views.SmartBoardDialog(server.Boards, new("a", "Non lus", "Ailleurs", "a", "b", "c", true)));
        Try("PlaceDialog", () => new Views.PlaceDialog("a", ["", "b"], (_, _) => { }));
        Try("TrackerView", () => new Views.TrackerView(new TrackerBrowser(model), _ => { }));
        Try("TrackerDialog", () => new Views.TrackerDialog(new ServerDraft(), _ => true));
        // The list of the linked servers itself is read when one is connected: here, what makes the page and its dialogs.
        Try("LinkedServersView", () => new Views.LinkedServersView { Server = server });
        Try("InviteDialog", () => { var invitation = server.Administration.Links.NewInvitation(); invitation.Address = "192.168.1.2"; return new Views.InviteDialog(invitation, _ => { }); });
        Try("AcceptDialog", () => { var invitation = server.Administration.Links.NewAcceptance(); var dialog = new Views.AcceptDialog(invitation); invitation.Text = DemoBridge.DemoCode; return invitation.ShowsWho ? dialog : throw new InvalidOperationException("not read"); });
        Try("ShareDialog", () => new Views.ShareDialog(new ShareDraft(server, new BoardModel(server, new Board("A", true, true, null, true)), [], true)));
        Try("ShareDialog, a chat", () => new Views.ShareDialog(new ShareDraft(server, new ChatModel(server, new Chat(9, "A", true, false, false)), [], true)));
        Try("BoardDialog, of another server", () => new Views.BoardDialog(server.Boards, new BoardModel(server, new Board("Shared by A", true, false, "A", false)), BoardsModel.UsualRights("admin")));
        Try("LinesDialog", () => new Views.LinesDialog("a", [new("a", "b")]));
        Try("ErrorsView", () => new Views.ErrorsView(model.Errors));
        Try("LinkDialog", () => { LinkRequest? asked = null; model.LinkAsked += request => asked = request; model.Follow("wired://new.example/a.txt"); var dialog = new Views.LinkDialog(asked!, "C:\\"); asked!.Refuse(); return dialog; });
        Try("WordRow", () => new Controls.WordRow { Row = new WatchedTable(model).Add() });
        Try("SignRow", () => new Controls.SignRow { Row = new SmileyTable(model).Read().Rows[0] });
        // The page of a server goes from one window to the other: each part lets go, and takes up again.
        Try("ServerPage", () =>
        {
            var pages = new[] { new Views.ServerPage(model, model, () => { }, () => { }), new Views.ServerPage(model, page, () => { }, () => { }) };
            for (var move = 0; move < 3; move++)
            {
                var turn = move % 2;
                pages[1 - turn].View.Server = null;
                pages[turn].View.Server = server;
                foreach (var section in Enum.GetValues<Section>()) { server.Section = section; if (pages[1 - turn].View.Server is not null) throw new InvalidOperationException("still there"); }
            }
            pages[0].View.Server = null;
            server.Section = Section.Chat;
            pages[0].Hands.Tell("a", "b", () => { });
            return pages;
        });
        // The menus of a window, made from the catalogue, in each section; a shortcut changed, then all of them given back.
        Try("Menus", () =>
        {
            var shown = new Views.ServerPage(model, model, () => { }, () => { });
            shown.View.Server = server;
            var menus = new Menus(model, shown.Hands, shown.View, null, shown.Whole, shown.Strip, () => { }, null);
            var able = Enum.GetValues<Section>().Select(section => { server.Section = section; return menus.Weigh(); }).ToList();
            var before = menus.Look("chats.leave");
            model.Shortcuts.Set("chats.leave", Shortcut.Parse("ctrl+alt+Q"));
            var after = menus.Look("chats.leave");
            model.Shortcuts.Set("edit.chat_about", Shortcut.Parse("ctrl+D"));
            var (taken, lost) = (menus.Look("edit.chat_about"), menus.Look("connection.disconnect"));
            model.Shortcuts.ResetAll();
            if (before is not ("", > 30) || after != ("Ctrl+Alt+Q", before.Keys + 1) || taken.Said != "Ctrl+D" || lost.Said != "" || menus.Look("connection.disconnect").Said != "Ctrl+D" || shown.Whole.KeyboardAccelerators.Count != before.Keys)
                throw new InvalidOperationException($"{before} {after} {taken} {lost} {menus.Look("connection.disconnect")} {shown.Whole.KeyboardAccelerators.Count}");
            menus.Gone();
            shown.View.Server = null;
            server.Section = Section.Chat;
            return shown.Strip.Items.Count == 8 && able.All(count => count > 5) ? menus : throw new InvalidOperationException($"{shown.Strip.Items.Count} menus, {string.Join(' ', able)} actions");
        });
        Try("PreferencesView, keyboard", () => { var view = new Views.PreferencesView(model); view.ShowPage("Keyboard"); return view; });
        Try("ReportDialog", () => new Views.ReportDialog(new ReportDraft(server, new("Oskar", "Atelier", Quote: "a\nb"))));
        Try("ReportDialog, received by nobody", () => new Views.ReportDialog(new ReportDraft(new ServerModel(model, new(Guid.NewGuid(), "a", "a.example", 4871, "guest", "", "", false, false)), new("Oskar"))));
        Try("PersonActs", () =>
        {
            var menu = new MenuFlyout();
            Controls.PersonActs.Add(menu, server, new("Oskar"), (_, _) => { });
            Controls.PersonActs.Add(menu, server, null, (_, _) => { });
            return menu.Items.Count == (server.IsOnline ? 2 : 1) ? menu : throw new InvalidOperationException($"{menu.Items.Count}");
        });
        Try("LinkRegistry", () =>
        {
            // Not the scheme of Wired: nothing of the user is touched.
            var place = $"wired-essai-{Guid.NewGuid():N}";
            var classes = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes");
            void Is(bool isTrue, string what) { if (!isTrue) throw new InvalidOperationException(what); }
            try
            {
                var program = new LinkProgram(new LinkRegistry(place), "C:\\é\\Wired.exe");
                Is(program.TurnOn("") == "" && program.IsOn && program.Other is null, "on");
                using (var key = classes.OpenSubKey(place)) Is(key?.GetValue("URL Protocol") is "" && key.GetValue(null) is "URL:Wired", "marked as an address");
                using (var icon = classes.OpenSubKey($@"{place}\DefaultIcon")) Is(icon?.GetValue(null) is "\"C:\\é\\Wired.exe\",0", "with its icon");
                Is(program.TurnOff("") && !classes.GetSubKeyNames().Contains(place), "nothing is left");
                // One that had no icon gets none, and Wired takes its own away.
                using (var way = classes.CreateSubKey($@"{place}\shell\open\command")) way.SetValue(null, "\"C:\\Autre\\Autre.exe\" %1");
                Is(program.TurnOff(program.TurnOn("")!) && !classes.OpenSubKey(place)!.GetSubKeyNames().Contains("DefaultIcon"), "without an icon");
                classes.DeleteSubKeyTree(place);
                // Another program was there: it gets all of it back.
                using (var root = classes.CreateSubKey(place)) { root.SetValue(null, "URL:Autre"); root.SetValue("URL Protocol", ""); }
                using (var icon = classes.CreateSubKey($@"{place}\DefaultIcon")) icon.SetValue(null, "C:\\Autre.exe,1");
                using (var way = classes.CreateSubKey($@"{place}\shell\open\command")) way.SetValue(null, "\"C:\\Autre\\Autre.exe\" %1");
                Is(program.Other == "Autre.exe", $"named: {program.Other}");
                var former = program.TurnOn("");
                Is(former == "\"C:\\Autre\\Autre.exe\" %1" && program.IsOn, "taken");
                Is(program.TurnOff(former!), "given back");
                using (var root = classes.OpenSubKey(place)) using (var way = classes.OpenSubKey($@"{place}\shell\open\command")) using (var icon = classes.OpenSubKey($@"{place}\DefaultIcon"))
                    Is(root?.GetValue(null) is "URL:Autre" && way?.GetValue(null) as string == former && icon?.GetValue(null) is "C:\\Autre.exe,1", "whole");
                return program;
            }
            finally { classes.DeleteSubKeyTree(place, throwOnMissingSubKey: false); classes.Dispose(); }
        });
        Try("LinkRegistry, former", () => { var table = new LinkRegistry("wired-essai-b"); var program = new LinkProgram(table, "C:\\é\\Wired.exe"); return program.TurnOn("") == "" && program.IsOn && program.TurnOff("") && table.Command is null ? table : throw new InvalidOperationException($"{table.Command}"); });
        Try("FileSheet", () => new Views.FileSheet(new("a.txt", [new("a", "b")], new FileDetails(server, new(new("/a", "a", "dropbox", 0, 0, true, true), "c", "admin", "", 1, 2, BoardsModel.UsualRights("admin"))))));
        Try("PersonDialog", () => new Views.PersonDialog(new PersonCard("Oskar", new("Oskar", null), [new("a", "b")])));
        Try("ForgetDialog", () => new Views.ForgetDialog("a"));
        Try("RemoveDialog", () => new Views.RemoveDialog("a"));
        Try("RemoveTalkDialog", () => new Views.RemoveTalkDialog("a"));
        // The rows, which a list only makes in a window. Given their item, they fill themselves.
        void Row(string name, Func<DataTemplate?> template, object item, string? holds = null) => Try($"row: {name}", () =>
        {
            var row = (FrameworkElement)(template() ?? throw new InvalidOperationException("no template")).LoadContent();
            row.DataContext = item;
            if (holds is not null && row.FindName(holds) is null) throw new InvalidOperationException($"no {holds} in it");
            return row;
        });
        // What a real server holds, and what it should not: no picture, one that is none, no text, a very long one, names of all kinds.
        byte[] none = [], bad = [1, 2, 3, 4], cut = [0x89, .. "PNG\r\n"u8, 26, 10, 0, 0, 0];
        foreach (var data in new[] { null, none, bad, cut }) Try($"a picture that is none, {data?.Length}", () => new Controls.PortraitView { Portrait = new Portrait("MåçMåñ 2@@@", data) });
        foreach (var (nick, text) in new[] { ("x4ç∑", ""), ("", "   "), ("MåçMåñ 2@@@", string.Join('\n', Enumerable.Repeat("**gras** _it_ `code`\n- point\n> citation\n[lien](https://example.org) [](), ![](attachment://x)", 400))), ("‮gpj", "****\n[]()\n>\n>>\n```\n") })
        {
            var odd = new ThreadModel(server, new("t", "Wired/Help", text.Length > 200 ? text[..200] : "", nick, false, 0, 0));
            Row($"a thread, {nick}", () => In(new Views.BoardsView { Texts = Desk.Texts, Server = server }, "ThreadList"), odd);
            Row($"a post, {nick}", () => In(new Views.BoardsView { Texts = Desk.Texts, Server = server }, "PostList"), new PostModel(server, new("p", nick, text, false, 0, [new("1", "", "", 0, "", true)], 5, "unknown"), odd));
        }
        var (plain, title) = (new BoardModel(server, new Wired.Bridge.Board("a", true, true)), new BoardModel(server, new Wired.Bridge.Board("Shared by A", true, false, "A", true)));
        foreach (var name in new[] { "Welcome", "Wired", "Wired/Announcements", "", "/", "∑" }) Row($"a board, {name}", () => In(new Views.BoardsView { Texts = Desk.Texts, Server = server }, "BoardList", plain), new BoardModel(server, new Wired.Bridge.Board(name, true, true)));
        foreach (var (name, kind) in new[] { ("a", "file"), ("Zoé é.jpg", "file"), ("dossier", "folder"), ("", "other") })
        {
            var shown = new FileModel(server, new($"/x/{name}", name, kind, 0, 0, true, true, null, name.Length > 3 ? 9u : 3u));
            Row($"a file in a column, {name}", () => In(new Controls.FileColumn(server.Files.Folder, page), "List"), shown);
            Row($"a file in the list, {name}", () => In(page, "List"), new FileRow(shown, 30));
        }
        Row("a step of the way", () => (page.FindName("Way") as Microsoft.UI.Xaml.Controls.BreadcrumbBar)?.ItemTemplate as DataTemplate, new Crumb("Été", "/Été"));
        Row("the title of a section", () => In(new Views.BoardsView { Texts = Desk.Texts, Server = server }, "BoardList", title), title);
        Row("a smart board", () => In(new Views.BoardsView { Texts = Desk.Texts, Server = server }, "BoardList", plain), new BoardModel(server, new SmartBoard("s", "Non lus")));
        // A title and a board are not the same row.
        DataTemplate? In(FrameworkElement view, string list, object? of = null) => view.FindName(list) is ItemsControl items ? items.ItemTemplate ?? items.ItemTemplateSelector?.SelectTemplate(of) : null;
        var said = new Said("m", 3, "Oskar", "Bonjour *à tous* https://example.org", false, DateTimeOffset.Now, [picture], Reactions: post.Reactions);
        var lines = new Transcript(Desk.Texts, TimeProvider.System);
        lines.Add(said);
        lines.Add(said with { IsOwn = true });
        lines.Add(said with { IsAction = true });
        var transcript = new Controls.TranscriptView();
        foreach (var (kind, line) in new[] { ("TheirTemplate", lines.Lines[1]), ("OwnTemplate", lines.Lines[2]), ("ActionTemplate", lines.Lines[3]), ("DayTemplate", lines.Lines[0]), ("NoticeTemplate", lines.Lines[0]), ("UnreadTemplate", lines.Lines[0]) })
            Row(kind, () => (DataTemplate)transcript.Resources[kind], line, kind is "TheirTemplate" or "OwnTemplate" ? "React" : null);
        draft.Choices.First(choice => choice.IsRisky).IsOn = true;
        var editor = new Views.AccountEditor(draft);
        var found = new TrackerBrowser(model);
        found.Keep(new ServerDraft { Address = "tracker.example" });
        Row("a tracker", () => In(new Views.TrackerView(found, _ => { }), "Tree"), found.Rows[0]);
        Row("an error", () => In(new Views.ErrorsView(model.Errors), "List"), new ErrorLine(new(0, "a", "b")));
        foreach (var colour in new WatchColor?[] { null, WatchColor.Red, WatchColor.Gray })
        {
            var marked = new Transcript(Desk.Texts, TimeProvider.System);
            marked.Add(said with { Color = colour });
            Row($"a watched word, {colour}", () => (DataTemplate)transcript.Resources["TheirTemplate"], marked.Lines[1]);
        }
        var naming = new Transcript(Desk.Texts, TimeProvider.System);
        var named = said with { Text = "Rose, tu viens ? https://example.org/Rose", Naming = text => text.StartsWith("Rose", StringComparison.Ordinal) ? [new(0, 4)] : [] };
        naming.Add(named);
        naming.Add(named with { IsAction = true });
        Row("a message that names the user", () => (DataTemplate)transcript.Resources["TheirTemplate"], naming.Lines[1]);
        Row("an action that names the user", () => (DataTemplate)transcript.Resources["ActionTemplate"], naming.Lines[2]);
        Try("TranscriptView, mentions", () => new Controls.TranscriptView { Transcript = naming });
        Row("a post that names the user", () => In(new Views.BoardsView { Texts = Desk.Texts, Server = server }, "PostList"), new PostModel(server, new("p", "Oskar", "> Rose\n\nRose ?", false, 0, [], null, null, true), new(server, new("t", "Jardin", "Sujet", "Oskar", false, 0, 0))));
        Row("a nickname to choose", () => In(new Controls.ComposerView(), "Nicks"), "Zoé");
        Row("a limit", () => In(editor, "LimitRows"), draft.Limits[0]);
        var preferences = new Views.PreferencesView(model);
        server.Hide(new("Oskar"));
        var hidden = model.Hidden[0];
        Row("a server where someone is hidden", () => In(preferences, "HiddenGroups"), hidden);
        Try("PreferencesView, hidden people", () => { preferences.ShowPage("Hidden"); return ((ItemsControl)preferences.FindName("HiddenGroups")).Items.Count == 1 ? preferences : throw new InvalidOperationException("nobody"); });
        hidden.People[0].Show();
        Row("a word", () => In(preferences, "WatchedRows"), new WatchedTable(model).Add());
        Row("a sign", () => In(preferences, "SignRows"), new SmileyTable(model).Add());
        Row("a kind of rights", () => In(editor, "Categories"), draft.Privileges[0]);
        foreach (var choice in draft.Choices) Row($"a right, {choice.Name}", () => In(editor, "Choices"), choice);
        Row("a change", () => In(editor, "Changes"), draft.Changes[0]);
        Row("someone", () => In(new Controls.PeopleList { Chat = chat }, "People"), person);
        Row("a board", () => In(new Views.BoardsView { Texts = Desk.Texts, Server = server }, "BoardList", plain), new BoardModel(server, new Wired.Bridge.Board("Jardin", true, true)));
        Row("a transfer", () => In(new Views.TransfersView(model.Transfers, true), "List"), new TransferModel(server, new Wired.Bridge.TransferCancelCommand(1), new(1, false, "a", "running", 0, 5, 10, 3, "", "")));
        Row("what one does", () => (DataTemplate)new Views.AdministrationView { Server = server }.Resources["ActivityTemplate"], new ActivityModel(server, new(new(3, "Oskar", "", false, 2), 0, "upload", "/a", 1, 2, 3)));
        foreach (var part in new[] { AdministrationPart.Acts, AdministrationPart.Log, AdministrationPart.Accounts, AdministrationPart.Bans, AdministrationPart.Settings }) Try($"AdministrationView, {part}", () => { server.Administration.Part = part; return new Views.AdministrationView { Server = server }; });
        Row("what was done", () => (DataTemplate)new Views.AdministrationView { Server = server }.Resources["ActTemplate"], new ActModel(server, new(0, "file.moved", "Oskar", "oskar", "192.0.2.1", ["/a"]), "a"));
        Row("a directory of the server", () => In(new Views.AdministrationView { Server = server }, "Trackers"), new RegistrationDraft("wired://a:b@example.org:1/c"));
        Try("PickList", () => { var list = new Controls.PickList { Title = "a", AllText = "b" }; list.Choose("c", "d"); return list; });
        Try("Ending", () => new Controls.Ending { Header = "a" }.End.Time(TimeProvider.System) is > 0 ? new object() : throw new InvalidOperationException("no end"));
        var choices = new Controls.Choice { Header = "a", Items = { "b", "c" } };
        Try("Choice", () => { choices.SelectedItem = "c"; return choices.SelectedIndex == 1 ? choices : throw new InvalidOperationException(); });
        // Before the window lives: without a desktop it does not live long. Away from its thread, which waits.
        Task.Run(() => CheckPictures(path)).Wait(15_000);
        Task.Run(() => CheckTheLibrary(path)).Wait(30_000);
        CheckTheRest(path, makeWindow);
    }

    /// <summary>Errors on purpose, in the real queue of Windows: each one ended the program before.</summary>
    private static void CheckTroubles(string path, Action then)
    {
        void Say(bool isGood, string what) => Put(path, $"{(isGood ? "ok     " : "FAULT  ")}{what}\n");
        var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        var thread = new QueueThread(queue);
        var log = Path.Combine(Trouble.Folder, "Wired.log");
        var from = File.Exists(log) ? new FileInfo(log).Length : 0;
        // In the middle of another one: what a wait lets in.
        void OneMore() { Trouble.Told -= OneMore; Trouble.Guard(() => throw new InvalidOperationException("mot de passe de Rosa"), "in the middle"); }
        Trouble.Told += OneMore;
        static async void Forgotten() { await Task.Delay(20); throw new InvalidOperationException("mot de passe de Rosa"); }
        thread.Post(() => throw new InvalidOperationException("mot de passe de Rosa"));
        thread.PostAfter(TimeSpan.FromMilliseconds(30), () => throw new ArgumentException("rosa@example.org"));
        thread.Post(Forgotten);
        thread.Aside(() => throw new NotSupportedException("C:\\Users\\Rosa"), () => { });
        // Fifty of each, then the memory is swept, as it is while files come and go. Held by nothing, does one still ring?
        int held = 0, loose = 0;
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void Loose() { var timer = queue.CreateTimer(); (timer.Interval, timer.IsRepeating) = (TimeSpan.FromMilliseconds(300), false); timer.Tick += (_, _) => loose++; timer.Start(); }
        for (var number = 0; number < 50; number++) { thread.PostAfter(TimeSpan.FromMilliseconds(300), () => held++); Loose(); }
        for (var turn = 0; turn < 3; turn++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        // What is dragged out: a file that is not there yet, read by whoever gets it.
        string? handed = null;
        async void Hand()
        {
            var promised = (Windows.Storage.StorageFile)await PromisedFiles.Promise("promis é.txt", (folder, then) =>
            {
                var made = Path.Combine(folder, "a");
                File.WriteAllText(made, "venu après");
                then(made);
            });
            using var read = new StreamReader((await promised.OpenReadAsync()).AsStreamForRead());
            handed = $"{promised.Name} {await read.ReadToEndAsync()}";
        }
        Hand();
        // Without keeping the program from writing in it.
        string Written()
        {
            using var file = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            file.Seek(Math.Min(from, file.Length), SeekOrigin.Begin);
            using var reader = new StreamReader(file);
            return reader.ReadToEnd();
        }
        void Look(int turn)
        {
            // A computer that does something else takes its time: what is awaited is, for ten seconds at most.
            if (turn < 40 && (held < 50 || handed is null || Written().Split(" FAULT, ").Length - 1 < 5)) { thread.PostAfter(TimeSpan.FromMilliseconds(250), () => Look(turn + 1)); return; }
            Say(held == 50, $"timers that are held ring after the memory was swept: {held} of 50 (held by nothing: {loose} of 50)");
            Say(handed == "promis é.txt venu après", $"a file that is not there yet is given, then read: {handed ?? "nothing"}");
            var told = Written();
            var count = told.Split(" FAULT, ").Length - 1;
            Say(count == 5, $"five errors in the queue of the window, one in the middle of another, and the program goes on: {count} noted");
            Say(told.Contains("Pictures", StringComparison.Ordinal) && told.Contains("System.NotSupportedException", StringComparison.Ordinal), "with their place");
            Say(!told.Contains("example.org", StringComparison.Ordinal) && !told.Contains("Users\\Rosa", StringComparison.Ordinal), "without addresses nor paths");
            then();
        }
        thread.PostAfter(TimeSpan.FromMilliseconds(1_100), () => Look(0));
    }

    /// <summary>What goes through Windows itself.</summary>
    private static async Task CheckPictures(string path)
    {
        void Say(bool isGood, string what) => Put(path, $"{(isGood ? "ok     " : "FAULT  ")}{what}\n");
        var folder = Directory.CreateTempSubdirectory("wired-check-").FullName;
#pragma warning disable CA1031 // As above.
        try
        {
            // Red on the left, blue on the right, green in the middle: the middle is what must be left.
            foreach (var (width, height) in new[] { (3000, 600), (600, 3000), (40, 40) })
            {
                var pixels = new byte[width * height * 4];
                for (var y = 0; y < height; y++)
                    for (var x = 0; x < width; x++)
                    {
                        var across = width >= height ? x * 5 / width : y * 5 / height;
                        var at = (y * width + x) * 4;
                        (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = across == 2 ? ((byte)0, (byte)255, (byte)0, (byte)255) : ((byte)0, (byte)0, (byte)255, (byte)255);
                    }
                var source = Path.Combine(folder, $"{width}.png");
                using (var file = File.Create(source))
                {
                    var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, file.AsRandomAccessStream());
                    encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, (uint)width, (uint)height, 96, 96, pixels);
                    await encoder.FlushAsync();
                }
                var made = await Paint.PortraitFrom(source);
                if (made is null) { Say(false, $"a picture of {width} by {height}: nothing"); continue; }
                using var stream = new MemoryStream(made).AsRandomAccessStream();
                var decoder = await BitmapDecoder.CreateAsync(stream);
                var data = (await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new(), ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)).DetachPixelData();
                bool IsGreen(int x, int y) => data[(y * 96 + x) * 4 + 1] > 200;
                Say(decoder.PixelWidth == 96 && decoder.PixelHeight == 96 && made.Length < 64 * 1024 && (width == 40 || IsGreen(10, 10) && IsGreen(85, 85) && IsGreen(48, 48)), $"a picture of {width} by {height}, reduced to its middle: {decoder.PixelWidth} by {decoder.PixelHeight}, {made.Length} bytes");
            }
            await File.WriteAllTextAsync(Path.Combine(folder, "not.png"), "not a picture");
            Say(await Paint.PortraitFrom(Path.Combine(folder, "not.png")) is null, "a file that is not a picture is refused");
        }
        catch (Exception error) { Say(false, $"pictures: {error}"); }
        finally { Directory.Delete(folder, recursive: true); }
#pragma warning restore CA1031
    }

    /// <summary>What the demonstration does without: the real library, and what is kept on the disk.</summary>
    private static async Task CheckTheLibrary(string path)
    {
        void Say(bool isGood, string what) => Put(path, $"{(isGood ? "ok     " : "FAULT  ")}{what}\n");
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "WiredBridge.dll"))) return;
        var folder = Directory.CreateTempSubdirectory("wired-check-").FullName;
#pragma warning disable CA1031 // As above.
        try
        {
            var (sealer, id) = (new Dpapi(), Guid.NewGuid());
            Say(new UserSecrets(Path.Combine(folder, "secrets"), sealer).Write("a", [1, 2, 3]) && new UserSecrets(Path.Combine(folder, "secrets"), sealer).Read("a") is [1, 2, 3], "a password is kept, closed by Windows");
            new HistoryFiles(folder, sealer).Save(id, new("c", "Zoé", "zoe", 1, [new("m", "Zoé", "secret é", false, 5, true, true, [new("i", "a.txt", "text/plain", 3, "", false)])]));
            Say(new HistoryFiles(folder, sealer).Conversations(id) is [{ Messages: [{ Text: "secret é", Attachments: [{ Name: "a.txt" }] }] }], "a conversation is kept and read again");
            new ServerFile(Path.Combine(folder, "servers")).Save([new(id, "Essai é", "127.0.0.1", 1, "guest", "Moi", "", false, false)]);
            Say(new ServerFile(Path.Combine(folder, "servers")).Load() is [{ Name: "Essai é" }], "the servers are kept and read again");
            new PreferenceFile(Path.Combine(folder, "preferences")).SavePreferences(new Preferences { Nick = "Moi é" });
            Say(new PreferenceFile(Path.Combine(folder, "preferences")).LoadPreferences().Nick == "Moi é", "the preferences are kept and read again");

            var told = new TaskCompletionSource<ConnectionEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
            var failed = "";
            using (var bridge = new NativeBridge(new(folder, Path.Combine(AppContext.BaseDirectory, "wired.xml"), "Wired check", "0", "0"), System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)))
            {
                bridge.Received += received => { if (received is ConnectionEvent { State: "stopped" or "waiting" } end) told.TrySetResult(end); };
                bridge.Failed += (name, error) => failed = $"{name}: {error.Message}";
                // A port of this computer where nobody listens.
                Say(bridge.OpenSession(new("127.0.0.1", 1, "guest", "Moi", "", false), []) != 0, "the real library is loaded, and takes a session");
                Say(await Task.WhenAny(told.Task, Task.Delay(15_000)) == told.Task && failed.Length == 0, $"it answers, in the words of the contract: {(told.Task.IsCompleted ? $"{told.Task.Result.State}, {told.Task.Result.Reason}" : failed)}");
            }
            Say(true, "it is closed");
            Say(new Microsoft.Windows.AppNotifications.Builder.AppNotificationBuilder().AddArgument("open", "a").AddText("Zoé").MuteAudio().BuildNotification().Payload.Contains("Zoé", StringComparison.Ordinal), "a notification is written, and not shown");
        }
        catch (Exception error) { Say(false, $"the library: {error}"); }
        finally { try { Directory.Delete(folder, recursive: true); } catch (IOException) { } }
#pragma warning restore CA1031
    }

    private static void CheckTheRest(string path, Func<object> makeWindow)
    {
        void Say(bool isGood, string what) => Put(path, $"{(isGood ? "ok     " : "FAULT  ")}{what}\n");
#pragma warning disable CA1031 // As above.
        void Try(string name, Func<object> make)
        {
            try { make(); Say(true, name); } catch (Exception error) { Say(false, $"{name}: {error}"); }
        }
        try
        {
            const string text = "Copié : é 日本 🙂\nseconde ligne";
            Desk.Copy(text);
            var asked = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent().GetTextAsync().AsTask();
            var found = asked.Wait(3_000) ? asked.Result : "";
            Say(found.ReplaceLineEndings("\n") == text, $"a message is copied: {found.Length} letters");
        }
        catch (Exception error) { Say(false, $"copying: {error.GetType().Name}, {error.Message}"); }
#pragma warning restore CA1031
        // Last: without a desktop, Windows may end the program for these two, whatever they hold.
        Mark("an empty window");
        Try("an empty window", () => new Window());
        Mark("the window");
        Try("the window", makeWindow);
        Put(path, "end\n");
        Environment.Exit(0);
    }

    public static async void Start(Window window, AppModel model)
    {
        if (Folder is not { } folder) return;
        try
        {
            Directory.CreateDirectory(folder);
            if (Environment.GetCommandLineArgs().Contains("--mentions")) { await Mentions(window, model, folder); Environment.Exit(0); }
            window.AppWindow.ResizeClient(new(1180, 760));
            var root = (FrameworkElement)window.Content;
            await Task.Delay(2_500);
            // The library is looked for once the window is there.
            for (var waited = 0; model.CanConnect && !Environment.GetCommandLineArgs().Contains("--demo") && waited < 40; waited++) await Task.Delay(500);
            if (!model.CanConnect)
            {
                foreach (var theme in new[] { ElementTheme.Light, ElementTheme.Dark })
                {
                    root.RequestedTheme = theme;
                    await Task.Delay(700);
                    await Draw(root, Path.Combine(folder, $"{theme}-incomplete.png"));
                }
                Environment.Exit(0);
            }
            var garden = model.Servers[0];
            await Try(folder, model, garden, ((MainWindow)window).ServerShown.ChatShown.Transcript);
            foreach (var theme in new[] { ElementTheme.Light, ElementTheme.Dark })
            {
                root.RequestedTheme = theme;
                var number = 0;
                async Task Take(string name, int wait = 900)
                {
                    await Task.Delay(wait);
                    await Draw(root, Path.Combine(folder, $"{theme}-{++number:00}-{name}.png"));
                }
                model.Selected = garden;
                garden.Section = Section.Chat;
                await Take("chat");
                garden.Chats[0].Draft = "/";
                await Take("commands");
                garden.Chats[0].Draft = "";
                // A film that could tell its place: the question, before anything is joined.
                var film = Path.Combine(Path.GetTempPath(), "Visite du jardin.mkv");
                await File.WriteAllTextAsync(film, "not a film");
                garden.Chats[0].Attach([film]);
                await Take("place-question");
                garden.Chats[0].Files.Accept();
                await Take("place-joined");
                garden.Chats[0].Files.Clear();
                File.Delete(film);
                garden.Section = Section.Messages;
                garden.Messages.Selected = garden.Messages.All[0];
                await Take("messages");
                garden.Messages.Selected = garden.Messages.All.First(talk => talk.Nick == "Lou");
                await Take("message-away");
                garden.Section = Section.Boards;
                await Take("boards");
                garden.Boards.SelectedBoard = garden.Boards.Boards.First(board => board.Name == "Jardin");
                await Task.Delay(300);
                garden.Boards.SelectedThread = garden.Boards.Threads.First(thread => thread.HasReplies);
                await Take("thread");
                garden.Section = Section.Files;
                if (!garden.Transfers.HasAny) { await Task.Delay(400); garden.Files.Download([garden.Files.Entries[^1], garden.Files.Entries.First(file => file.Name == "Photos")], Path.GetTempPath()); await Task.Delay(2_000); }
                garden.Files.Go("/Archives/2025/Potager");
                await Task.Delay(500);
                garden.Files.Choose(garden.Files.Folder, [garden.Files.Folder.Entries[0]]);
                await Take("files");
                garden.Files.Layout = FilesLayout.List;
                garden.Files.Go("/");
                await Task.Delay(400);
                if (garden.Files.Rows.FirstOrDefault(row => row.File.Name == "Archives") is { IsUnfolded: false } archives) garden.Files.Unfold(archives, true);
                await Take("files-list");
                garden.Files.Layout = FilesLayout.Columns;
                garden.Section = Section.About;
                await Take("about");
                // A dialog is drawn apart: it is not in the window for the system.
                async Task Show(Microsoft.UI.Xaml.Controls.ContentDialog dialog, string name)
                {
                    (dialog.XamlRoot, dialog.RequestedTheme) = (root.XamlRoot, theme);
                    var shown = dialog.ShowAsync();
                    await Task.Delay(700);
                    if (Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot) is [.., { Child: { } child }]) await Draw(child, Path.Combine(folder, $"{theme}-{++number:00}-{name}.png"));
                    dialog.Hide();
                    await shown;
                }
                // A window of its own draws itself.
                async Task Apart<T>(string name, int width, int height, Func<T> make, Action<T>? prepare = null) where T : UserControl, ISheet
                {
                    T? made = null;
                    Sheet.Show(name, width, height, () => made = make());
                    if (Sheet.Shown(name) is not FrameworkElement shown) return;
                    shown.RequestedTheme = theme;
                    await Task.Delay(700);
                    if (made is not null) prepare?.Invoke(made);
                    await Task.Delay(500);
                    await Draw(shown, Path.Combine(folder, $"{theme}-{++number:00}-{name}.png"));
                    Sheet.CloseAll();
                }
                await Apart("settings", 780, 620, () => new Views.PreferencesView(model));
                await Apart("transfers", 620, 520, () => new Views.TransfersView(model.Transfers, isApart: true));
                await Apart("favourite", 560, 700, () => new Views.ServerEditor(model.DraftOf(garden), _ => true));
                AccountDraft? account = null;
                garden.Section = Section.Administration;
                await Take("server-settings");
                garden.Administration.Part = AdministrationPart.Accounts;
                await Task.Delay(500);
                garden.Administration.Edit(garden.Administration.Accounts.First(one => one.Name == "camille"), (found, _) => account = found);
                await Task.Delay(500);
                if (account is not null)
                {
                    await Apart("account", 820, 680, () => new Views.AccountEditor(account));
                    foreach (var choice in account.Choices.Where(choice => choice.CanGive && !choice.IsOn).Take(2)) choice.IsOn = true;
                    await Apart("account-rights", 820, 680, () => new Views.AccountEditor(account), editor => editor.ShowRightsForPicture());
                }
                garden.Section = Section.Chat;
                var oskar = garden.Chats[0].People.First(person => person.Nick == "Oskar");
                await Show(new Views.ModerationDialog(new(garden, oskar, garden.Chats[0], ModerationKind.Ban)), "ban");
                await Show(new Views.PasswordDialog(garden), "password");
                if (!garden.Chats.Any(chat => chat.IsPrivate)) { garden.CreatePrivate(oskar); await Task.Delay(4_000); }
                garden.SelectedChat = garden.Chats.First(chat => chat.IsPrivate);
                garden.Section = Section.Chat;
                await Take("private-chat");
                garden.SelectedChat = garden.Chats[0];
                garden.Section = Section.Chat;
                window.AppWindow.ResizeClient(new(560, 700));
                await Take("narrow-chat");
                garden.Section = Section.Messages;
                await Take("narrow-message");
                garden.Section = Section.Chat;
                window.AppWindow.ResizeClient(new(1180, 760));
                if (model.Servers[2].State == ServerState.Offline) model.Servers[2].Connect.Execute(null);
                model.Selected = model.Servers[2];
                await Take("identity-changed");
                model.Selected = model.Servers[3];
                await Take("away");
            }
            GC.Collect();
            var process = System.Diagnostics.Process.GetCurrentProcess();
            await File.WriteAllTextAsync(Path.Combine(folder, "measures.txt"),
                $"private {process.PrivateMemorySize64 >> 20} MB, working set {process.WorkingSet64 >> 20} MB, managed {GC.GetTotalMemory(false) >> 20} MB, {process.Threads.Count} threads, .NET {Environment.Version} {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
            Environment.Exit(0);
        }
        catch (Exception error) { Fail(error); }
    }

    /// <summary>
    /// Whether the list keeps to its end: messages of all heights, by tens, and the
    /// end must be in view each time for someone who is there; not for someone who reads back, until they write.
    /// </summary>
    private static async Task Try(string folder, AppModel model, ServerModel server, Controls.TranscriptView view)
    {
        var chat = server.Chats[0];
        var results = new List<string>();
        void Say(string text, bool isOwn = false) => chat.Apply(new Wired.Bridge.ChatMessageEvent(1, false, isOwn ? new(1, "Rose", "", false, 0) : new(3, "Oskar", "", false, 0), text, isOwn, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), []));
        void Result(string name, bool isGood) => results.Add($"{(isGood ? "ok    " : "FAULT ")} {name}: {view.DistanceToEnd:0.0} from the end");
        for (var round = 0; round < 12; round++)
        {
            for (var index = 0; index < 25; index++) Say(string.Join(' ', Enumerable.Repeat("mot", 1 + (index * 37 + round * 11) % 160)));
            await Task.Delay(250);
            Result($"round {round + 1}, 25 messages at once", view.DistanceToEnd <= 1);
        }
        // To another server and back, with a short chat, a long one and a very long one.
        var other = model.Servers[1];
        foreach (var count in new[] { 80, 250, 1_200 })
        {
            chat.Draft = "/clear";
            chat.Send.Execute(null);
            for (var index = 0; index < count; index++) Say($"{index} " + string.Join(' ', Enumerable.Repeat("mot", 1 + index * 37 % 90)));
            await Task.Delay(400);
            for (var turn = 0; turn < 3; turn++)
            {
                model.Selected = other;
                await Task.Delay(300);
                model.Selected = server;
                await Task.Delay(500);
                Result($"{count} messages, back from another server ({chat.Transcript.Lines.Count} lines shown)", view.DistanceToEnd <= 1);
            }
            // Up, by a hand: what was under the eyes stays there while older messages come above.
            var (pages, held) = (0, 0);
            while (chat.Transcript.CanLoadOlder && pages < 30)
            {
                var before = chat.Transcript.Lines.Count;
                var top = chat.Transcript.Lines[1];
                view.ScrollBackForTrial();
                await Task.Delay(350);
                if (chat.Transcript.Lines.Count == before) break;
                pages++;
                if (view.IsSeen(top)) held++;
            }
            Result($"{count} messages, {pages} pages read back, the place kept {held} times, {chat.Transcript.Lines.Count} lines", held == pages && !chat.Transcript.CanLoadOlder);
        }
        view.ScrollBackForTrial();
        await Task.Delay(500);
        Say("Quelqu’un parle");
        await Task.Delay(400);
        Result("reading back, someone speaks", view.DistanceToEnd > 100);
        await Task.Delay(1_000);
        Say(string.Join(' ', Enumerable.Repeat("ma réponse", 40)), isOwn: true);
        await Task.Delay(600);
        Result("reading back, one speaks", view.DistanceToEnd <= 1);
        await File.WriteAllLinesAsync(Path.Combine(folder, "scrolling.txt"), results);
        // The pictures show the chat as it was.
        chat.Draft = "/clear";
        chat.Send.Execute(null);
        server.Connect.Execute(null);
        server.Disconnect.Execute(null);
        await Task.Delay(200);
        server.Connect.Execute(null);
        await Task.Delay(800);
    }

    /// <summary>"--demo --pictures folder --mentions": what names the user, wherever it is shown.</summary>
    private static async Task Mentions(Window window, AppModel model, string folder)
    {
        window.AppWindow.ResizeClient(new(1000, 640));
        var root = (FrameworkElement)window.Content;
        await Task.Delay(1_500);
        NameTheUser(model);
        var garden = model.Servers[0];
        foreach (var theme in new[] { ElementTheme.Light, ElementTheme.Dark })
        {
            root.RequestedTheme = theme;
            garden.Section = Section.Chat;
            await Task.Delay(700);
            await Draw(root, Path.Combine(folder, $"{theme}-chat.png"));
            garden.Section = Section.Boards;
            await Task.Delay(700);
            await Draw(root, Path.Combine(folder, $"{theme}-boards.png"));
        }
    }

    /// <summary>In the chat on screen, in another one, on a coloured message, in an action, and on another server.</summary>
    internal static void NameTheUser(AppModel model)
    {
        var garden = model.Servers[0];
        var (nick, now, oskar) = (garden.CurrentNick, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), new Wired.Bridge.Person(3, "Oskar", "", false, 0));
        void Say(ChatModel chat, string text, bool isMention = true, bool isAction = false) => chat.Apply(new Wired.Bridge.ChatMessageEvent(chat.Id, isAction, oskar, text, false, now, [], Mention: isMention ? true : null));
        model.Selected = garden;
        garden.SelectedChat = garden.Chats[0];
        model.Preferences = model.Preferences with { WatchedWords = [new("arrosoir", WatchColor.Green)] };
        Say(garden.Chats[0], "Les graines sont arrivées ce matin.", isMention: false);
        Say(garden.Chats[0], $"@{nick}, peux-tu relire la liste ? Elle est sur https://example.org/liste");
        Say(garden.Chats[0], $"{nick}, ton arrosoir est près de la porte.");
        Say(garden.Chats[0], $"attend {nick} au jardin", isAction: true);
        for (var count = 0; count < 3; count++) Say(garden.Chats[1], $"{nick} ?");
        foreach (var server in model.Servers.Skip(1).Take(1)) if (server.Chats.Count > 0) Say(server.Chats[0], $"{server.CurrentNick} ?");
    }

    private static async Task Draw(UIElement element, string path)
    {
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(element);
        var pixels = (await bitmap.GetPixelsAsync()).ToArray();
        using var file = File.Create(path);
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, file.AsRandomAccessStream());
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixels);
        await encoder.FlushAsync();
    }
}
#endif

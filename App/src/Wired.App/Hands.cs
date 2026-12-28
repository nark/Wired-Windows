using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Wired.Desktop.Views;
using Wired.ViewModels;

namespace Wired.Desktop;

/// <summary>One dialog at a time in the whole program: the system fails for a second one, even in another window.</summary>
internal static class OneDialog
{
    private static Action? forward;
    private static object? owner;
    public static bool IsOpen => owner is not null;
    /// <summary>Something else may be asked now.</summary>
    public static event Action? Ended;

    /// <summary>None when another one waits for its answer: it is brought in front instead.</summary>
    public static async Task<ContentDialogResult> Ask(object window, ContentDialog dialog, FrameworkElement root, Action comeForward)
    {
        if (IsOpen) { forward?.Invoke(); return ContentDialogResult.None; }
        if (root.XamlRoot is null) return ContentDialogResult.None;
        (owner, forward) = (window, comeForward);
        try
        {
            (dialog.XamlRoot, dialog.RequestedTheme) = (root.XamlRoot, root.ActualTheme);
            return await dialog.ShowAsync();
        }
        finally { Gone(window); }
    }

    /// <summary>A window that is closed takes its dialog with it, which may never answer.</summary>
    public static void Gone(object window)
    {
        if (owner != window) return;
        (owner, forward) = (null, null);
        Ended?.Invoke();
    }
}

/// <summary>What a window that shows a server does for it: the dialogs, the other windows, the keys, and the words when something is refused. Each window has its own.</summary>
internal sealed class Hands
{
    private readonly AppModel model;
    private readonly object owner;
    private readonly Action comeForward;
    private readonly FrameworkElement root;
    private readonly InfoBar problem;
    private readonly ServerView view;
    private readonly Action lookAtTransfers;
    private readonly ITexts texts = Desk.Texts;

    /// <param name="owner">The window, whose dialogs these are.</param>
    public Hands(AppModel model, object owner, Action comeForward, FrameworkElement root, InfoBar problem, ServerView view, Action lookAtTransfers)
    {
        (this.model, this.owner, this.comeForward, this.root, this.problem, this.view, this.lookAtTransfers) = (model, owner, comeForward, root, problem, view, lookAtTransfers);
        problem.Visibility = Visibility.Collapsed;
        view.Texts = texts;
        Serve();
        AddKeys();
    }

    private ServerModel? Server => view.Server;

    public void ComeForward() => comeForward();
    public static void ComeForward(Window window)
    {
        if (window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } away) away.Restore();
        window.Activate();
    }

    public Task<ContentDialogResult> Ask(ContentDialog dialog) => OneDialog.Ask(owner, dialog, root, ComeForward);
    private async Task<bool> IsSure(string title, string text, string button) => await Ask(new ConfirmDialog(title, text, button)) == ContentDialogResult.Primary;

    // What is said at the top

    public void Tell(string text, string? button = null, Action? act = null)
    {
        (problem.ActionButton, problem.Message, problem.Severity, problem.IsClosable, problem.Visibility, problem.IsOpen) = (null, text, InfoBarSeverity.Warning, true, Visibility.Visible, true);
        if (button is null || act is null) return;
        var made = new Button { Content = button };
        made.Click += (_, _) => act();
        problem.ActionButton = made;
    }

    /// <summary>What did not work: the words go away, and the window of the errors keeps them.</summary>
    public void TellError(string text) => Tell(text, texts["Errors_Open"], ShowErrors);
    private void Refused(string? wrong) { if (wrong is not null) Tell(wrong); }

    // Windows for what does not fit in a dialog

    public void ShowErrors() => Sheet.Show("errors", 720, 520, () => new ErrorsView(model.Errors));
    public void ShowPreferences() { if (model.CanConnect) Sheet.Show("preferences", 780, 620, () => new PreferencesView(model)); }
    public void ShowTransfers() => Sheet.Show("transfers", 620, 520, () => new TransfersView(model.Transfers, isApart: true));
    public void ShowHistory(ChatModel? chat) => Sheet.Show("history", 900, 640, () => new ArchiveView(new ArchiveModel(model, Server, chat is { IsPrivate: false } ? chat.Id : 1)));
    public void Edit(ServerDraft draft)
    {
        if (model.CanConnect) Sheet.Show($"server:{(draft.IsNew ? draft.Address : draft.Id)}", 560, 700, () => new ServerEditor(draft, model.Save, model.ConnectOnly));
    }
    private static int Of(FilesModel files) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(files);

    // What the pages ask for

    private void Serve()
    {
        view.AboutAsked += (server, person) => server.AskAbout(person, async card => { if (card is not null) await Ask(new PersonDialog(card)); });
        view.TopicAsked += async chat =>
        {
            var dialog = new TopicDialog(chat);
            if (await Ask(dialog) == ContentDialogResult.Primary && dialog.Text != chat.Topic) chat.SetTopic(dialog.Text, Refused);
        };
        view.NewMessageAsked += async messages =>
        {
            var dialog = new RecipientDialog(messages);
            if ((await Ask(dialog) == ContentDialogResult.Primary || dialog.IsDone) && dialog.Chosen is { } person) messages.Start(person, Refused);
        };
        view.RemoveTalkAsked += async (messages, talk) =>
        {
            if (await Ask(new RemoveTalkDialog(texts.Format("RemoveTalk_Title", talk.Nick))) == ContentDialogResult.Primary) messages.Remove(talk);
        };
        view.FileNameAsked += async (files, file) => await Ask(new FileNameDialog(files, file, texts));
        view.FolderAsked += async (files, place) => await Ask(new FileNameDialog(files, place, texts, files.CanChooseKind));
        view.DeleteFilesAsked += async (files, chosen) => { if (await Ask(new DeleteFilesDialog(chosen, texts)) == ContentDialogResult.Primary) files.Delete(chosen, Refused); };
        view.FilePreviewAsked += (files, file) => Sheet.Show($"preview:{Of(files)}:{file.Path}", 1000, 760, () => new PictureView(files, file));
        view.FileCardAsked += (files, file) => files.Look(file, card => { if (card is not null) Sheet.Show($"file:{Of(files)}:{file.Path}", 520, 640, () => new FileSheet(card)); });
        view.GuestAsked += async chat =>
        {
            var dialog = new RecipientDialog(chat);
            if ((await Ask(dialog) == ContentDialogResult.Primary || dialog.IsDone) && dialog.Chosen?.User is { } user) chat.Invite(user, Refused);
        };
        view.PublicChatAsked += async server => await Ask(new ChatNameDialog(server));
        view.DeleteChatAsked += async chat => { if (await IsSure(texts.Format("DeleteChat_Title", chat.Name), texts["DeleteChat_Text"], texts["Delete_Button"])) chat.Delete(Refused); };
        view.ModerationAsked += async (server, person, chat, kind) => await Ask(new ModerationDialog(new(server, person, chat, kind)));
        view.AccountAsked += draft => Sheet.Show($"account:{draft.Place}", 820, 680, () => new AccountEditor(draft));
        view.DeleteAccountAsked += async (administration, account) => { if (await IsSure(texts.Format("Account_DeleteTitle", account.Name), texts["Account_DeleteText"], texts["Delete_Button"])) administration.Delete(account, Refused); };
        view.BanAsked += async (administration, address) => await Ask(new BanDialog(administration, address));
        view.BoardAsked += Change;
        view.MoveThreadAsked += async (boards, thread) => await Ask(new PlaceDialog(thread.Subject, boards.Boards.Select(board => board.Path).Where(path => path != boards.SelectedBoard?.Path), (place, then) => boards.Move(thread, place, then)));
        view.DeleteThreadAsked += async (boards, thread) => { if (await IsSure(texts["DeleteThread_Title"], texts["DeleteThread_Text"], texts["Delete_Button"])) boards.Delete(thread, Refused); };
        view.PasswordAsked += async server => await Ask(new PasswordDialog(server));
        view.ForgetAsked += Forget;
        view.QuestionAsked += (_, server) => Show(server);
        view.EditPostAsked += post => Sheet.Show($"post:{post.Place}", 640, 560, () => new PostEditor(post));
        view.DeletePostAsked += async post =>
        {
            var (title, text) = post.HasSubject ? (texts["DeleteThread_Title"], texts["DeleteThread_Text"]) : (texts["DeletePost_Title"], texts["DeletePost_Text"]);
            if (await IsSure(title, text, texts["Delete_Button"])) post.Delete(Refused);
        };
        view.ChatAboutAsked += async (server, item) => await Ask(new ChatAboutDialog(new ChatAbout(server, item)));
        view.NewThreadAsked += boards => Sheet.Show($"thread:{boards.GetHashCode()}:{boards.SelectedBoard?.Path}", 640, 560, () => new PostEditor(boards));
    }

    private async void Change(BoardsModel boards, BoardModel? board, string act)
    {
        switch (act)
        {
            case "new": await Ask(new BoardDialog(boards, null, boards.NewRights)); break;
            case "forget" when board?.Smart is { } smart: if (await IsSure(texts.Format("SmartBoard_DeleteTitle", board.Name), texts["SmartBoard_DeleteText"], texts["Delete_Button"])) boards.Remove(smart); break;
            case "smart": await Ask(new SmartBoardDialog(boards, board?.Smart)); break;
            case "rename" when board is not null: await Ask(new FileNameDialog(texts["FileName_Rename"], board.Name, boards.Problem, (name, then) => boards.Rename(board, name, then))); break;
            case "move" when board is not null: await Ask(new PlaceDialog(board.Name, boards.PlacesFor(board), (place, then) => boards.Move(board, place, then))); break;
            case "rights" when board is not null: boards.ReadRights(board, async (rights, wrong) => { if (rights is null) Refused(wrong); else await Ask(new BoardDialog(boards, board, rights)); }); break;
            case "delete" when board is not null: if (await IsSure(texts.Format("Board_DeleteTitle", board.Name), texts["Board_DeleteText"], texts["Delete_Button"])) boards.Delete(board, Refused); break;
        }
    }

    public async void Forget(ServerModel server)
    {
        var title = texts.Format("Forget_Title", server.Name);
        ContentDialog question = server.ForgetsLater ? new ConfirmDialog(title, texts["Forget_LaterText"], texts["Forget_LaterButton"]) : new ForgetDialog(title);
        if (await Ask(question) == ContentDialogResult.Primary) server.ForgetIdentity();
    }

    public async void Show(ServerModel server)
    {
        if (server.Question is not { } question) return;
        switch (await Ask(new TrustDialog(question)))
        {
            // Only what the user pressed counts: closed by Escape, the question stays in its bar.
            case ContentDialogResult.Secondary: question.Accept(); break;
            case ContentDialogResult.Primary: question.Refuse(); break;
        }
    }

    /// <summary>An address that was clicked, here or elsewhere.</summary>
    public async Task Show(LinkRequest request)
    {
        ComeForward();
        var folder = Desk.Downloads;
        switch (await Ask(new LinkDialog(request, folder)))
        {
            case ContentDialogResult.Primary: request.Accept(folder); break;
            case ContentDialogResult.Secondary: Edit(request.Add()); break;
            default: request.Refuse(); break;
        }
    }

    // The keys of every window that shows a server

    /// <summary>With Ctrl.</summary>
    public void Key(VirtualKey key, Action act, bool isShift = false)
    {
        var made = new KeyboardAccelerator { Key = key, Modifiers = isShift ? VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift : VirtualKeyModifiers.Control };
        made.Invoked += (_, e) => { e.Handled = true; act(); };
        root.KeyboardAccelerators.Add(made);
    }

    private void AddKeys()
    {
        foreach (var section in Enum.GetValues<Section>()) Key(VirtualKey.Number1 + (int)section, () => { if (Server is { ShowsEmpty: false } server && model.CanConnect && (section != Section.Administration || server.Administration.IsAllowed)) server.Section = section; });
        Key(VirtualKey.F, view.FocusSearch);
        Key(VirtualKey.H, () => ShowHistory(Server?.SelectedChat));
        Key(VirtualKey.J, () => { if (model.CanConnect) lookAtTransfers(); });
        Key(VirtualKey.E, ShowErrors, isShift: true);
        Key(VirtualKey.K, () => { if (Server is { } server && server.Connect.CanExecute(null)) server.Connect.Execute(null); }, isShift: true);
        // As on the Mac: Ctrl+D disconnects, Ctrl+Shift+D chats about what is selected.
        Key(VirtualKey.D, () => { if (Server is { } server && server.Disconnect.CanExecute(null)) server.Disconnect.Execute(null); });
        Key(VirtualKey.T, view.AskTopic, isShift: true);
        Key(VirtualKey.D, view.ChatAboutSelection, isShift: true);
        Key(VirtualKey.M, () => Server?.GoToMention(), isShift: true);
        Key(VirtualKey.B, () => { if (Server is { Messages.CanAnnounce: true } server) server.Messages.ShowAnnouncements(); }, isShift: true);
        Key(VirtualKey.S, () => { if (Server is not null) view.TogglePane(); }, isShift: true);
        // The comma: as in the terminal and the code editors of Windows. It has no name.
        Key((VirtualKey)188, ShowPreferences);
    }
}

/// <summary>Where a window was, unless that screen is gone.</summary>
internal static class Places
{
    public static void Put(AppWindow window, WindowPlace? place)
    {
        if (place is null || place.Width < 300 || place.Height < 300) return;
        var wanted = new Windows.Graphics.RectInt32(place.X, place.Y, place.Width, place.Height);
        var area = DisplayArea.GetFromRect(wanted, DisplayAreaFallback.Nearest).WorkArea;
        // Its bar must stay in reach of the hand.
        var (width, height) = (Math.Min(wanted.Width, area.Width), Math.Min(wanted.Height, area.Height));
        window.MoveAndResize(new(Math.Clamp(wanted.X, area.X, area.X + area.Width - width), Math.Clamp(wanted.Y, area.Y, area.Y + area.Height - height), width, height));
        if (place.IsMaximized) (window.Presenter as OverlappedPresenter)?.Maximize();
    }

    /// <summary>Null when it cannot be known: maximised or put away, a window does not say what it was before.</summary>
    public static WindowPlace? Of(AppWindow window, WindowPlace? former) => window.Presenter is not OverlappedPresenter presenter ? null : presenter.State switch
    {
        OverlappedPresenterState.Restored => new(window.Position.X, window.Position.Y, window.Size.Width, window.Size.Height, false),
        OverlappedPresenterState.Maximized when former is not null => former with { IsMaximized = true },
        _ => null,
    };
}

using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

public sealed partial class ServerView : UserControl, INotifyPropertyChanged
{
    private ServerModel? server;

    public event PropertyChangedEventHandler? PropertyChanged;
    internal event EventHandler<ServerModel>? QuestionAsked;
    internal event Action<ServerModel, PersonModel>? AboutAsked;
    internal event Action<ChatModel>? TopicAsked;
    internal event Action<ConversationsModel>? NewMessageAsked;
    internal event Action<ConversationsModel, ConversationModel>? RemoveTalkAsked;
    internal event Action<BoardsModel>? NewThreadAsked;
    internal event Action<FilesModel, FileModel>? FileNameAsked;
    internal event Action<FilesModel, string>? FolderAsked;
    internal event Action<FilesModel, IReadOnlyList<FileModel>>? DeleteFilesAsked;
    internal event Action<FilesModel, FileModel>? FileCardAsked;
    internal event Action<FilesModel, FileModel>? FilePreviewAsked;
    internal event Action<ChatModel>? GuestAsked;
    internal event Action<ServerModel>? PublicChatAsked;
    internal event Action<ChatModel>? DeleteChatAsked;
    internal event Action<ChatModel>? ShareChatAsked;
    internal event Action<FilesModel, FileModel>? ShareFolderAsked;
    internal void AskShare(FilesModel files, FileModel file) => ShareFolderAsked?.Invoke(files, file);
    internal event Action<ChatSection>? HideChatsAsked;
    internal event Action<ServerModel, PersonModel, ChatModel?, ModerationKind>? ModerationAsked;
    internal event Action<ServerModel>? PasswordAsked;
    internal event Action<ServerModel>? ForgetAsked;
    internal event Action<AccountDraft>? AccountAsked;
    internal event Action<AdministrationModel, AccountModel>? DeleteAccountAsked;
    internal event Action<AdministrationModel, string?>? BanAsked;
    internal event Action<LinkedServersModel, LinkedServerModel?, string>? LinksAsked;
    internal event Action<BoardsModel, BoardModel?, string>? BoardAsked;
    internal event Action<BoardsModel, ThreadModel>? MoveThreadAsked;
    internal event Action<BoardsModel, ThreadModel>? DeleteThreadAsked;
    internal event Action<PostModel>? EditPostAsked;
    internal event Action<PostModel>? DeletePostAsked;
    internal event Action<ServerModel, SharedItem>? ChatAboutAsked;
    internal event Action<PublishQuestion>? PublishAsked;
    internal event Action<ServerModel, Concerned>? ReportAsked;
    private void Report(ServerModel here, Concerned person) => ReportAsked?.Invoke(here, person);
    internal ITexts? Texts { get; set; }
    internal ChatView ChatShown => Chat;

    public ServerView()
    {
        InitializeComponent();
        ActualThemeChanged += (_, _) => Bindings.Update();
        Chat.AboutAsked += OnAbout;
        Chat.TopicAsked += OnTopic;
        Chat.ReportAsked += Report;
        Chat.GuestAsked += chat => GuestAsked?.Invoke(chat);
        Chat.PublicChatAsked += here => PublicChatAsked?.Invoke(here);
        Chat.ShareChatAsked += chat => ShareChatAsked?.Invoke(chat);
        Chat.HideChatsAsked += section => HideChatsAsked?.Invoke(section);
        Chat.DeleteChatAsked += chat => DeleteChatAsked?.Invoke(chat);
        Chat.ModerationAsked += (here, person, chat, kind) => ModerationAsked?.Invoke(here, person, chat, kind);
        Sections.DisplayModeChanged += (_, _) => Head.Visibility = Sections.IsPaneOpen ? Visibility.Visible : Visibility.Collapsed;
    }

#pragma warning disable CA1822 // As above, for a binding.
    internal string AppVersion => Desk.Texts.Format("Preferences_Version", Desk.Version);
#pragma warning restore CA1822
    internal bool HasServer => server is not null;

    internal ServerModel? Server
    {
        get => server;
        set
        {
            if (server == value) return;
            if (server is not null) server.PropertyChanged -= ServerChanged;
            server = value;
            if (server is not null) server.PropertyChanged += ServerChanged;
            PropertyChanged?.Invoke(this, new(null));
            Bindings.Update();
            Chat.Server = server;
            ShowSection();
            ShowBanner();
        }
    }

    private void ServerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ServerModel.Section) or "") ShowSection();
        if (e.PropertyName is nameof(ServerModel.Banner) or "") ShowBanner();
    }

    private async void ShowBanner()
    {
        var shown = server;
        (Banner.Source, Banner.Visibility) = (null, Visibility.Collapsed);
        if (shown?.Banner is not { } data) return;
        var picture = await Paint.Picture(data);
        // Another server may have been chosen meanwhile.
        if (server == shown) (Banner.Source, Banner.Visibility) = (picture, Paint.ShownIf(picture is not null));
    }

    private void SectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs e)
    {
        if (isShowing || server is null) return;
        server.Section = ReferenceEquals(e.SelectedItem, MessagesSection) ? Section.Messages : ReferenceEquals(e.SelectedItem, BoardsSection) ? Section.Boards : ReferenceEquals(e.SelectedItem, FilesSection) ? Section.Files : ReferenceEquals(e.SelectedItem, AdministrationSection) ? Section.Administration
            : ReferenceEquals(e.SelectedItem, InfoSection) ? Section.About : Section.Chat;
    }

    private bool isShowing;

    /// <summary>The section of this server, which stays its own when one goes from server to server.</summary>
    private void ShowSection()
    {
        if (server is null)
        {
            // It is in another window now: no page of this one follows it any more.
            if (Messages is not null) Messages.Server = null;
            if (Boards is not null) Boards.Server = null;
            if (Files is not null) Files.Server = null;
            if (Administration is not null) Administration.Server = null;
            return;
        }
        var section = server.Section;
        isShowing = true;
        Sections.SelectedItem = section switch { Section.Messages => MessagesSection, Section.Boards => BoardsSection, Section.Files => FilesSection, Section.Administration => AdministrationSection, Section.About => InfoSection, _ => ChatSection };
        isShowing = false;
        if (section == Section.Messages && Messages is null)
        {
            FindName(nameof(Messages));
            Messages!.Texts = Texts;
            Messages.ReportAsked += Report;
            Messages.NewAsked += messages => NewMessageAsked?.Invoke(messages);
            Messages.RemoveAsked += (messages, talk) => RemoveTalkAsked?.Invoke(messages, talk);
        }
        if (section == Section.Boards && Boards is null)
        {
            FindName(nameof(Boards));
            Boards!.Texts = Texts;
            Boards.ReportAsked += Report;
            Boards.PublishAsked += question => PublishAsked?.Invoke(question);
            Boards.NewAsked += boards => NewThreadAsked?.Invoke(boards);
            Boards.BoardAsked += (boards, board, act) => BoardAsked?.Invoke(boards, board, act);
            Boards.MoveThreadAsked += (boards, thread) => MoveThreadAsked?.Invoke(boards, thread);
            Boards.DeleteThreadAsked += (boards, thread) => DeleteThreadAsked?.Invoke(boards, thread);
            Boards.EditAsked += post => EditPostAsked?.Invoke(post);
            Boards.DeleteAsked += post => DeletePostAsked?.Invoke(post);
            Boards.ChatAboutAsked += (here, item) => ChatAboutAsked?.Invoke(here, item);
        }
        if (section == Section.Files && Files is null)
        {
            FindName(nameof(Files));
            Files!.Texts = Texts;
            Files.NameAsked += (files, file) => FileNameAsked?.Invoke(files, file);
            Files.FolderAsked += (files, place) => FolderAsked?.Invoke(files, place);
            Files.DeleteAsked += (files, chosen) => DeleteFilesAsked?.Invoke(files, chosen);
            Files.PreviewAsked += (files, file) => FilePreviewAsked?.Invoke(files, file);
            Files.ShareAsked += AskShare;
            Files.BranchAsked += AskBoard;
            Files.CardAsked += (files, file) => FileCardAsked?.Invoke(files, file);
            Files.ChatAboutAsked += (here, item) => ChatAboutAsked?.Invoke(here, item);
        }
        if (section == Section.Administration && Administration is null)
        {
            FindName(nameof(Administration));
            Administration!.AccountAsked += draft => AccountAsked?.Invoke(draft);
            Administration.DeleteAsked += (model, account) => DeleteAccountAsked?.Invoke(model, account);
            Administration.LinksAsked += (links, one, act) => LinksAsked?.Invoke(links, one, act);
            Administration.BanAsked += (model, address) => BanAsked?.Invoke(model, address);
            Administration.ModerationAsked += (here, person, kind) => ModerationAsked?.Invoke(here, person, null, kind);
        }
        if (section == Section.About) FindName(nameof(Info));
        if (Messages is not null) Messages.Server = server;
        if (Boards is not null) Boards.Server = server;
        if (Files is not null) Files.Server = server;
        if (Administration is not null) Administration.Server = server;
        Chat.Visibility = Paint.ShownIf(section == Section.Chat);
        if (Messages is not null) Messages.Visibility = Paint.ShownIf(section == Section.Messages);
        if (Boards is not null) Boards.Visibility = Paint.ShownIf(section == Section.Boards);
        if (Files is not null) Files.Visibility = Paint.ShownIf(section == Section.Files);
        if (Administration is not null) Administration.Visibility = Paint.ShownIf(section == Section.Administration);
        if (Info is not null) Info.Visibility = Paint.ShownIf(section == Section.About);
    }

    private void OnAbout(PersonModel person) { if (server is not null) AboutAsked?.Invoke(server, person); }
    private void OnTopic(ChatModel chat) => TopicAsked?.Invoke(chat);

    /// <summary>Closed, the pane has room for symbols alone.</summary>
    private void PaneOpening(NavigationView sender, object e) => Head.Visibility = Visibility.Visible;
    private void PaneClosing(NavigationView sender, NavigationViewPaneClosingEventArgs e) => Head.Visibility = Visibility.Collapsed;

    /// <summary>The field where one looks for something, on the page that is on screen.</summary>
    internal void FocusSearch()
    {
        if (server is null) return;
        switch (server.Section)
        {
            case Section.Chat: Chat?.FocusSearch(); break;
            case Section.Messages: Messages?.FocusSearch(); break;
            case Section.Boards: Boards?.FocusSearch(); break;
            case Section.Files: Files?.FocusSearch(); break;
            case Section.Administration: Administration?.FocusSearch(); break;
        }
    }

    internal void AskTopic() { if (server is { SelectedChat: { CanSetTopic: true } chat }) { server.Section = Section.Chat; OnTopic(chat); } }

    internal void TogglePane() => Sections.IsPaneOpen = !Sections.IsPaneOpen;

    /// <summary>What is selected on the page on screen: the thread in the boards, the one file or folder in the files.</summary>
    internal SharedItem? Selection() => server?.Section switch
    {
        Section.Boards when server.Boards.SelectedThread is { } thread => SharedItem.Of(thread),
        Section.Files when server.Files.Shown is { } file => SharedItem.Of(file),
        _ => null,
    };

    internal void ChatAboutSelection()
    {
        if (server is { IsOnline: true } here && Selection() is { } item) ChatAboutAsked?.Invoke(here, item);
    }

    // What the menus ask for, of the server shown.

    internal MessagesView? MessagesShown => Messages;
    internal BoardsView? BoardsShown => Boards;
    internal FilesView? FilesShown => Files;
    internal void AskPassword() { if (server is { CanChangePassword: true }) PasswordAsked?.Invoke(server); }
    internal void AskPublicChat() { if (server is { CanCreatePublic: true }) PublicChatAsked?.Invoke(server); }
    internal void AskGuest() { if (server?.SelectedChat is { CanInvite: true } chat) GuestAsked?.Invoke(chat); }
    internal void AskNewMessage() { if (server?.Messages is { CanStart: true } messages) NewMessageAsked?.Invoke(messages); }
    internal void AskRemoveTalk() { if (server?.Messages is { Selected: { } talk } messages) RemoveTalkAsked?.Invoke(messages, talk); }
    internal void AskNewThread() { if (server?.Boards is { CanStart: true } boards) NewThreadAsked?.Invoke(boards); }
    internal void AskBoard(BoardModel? board, string act) { if (server is not null) BoardAsked?.Invoke(server.Boards, board, act); }
    internal void AskMove(ThreadModel thread) { if (server is not null) MoveThreadAsked?.Invoke(server.Boards, thread); }
    internal void AskDelete(ThreadModel thread) { if (server is not null) DeleteThreadAsked?.Invoke(server.Boards, thread); }
    internal void AskEdit(PostModel post) => EditPostAsked?.Invoke(post);
    internal void AskFolder() { if (server?.Files is { CanCreate: true } files) FolderAsked?.Invoke(files, files.Path); }
    internal void AskRename(FileModel file) { if (server is not null) FileNameAsked?.Invoke(server.Files, file); }
    internal void AskDelete(IReadOnlyList<FileModel> chosen) { if (server is not null) DeleteFilesAsked?.Invoke(server.Files, chosen); }
    internal void AskCard(FileModel file) { if (server is not null) FileCardAsked?.Invoke(server.Files, file); }
    internal void AskPreview(FileModel file) { if (server is not null) FilePreviewAsked?.Invoke(server.Files, file); }

    private void KeepClicked(object sender, RoutedEventArgs e) => server?.KeepAsFavourite();
    private void ForgetClicked(object sender, RoutedEventArgs e) { if (server is not null) ForgetAsked?.Invoke(server); }
    private void PasswordClicked(object sender, RoutedEventArgs e) { if (server is not null) PasswordAsked?.Invoke(server); }
    private void LookClicked(object sender, RoutedEventArgs e) { if (server is not null) QuestionAsked?.Invoke(this, server); }
}

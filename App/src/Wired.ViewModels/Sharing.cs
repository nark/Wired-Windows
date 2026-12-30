using System.Collections.ObjectModel;
using System.Globalization;
using Wired.Bridge;

namespace Wired.ViewModels;

public enum CardState { Loading, Thread, File, NotAllowed, Gone, Hidden }

/// <summary>
/// A thread, a post, a file or a folder talked about in a chat or a private message. What it shows is asked of the server with
/// the reader's own rights: someone who may not read the board or the folder only learns that it is not for them.
/// </summary>
public sealed class SharedCard : Observable
{
    private readonly ServerModel server;
    private bool isAsking;
    private ulong size;
    /// <summary>The linked server the file is of.</summary>
    private string? origin;

    internal SharedCard(ServerModel server, string? title, SharedLink link, bool isPreview)
    {
        (this.server, Title, Link, IsPreview) = (server, title, link, isPreview);
        Heading = title ?? FallbackName;
    }

    /// <summary>The title said with the link, shown until the server answers.</summary>
    public string? Title { get; }
    /// <summary>Without its server.</summary>
    public SharedLink Link { get; }
    /// <summary>In the Chat window, before it is sent: nothing to open yet.</summary>
    public bool IsPreview { get; }
    public CardState State { get; private set; }
    public bool IsFile => Link.Path is not null;
    public bool IsFolder { get; private set; }
    public bool IsLoading => State == CardState.Loading;
    public bool IsUnavailable => State is CardState.NotAllowed or CardState.Gone or CardState.Hidden;

    /// <summary>"Board › Subject".</summary>
    public string Trail { get; private set; } = "";
    public bool HasTrail => Trail.Length > 0;
    public string Heading { get; private set; }
    public string Detail { get; private set; } = "";
    public bool HasDetail => Detail.Length > 0;
    public string Replies { get; private set; } = "";
    public string Glyph { get; private set; } = "\uE8BD";
    public bool ShowsThreadFoot => !IsPreview && State == CardState.Thread;
    public bool ShowsFileFoot => !IsPreview && State == CardState.File;
    public bool CanDownload => ShowsFileFoot && !IsFolder && server.IsOnline && server.May("wired.account.transfer.download_files");
    public bool CanOpen => !IsPreview && !IsUnavailable;
    public string OpenText => server.Texts[IsFile ? "Card_ShowInFiles" : Link.Post is null ? "Card_OpenThread" : "Card_OpenPost"];
    public string DownloadText => server.Texts["FileMenu_Download"];
    public string CopyText => server.Texts["Chat_CopyLink"];
    /// <summary>The name of the file, to know whether it was downloaded already.</summary>
    public string Name => Link.Path is { } path ? SharedLink.NameOf(path) : "";
    /// <summary>With the server in it, to be pasted outside Wired.</summary>
    public string LinkText => server.LinkTo(Link);
    public string Spoken => string.Join(", ", new[] { Trail, Heading, Detail, Replies }.Where(part => part.Length > 0));
    public override string ToString() => Spoken;

    private string FallbackName => Link.Path is { } path ? SharedLink.NameOf(path) : server.Texts["Card_Thread"];

    /// <summary>Shows what it points to: the post in the boards, the file in the files.</summary>
    public void Open() { if (CanOpen) server.Show(Link); }

    public void Download(string folder)
    {
        if (CanDownload && Link.Path is { } path) server.Transfers.Download(path.TrimEnd('/'), folder, size, isFolder: false, origin);
    }

    // What the server says

    /// <summary>Asks again what is not known yet. Nothing when it is known, or being asked.</summary>
    internal void Load()
    {
        if (isAsking || State != CardState.Loading || !server.IsOnline) return;
        if (Link.Path is { } path) LoadFile(path); else LoadThread();
    }

    private void LoadFile(string path)
    {
        isAsking = true;
        server.Sharing.Info(path, (entry, code) =>
        {
            isAsking = false;
            if (entry is null) { Failed(code); return; }
            var file = new FileModel(server, entry);
            (IsFolder, size, origin, Glyph) = (file.IsFolder, entry.Size, entry.Origin, file.Glyph);
            Heading = entry.Name.Length > 0 ? entry.Name : FallbackName;
            Detail = $"{file.SizeText} · {Paths.Parent(entry.Path)}";
            Become(CardState.File);
        });
    }

    private void LoadThread()
    {
        var boards = server.Boards;
        // A board the user may not read is not in their list.
        if (!boards.BoardShelf.IsLoaded)
        {
            if (!server.May("wired.account.board.read_boards")) Become(CardState.NotAllowed); else boards.Begin();
            return;
        }
        var thread = Link.Thread!;
        if (boards.Summary(thread) is not { } summary)
        {
            if (Link.Board is not { } board) { if (boards.KnowsAllThreads) Become(CardState.Gone); return; }
            if (!boards.IsBoard(board)) { Become(CardState.NotAllowed); return; }
            if (boards.KnowsThreadsOf(board)) { Become(CardState.Gone); return; }
            if (boards.IsReadingAll) return;
            isAsking = true;
            boards.AskThreads(board, code =>
            {
                isAsking = false;
                if (code is null) { if (boards.Summary(thread) is null) Become(CardState.Gone); else Load(); }
                else Failed(code);
            });
            return;
        }
        about = (summary.Nick, summary.Author);
        if (IsHidden) { Become(CardState.Hidden); return; }
        isAsking = true;
        server.Sharing.Posts(summary.Id, (posts, code) =>
        {
            isAsking = false;
            if (posts is null) { Failed(code); return; }
            var post = Link.Post is { } id ? posts.FirstOrDefault(one => one.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) : null;
            if (Link.Post is not null && post is null) { Become(CardState.Gone); return; }
            var shown = post ?? (posts.Count > 0 ? posts[0] : null);
            // The first post is the thread: its author and its time are those of the thread.
            var isBody = shown is null || shown.Id.Length == 0;
            by = isBody ? null : (shown!.Nick, shown.Author);
            if (IsHidden) { Become(CardState.Hidden); return; }
            var author = isBody || shown!.Nick.Length == 0 ? ThreadModel.Signed(summary.Nick, summary.Author) : ThreadModel.Signed(shown.Nick, shown.Author);
            var time = DateTimeOffset.FromUnixTimeMilliseconds(isBody ? summary.Time : shown!.Time).ToLocalTime();
            var subject = summary.Subject.Length > 0 ? summary.Subject : server.Texts["Board_NoSubject"];
            Trail = $"{boards.TrailOf(summary.Board)} › {subject}";
            Heading = server.Texts.Format(post is null ? "Card_ThreadBy" : "Card_PostBy", author, time.ToString("g", CultureInfo.CurrentCulture));
            Detail = shown is null ? "" : SharedLink.Excerpt(shown.Text);
            Replies = summary.Replies == 1 ? server.Texts["Board_OneReply"] : server.Texts.Format("Board_Replies", summary.Replies);
            Become(CardState.Thread);
        });
    }

    /// <summary>Who began the thread, and who wrote the post.</summary>
    private (string Nick, string? Origin)? about, by;
    private bool IsHidden => about is { } first && server.Hides(first.Nick, first.Origin) || by is { } writer && server.Hides(writer.Nick, writer.Origin);

    /// <summary>What someone hidden wrote does not come back by a card; shown again, it does.</summary>
    internal void HidingChanged()
    {
        if (State is not (CardState.Thread or CardState.Hidden) || State == CardState.Hidden == IsHidden) return;
        if (IsHidden) { Become(CardState.Hidden); return; }
        (Trail, Detail, Replies, Heading, Glyph) = ("", "", "", Title ?? FallbackName, "\uE8BD");
        Become(CardState.Loading);
        Load();
    }

    /// <summary>By the name of the error the server gave: refused, or no longer there. The rest is asked again later.</summary>
    private void Failed(string? code)
    {
        if (code is null or "not_connected" or "busy" or "suspended") return;
        Become(code == "permission_denied" ? CardState.NotAllowed : CardState.Gone);
    }

    private void Become(CardState now)
    {
        State = now;
        switch (now)
        {
            case CardState.NotAllowed:
                (Trail, Heading, Detail, Replies, Glyph) = ("", server.Texts["Card_NotAvailable"], server.Texts[IsFile ? "Card_NotAllowedFile" : "Card_NotAllowedBoard"], "", "\uE72E");
                break;
            case CardState.Hidden:
                (Trail, Heading, Detail, Replies, Glyph) = ("", server.Texts["Hiding_Card"], "", "", "\uED1A");
                break;
            case CardState.Gone:
                (Trail, Heading, Detail, Replies, Glyph) = ("", server.Texts[IsFile ? "Card_FileGone" : "Card_PostGone"], Title ?? "", "", "\uE74D");
                break;
        }
        Changed(string.Empty);
    }
}

/// <summary>Where the Chat window sends what is talked about.</summary>
public enum ChatAboutKind { PublicChat, PrivateChat, NewPrivateChat, PrivateMessage }

public sealed record ChatAboutPlace(ChatAboutKind Kind, uint Chat, string Label)
{
    public override string ToString() => Label;
}

/// <summary>The Chat window: where to talk about a thread, a post, a file or a folder, with a few words.</summary>
public sealed partial class ChatAbout : Observable
{
    private readonly ServerModel server;
    private ChatAboutPlace? place;
    private PersonModel? recipient;
    private string comment = "";
    private bool isSending;

    /// <param name="chat">The chat it was asked from: chosen to begin with.</param>
    public ChatAbout(ServerModel server, SharedItem item, uint? chat = null)
    {
        (this.server, Item) = (server, item);
        var texts = server.Texts;
        var publicChats = server.Chats.Where(one => !one.IsPrivate && !one.IsGone && (one.IsJoined && (one.CanWrite || !one.IsFromElsewhere) || one.Id == 1)).OrderBy(one => one.Id == 1 ? 0 : one.IsFromElsewhere ? 2 : 1).ThenBy(one => one.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var privateChats = server.Chats.Where(one => one.IsPrivate && one.IsJoined && !one.IsGone).ToList();
        Places = [.. publicChats.Select(one => new ChatAboutPlace(ChatAboutKind.PublicChat, one.Id, one.Id == 1 && publicChats.Count == 1 ? texts["Chat_PublicChat"] : one.Title)),
                  .. privateChats.Select(one => new ChatAboutPlace(ChatAboutKind.PrivateChat, one.Id, one.Name)),
                  new(ChatAboutKind.NewPrivateChat, 0, texts["Chat_NewPrivate"]), new(ChatAboutKind.PrivateMessage, 0, texts["Chat_PrivateMessage"])];
        Others = [.. (server.Chat(1)?.People ?? []).Where(person => person is { IsSelf: false, IsHidden: false, IsFromElsewhere: false }).OrderBy(person => person.Nick, StringComparer.CurrentCultureIgnoreCase)];
        // The author is the first one asked, when they are here.
        if (item.Author is { } author && Others.FirstOrDefault(person => person.Nick == author) is { } present) { Invited.Add(present); recipient = present; }
        // The chat it comes from, or else the one on screen, is the likely one.
        var wanted = chat ?? server.SelectedChat?.Id;
        place = Places.FirstOrDefault(one => one.Kind is ChatAboutKind.PublicChat or ChatAboutKind.PrivateChat && one.Chat == wanted) ?? Places[0];
        Preview = server.Sharing.Card(item.Title, item.Link, isPreview: true);
        Invited.CollectionChanged += (_, _) => { Changed(nameof(Invitable)); Changed(nameof(CanInvite)); Changed(nameof(CanSend)); };
    }

    public SharedItem Item { get; }
    public SharedCard Preview { get; }
    public string Title => server.Texts[Item.Kind switch { SharedKind.Thread => "Chat_AboutThread", SharedKind.Post => "Chat_AboutPost", SharedKind.File => "Chat_AboutFile", _ => "Chat_AboutFolder" }];
    public string Explanation => server.Texts[Item.Kind is SharedKind.File or SharedKind.Folder ? "Chat_FileNotSent" : "Chat_PostNotCopied"];

    public IReadOnlyList<ChatAboutPlace> Places { get; }
    public ChatAboutPlace? Place
    {
        get => place;
        set { if (!Set(ref place, value)) return; foreach (var name in new[] { nameof(ShowsInvited), nameof(ShowsRecipient), nameof(CanSend) }) Changed(name); }
    }
    public bool ShowsInvited => place?.Kind == ChatAboutKind.NewPrivateChat;
    public bool ShowsRecipient => place?.Kind == ChatAboutKind.PrivateMessage;

    /// <summary>The people of the public chat, but the user.</summary>
    public IReadOnlyList<PersonModel> Others { get; }
    public ObservableCollection<PersonModel> Invited { get; } = [];
    public IReadOnlyList<PersonModel> Invitable => [.. Others.Where(person => !Invited.Contains(person))];
    public bool CanInvite => Invitable.Count > 0;
    public void Invite(PersonModel person) { if (!Invited.Contains(person)) Invited.Add(person); }
    public void Uninvite(PersonModel person) => Invited.Remove(person);
    public PersonModel? Recipient { get => recipient; set { if (Set(ref recipient, value)) Changed(nameof(CanSend)); } }

    public string Comment { get => comment; set => Set(ref comment, value); }
    public string LinkText => server.LinkTo(Item.Link);

    public bool CanSend => !isSending && server.IsOnline && place?.Kind switch
    {
        ChatAboutKind.NewPrivateChat => Invited.Count > 0,
        ChatAboutKind.PrivateMessage => recipient is not null,
        null => false,
        _ => true,
    };

    /// <summary>Says the item, after what the user wrote, where they chose; then shows it there. <paramref name="then"/> gets null, or what went wrong.</summary>
    public void Send(Action<string?> then)
    {
        if (!CanSend || place is not { } where) { then(server.Reason("not_connected")); return; }
        var words = comment.Trim();
        var text = words.Length == 0 ? Item.Line : $"{words}\n{Item.Line}";
        isSending = true;
        Changed(nameof(CanSend));
        void Ended(string? problem) { isSending = false; Changed(nameof(CanSend)); then(problem); }
        switch (where.Kind)
        {
            case ChatAboutKind.PublicChat or ChatAboutKind.PrivateChat:
                if (server.Chat(where.Chat) is not { } chat) { Ended(server.Reason("chat_not_found")); return; }
                server.Ask(new ChatSayCommand(chat.Id, text), problem =>
                {
                    if (problem is null) (server.SelectedChat, server.Section) = (chat, Section.Chat);
                    Ended(problem);
                });
                break;
            case ChatAboutKind.NewPrivateChat:
                var guests = Invited.Select(person => person.Id).ToList();
                var known = server.Chats.Select(one => one.Id).ToHashSet();
                server.Ask(new ChatCreateCommand(), problem =>
                {
                    if (problem is not null) { Ended(problem); return; }
                    if (server.Chats.LastOrDefault(one => one.IsPrivate && !known.Contains(one.Id)) is not { } made) { Ended(server.Reason("chat_not_found")); return; }
                    // The server gives a message only to those in the chat at that moment: it waits in the field of the new chat
                    // until the invited have come or said no, then goes by itself.
                    made.Draft = text;
                    foreach (var guest in guests) made.Invite(guest, refused => { if (refused is not null) server.Say(refused); });
                    (server.SelectedChat, server.Section) = (made, Section.Chat);
                    SendWhenInvitedHaveAnswered(server, made, text, [.. Invited], Patience);
                    Ended(null);
                });
                break;
            case ChatAboutKind.PrivateMessage:
                var person = recipient!;
                if (server.Everyone().All(present => present.Id != person.Id)) { Ended(server.Reason("user_not_found")); return; }
                server.Messages.Start(new ConversationOpenCommand(person.Id), problem =>
                {
                    if (problem is not null) { Ended(problem); return; }
                    if ((server.Messages.All.FirstOrDefault(one => one.User == person.Id) ?? server.Messages.Selected) is not { } conversation) { Ended(server.Reason("conversation_not_found")); return; }
                    server.Ask(new ConversationSendCommand(conversation.Id, text), Ended);
                });
                break;
        }
    }
}

public sealed partial class ChatAbout
{
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Sends what waits in a new private chat once every invited person has joined or declined, or after a while to those who
    /// have come. Sent by hand meanwhile, changed, or nobody to read it: it stays in the field.
    /// </summary>
    internal static void SendWhenInvitedHaveAnswered(ServerModel server, ChatModel chat, string text, IReadOnlyList<PersonModel> invited, TimeSpan patience)
    {
        var deadline = server.Clock.GetUtcNow() + patience;
        bool IsPresent(PersonModel person) => chat.People.Any(present => present.Id == person.Id);
        void Look()
        {
            var answered = invited.All(person => IsPresent(person) || chat.HasDeclined(person.Nick));
            if (!answered && server.Clock.GetUtcNow() < deadline && server.IsOnline) { server.Thread.PostAfter(TimeSpan.FromMilliseconds(300), Look); return; }
            if (chat.Draft != text || !invited.Any(IsPresent) || !server.IsOnline) return;
            server.Ask(new ChatSayCommand(chat.Id, text), problem => { if (problem is null) { if (chat.Draft == text) chat.Draft = ""; } else server.Say(problem); });
        }
        Look();
    }
}

/// <summary>What a server is asked for the cards of what is shared: posts, information on a file, the list of a folder.</summary>
public sealed class Sharing(ServerModel server)
{
    private sealed class Asked<T>
    {
        public readonly List<T> Coming = [];
        public readonly List<Action<IReadOnlyList<T>?, string?>> Then = [];
    }

    private readonly List<WeakReference<SharedCard>> cards = [];
    private readonly Dictionary<string, Asked<Post>> posts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Asked<FileEntry>> infos = [];
    private readonly Dictionary<string, Asked<FileEntry>> lists = [];

    /// <summary>A card, which asks at once what it does not know.</summary>
    public SharedCard Card(string? title, SharedLink link, bool isPreview = false)
    {
        var card = new SharedCard(server, title, link.OnItsServer, isPreview);
        if (cards.Count > 200) cards.RemoveAll(kept => !kept.TryGetTarget(out _));
        cards.Add(new(card));
        card.Load();
        return card;
    }

    /// <summary>What was missing may be there now: the boards were read, or the server came back.</summary>
    internal void Again()
    {
        foreach (var kept in cards.ToList()) if (kept.TryGetTarget(out var card) && card.IsLoading) card.Load();
    }

    internal void HidingChanged() { foreach (var kept in cards.ToList()) if (kept.TryGetTarget(out var card)) card.HidingChanged(); }

    internal void ConnectionLost()
    {
        List<Action> waiting = [.. posts.Values.SelectMany(asked => asked.Then).Select(then => (Action)(() => then(null, "not_connected"))),
                                .. infos.Values.Concat(lists.Values).SelectMany(asked => asked.Then).Select(then => (Action)(() => then(null, "not_connected")))];
        posts.Clear();
        infos.Clear();
        lists.Clear();
        foreach (var then in waiting) then();
    }

    private static void Ask<T>(ServerModel server, Dictionary<string, Asked<T>> all, string key, BridgeCommand command, Action<IReadOnlyList<T>?, string?> then)
    {
        if (all.TryGetValue(key, out var there)) { there.Then.Add(then); return; }
        var asked = all[key] = new();
        asked.Then.Add(then);
        server.AskWithCode(command, code =>
        {
            if (!all.TryGetValue(key, out var done) || done != asked) return;
            all.Remove(key);
            foreach (var each in done.Then) each(code is null ? done.Coming : null, code);
        });
    }

    /// <summary>The posts of a thread, without opening it on screen.</summary>
    internal void Posts(string thread, Action<IReadOnlyList<Post>?, string?> then) => Ask(server, posts, thread, new ThreadOpenCommand(thread), then);

    internal void Apply(ThreadPostsEvent e)
    {
        if (!posts.TryGetValue(e.Thread, out var asked)) return;
        if (e.First) asked.Coming.Clear();
        asked.Coming.AddRange(e.Posts.Where(post => asked.Coming.All(known => known.Id != post.Id)));
    }

    /// <summary>
    /// A file or a folder. An account may list folders without the right to get information: the listing of the folder then
    /// says what it is.
    /// </summary>
    internal void Info(string path, Action<FileEntry?, string?> then)
    {
        path = path.Length > 1 ? path.TrimEnd('/') : path;
        Ask(server, infos, path, new FilesDetailsCommand(path), (found, code) =>
        {
            if (found is [.., var entry]) { then(entry, null); return; }
            if (code != "permission_denied") { then(null, code ?? "file_not_found"); return; }
            var parent = Paths.Parent(path);
            Ask(server, lists, parent, new FilesListCommand(parent), (listed, listCode) =>
            {
                if (listed is null) { then(null, listCode); return; }
                if (listed.FirstOrDefault(entry => Paths.AreSame(entry.Path, path)) is { } one) then(one, null); else then(null, code);
            });
        });
    }

    internal void Apply(FilesInfoEvent e)
    {
        if (infos.FirstOrDefault(asked => Paths.AreSame(asked.Key, e.Entry.Path)).Value is { } asked) asked.Coming.Add(e.Entry);
    }

    internal void Apply(FilesEvent e)
    {
        if (lists.FirstOrDefault(asked => Paths.AreSame(asked.Key, e.Path)).Value is not { } asked) return;
        if (e.First) asked.Coming.Clear();
        asked.Coming.AddRange(e.Entries);
    }
}

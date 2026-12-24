using Wired.Bridge;

namespace Wired.ViewModels.Demo;

/// <summary>
/// A stand-in for the library: a few invented servers and people, no network at all. It shows the
/// interface without WiredBridge.dll (--demo), and gives the tests a server that answers.
/// </summary>
public sealed class DemoBridge(TimeProvider? clock = null) : IWiredBridge
{
    private sealed class Session(ulong id, SessionConfiguration configuration)
    {
        public ulong Id { get; } = id;
        public SessionConfiguration Configuration { get; } = configuration;
        public string Nick { get; set; } = configuration.Nick.Length > 0 ? configuration.Nick : "Wired";
        public string Status { get; set; } = configuration.Status;
        public Dictionary<string, (string Nick, string? Login, uint? User)> Conversations { get; } = [];
        public Dictionary<string, List<ThreadSummary>> Threads { get; } = [];
        public Dictionary<string, List<Post>> Posts { get; } = [];
        public int Answered { get; set; }
        public Dictionary<string, List<FileEntry>> Folders { get; } = [];
        public HashSet<ulong> Cancelled { get; } = [];
        /// <summary>By message or by post: who answered with what. One each, as on a real server.</summary>
        public Dictionary<string, Dictionary<string, string>> Reactions { get; } = [];
        public List<Chat> Chats { get; } = [new(1, "Salon", true, false, false), new(2, "Atelier", false, false, false)];
        public uint LastChat { get; set; } = 2;
        public Dictionary<string, string> Comments { get; } = [];
        public Dictionary<string, uint> Labels { get; } = [];
        public Dictionary<string, Rights> Rights { get; } = [];
        public List<Board> Boards { get; } = [new("Annonces", true, false), new("Jardin", true, true), new("Jardin/Semis", true, true)];
        public List<Ban> Bans { get; } = [new("203.0.113.9", DateTimeOffset.UtcNow.AddDays(2).ToUnixTimeMilliseconds()), new("198.51.100.*", null)];
        public List<Account> Accounts { get; } =
        [
            new("admin", false, "Administrateur", "", "", [], 1, 0, 0, 0, "", 0, 0, 0, 0, Privileges, Privileges), new("camille", false, "Camille", "Tient le jardin", "jardiniers", [], 3, 0, 0, DateTimeOffset.UtcNow.AddHours(-2).ToUnixTimeMilliseconds(), "admin", 12, 40, 81_000_000, 912_000_000, [.. Privileges.Take(12)], Privileges),
            new("guest", false, "Invité", "", "", [], 0, 0, 0, 0, "admin", 0, 0, 0, 0, [.. Privileges.Take(6)], Privileges), new("jardiniers", true, "", "Ceux qui viennent le samedi", "", [], 3, 0, 0, 0, "admin", 0, 0, 0, 0, [.. Privileges.Take(9)], Privileges),
        ];
        public SettingsEvent Settings { get; set; } = new("Jardin partagé", "Un serveur inventé.", 10, 5, 0, 2_000_000, true, ["wired://tracker.example/Jardins"], false, []);
        public Person Self => new(1, Nick, Status, false, 0);
    }

    private static readonly Person[] Troupe =
    [
        new(2, "Camille", "Au jardin", false, 0), new(3, "Oskar", "", false, 0), new(4, "Mirabelle", "Back at four", true, 0),
        new(5, "Théo", "", false, 1), new(6, "佐藤", "お茶", true, 0),
    ];

    private static readonly string[] Privileges =
    [
        "wired.account.user.get_info", "wired.account.user.get_users", "wired.account.chat.set_topic", "wired.account.message.send_messages", "wired.account.message.send_offline_messages",
        "wired.account.attachment.upload", "wired.account.transfer.download_files", "wired.account.transfer.upload_files", "wired.account.transfer.upload_anywhere",
        "wired.account.file.create_directories", "wired.account.file.delete_files", "wired.account.file.move_files", "wired.account.file.create_links", "wired.account.file.get_info",
        "wired.account.board.read_boards", "wired.account.board.add_threads", "wired.account.board.add_posts", "wired.account.board.add_reactions",
        "wired.account.board.edit_own_threads_and_posts", "wired.account.board.delete_own_threads_and_posts", "wired.account.chat.add_reactions", "wired.account.chat.create_chats",
        "wired.account.chat.create_public_chats", "wired.account.chat.delete_public_chats", "wired.account.chat.kick_users", "wired.account.user.disconnect_users", "wired.account.user.ban_users",
        "wired.account.account.change_password", "wired.account.file.search_files", "wired.account.board.search_boards",
        "wired.account.file.set_comment", "wired.account.file.set_label", "wired.account.file.set_type", "wired.account.file.set_permissions", "wired.account.message.broadcast",
        "wired.account.board.add_boards", "wired.account.board.rename_boards", "wired.account.board.move_boards", "wired.account.board.delete_boards", "wired.account.board.get_board_info",
        "wired.account.board.set_board_info", "wired.account.board.move_threads", "wired.account.account.list_accounts", "wired.account.account.read_accounts", "wired.account.account.create_users",
        "wired.account.account.create_groups", "wired.account.account.edit_users", "wired.account.account.edit_groups", "wired.account.account.delete_users", "wired.account.account.delete_groups",
        "wired.account.banlist.get_bans", "wired.account.banlist.add_bans", "wired.account.banlist.delete_bans", "wired.account.log.view_log", "wired.account.events.view_events",
        "wired.account.settings.get_settings", "wired.account.settings.set_settings",
    ];

    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private readonly Lock gate = new();
    private readonly Dictionary<ulong, Session> sessions = [];
    private readonly List<(ulong, BridgeCommand)> sent = [];
    private ulong last;

    public event Action<BridgeEvent>? Received;
    public IReadOnlyList<(ulong Session, BridgeCommand Command)> Sent => sent;
    /// <summary>What a tracker knows, instead of the invented servers.</summary>
    public TrackerServersEvent? Tracked { get; set; }
    private readonly List<SessionConfiguration> opened = [];
    public IReadOnlyList<SessionConfiguration> Opened => opened;
    /// <summary>When false, only what a test tells is told.</summary>
    public bool Answers { get; init; } = true;
    /// <summary>How the invented people take their time. Without it, they answer nothing by themselves.</summary>
    public Action<TimeSpan, Action>? Later { get; init; }

    private long Now => clock.GetUtcNow().ToUnixTimeMilliseconds();
    private long Ago(double hours) => Now - (long)(hours * 3_600_000);

    public void Tell(ulong session, BridgeEvent told) => Received?.Invoke(told with { Session = session });

    public ulong OpenSession(SessionConfiguration configuration, ReadOnlySpan<byte> password)
    {
        Session opened;
        lock (gate) { opened = new(++last, configuration); sessions[opened.Id] = opened; this.opened.Add(configuration); }
        if (Answers) Welcome(opened);
        return opened.Id;
    }

    private static string Fingerprint(string group) => string.Concat(Enumerable.Repeat(group, 16));

    private void Welcome(Session session)
    {
        var (id, address) = (session.Id, $"{session.Configuration.Host}:{session.Configuration.Port}");
        Tell(id, new ConnectionEvent("connecting", address, 0, 0));
        if (session.Configuration.Host.StartsWith("away", StringComparison.Ordinal))
        {
            Tell(id, new ConnectionEvent("waiting", address, 1, 8, "refused_by_host"));
            return;
        }
        if (session.Configuration.Host.StartsWith("changed", StringComparison.Ordinal))
        {
            Tell(id, new ConnectionEvent("asking", address, 0, 0, "identity_changed"));
            Tell(id, new TrustQuestionEvent("demo", address, true, "identity_changed", Fingerprint("3f9a"), Fingerprint("b07c"), Fingerprint("11d2"), Fingerprint("e8e4")));
            return;
        }
        Online(session);
    }

    private void Online(Session session)
    {
        var (id, address) = (session.Id, $"{session.Configuration.Host}:{session.Configuration.Port}");
        Tell(id, new TrustRecordedEvent(address, Fingerprint("b07c"), Fingerprint("e8e4"), true));
        Tell(id, new ConnectionEvent("online", address, 0, 0));
        Tell(id, new ServerEvent(session.Configuration.Host.StartsWith("garden", StringComparison.Ordinal) ? "Jardin partagé" : session.Configuration.Host, "A demonstration, with nobody behind it.",
                                 "Demo 1.0", "None", 1_204, 48_318_382_080, Ago(200), "ChaCha20-Poly1305", true, 1, false, null, session.Configuration.Host.StartsWith("radio", StringComparison.Ordinal) ? "3.2" : "3.4", "3.4", false, Fingerprint("b07c"), Fingerprint("e8e4")));
        Tell(id, new PrivilegesEvent(Privileges));
        TellChats(session);
        Tell(id, new ChatPeopleEvent(1, [session.Self, .. Troupe]));
        Tell(id, new ChatTopicChangedEvent(1, "Camille", "Rencontre samedi, 14 h — apportez vos graines", Now));
        // Two days of a chat: grouping, an action, a link, marks, an emoji alone, one's own messages.
        Say(id, 0, "Bonjour tout le monde !", hours: 26);
        Say(id, 0, "Qui vient au jardin partagé **samedi** ?", hours: 25.99);
        Say(id, 1, "Me. I bring the seeds, and the long list of what we forgot last time: string, labels, gloves, water, bread.", hours: 25.9);
        Tell(id, new ChatMessageEvent(1, false, session.Self, "J’y serai, avec du pain", true, Ago(25.8), []));
        Say(id, 3, "Le plan est là : https://example.org/jardin/plan (la partie *nord* est à refaire)", hours: 2);
        Tell(id, new ChatMessageEvent(1, false, Troupe[3], "", false, Ago(1.9), [Picture("cabane.png", 1), new("22222222-2222-2222-2222-222222222222", "Liste des semis.pdf", "application/pdf", 184_320, "", false)]));
        Say(id, 2, "arrose les tomates", hours: 1.5, isAction: true);
        Say(id, 4, "お茶を持っていきます", hours: 1);
        session.Reactions["1-お茶を持っていきます"] = new() { ["Camille"] = "🍵", ["Oskar"] = "🍵", ["Théo"] = "❤️" };
        Tell(id, new ChatReactionsEvent(1, "1-お茶を持っていきます", ReactionsOf(session, "1-お茶を持っていきます")));
        Say(id, 4, "🍵", hours: 0.99);
        Tell(id, new ChatMessageEvent(1, false, session.Self, "Parfait.", true, Ago(0.5), []));
        Tell(id, new ChatMessageEvent(1, false, session.Self, "Je note pour la prochaine fois : `ficelle`, étiquettes, et de quoi réparer la porte de la cabane, qui ne ferme plus depuis l’orage.", true, Ago(0.49), []));
        Say(id, 1, "👍", hours: 0.4);
        if (session.Configuration.Host.StartsWith("garden", StringComparison.Ordinal))
        {
            // For someone who put the window away: what a notification looks like.
            After(session, 20, () => { Open(session, "Camille", "demo2", 2); Whisper(session, "Camille", "Tu passes au jardin ce soir ?"); });
            After(session, 22, () => Whisper(session, "Camille", "J’ai retrouvé la clé 🙂"));
            After(session, 32, () => Tell(id, new ChatInvitationEvent(40, 5, "Théo")));
            After(session, 45, () => Say(id, 1, $"{session.Nick}, tu gardes les graines jusqu’à samedi ?"));
        }
        Tell(id, new AbsentEvent([new("lou", "Lou"), new("ines", "Inès")]));
    }

    private void TellChats(Session session) => Tell(session.Id, new ChatsEvent([.. session.Chats]));

    private void SetChat(Session session, uint id, Func<Chat, Chat> change)
    {
        var index = session.Chats.FindIndex(chat => chat.Id == id);
        if (index >= 0) session.Chats[index] = change(session.Chats[index]);
        TellChats(session);
    }

    // Reactions

    private static IReadOnlyList<Reaction> ReactionsOf(Session session, string target) =>
        [.. session.Reactions.GetValueOrDefault(target, []).GroupBy(entry => entry.Value).Select(group => new Reaction(group.Key, (uint)group.Count(), group.Any(entry => entry.Key == session.Nick), [.. group.Select(entry => entry.Key)]))];

    private static void React(Session session, string target, string emoji, bool? isAdded = null)
    {
        if (!session.Reactions.TryGetValue(target, out var known)) session.Reactions[target] = known = [];
        if (isAdded ?? known.GetValueOrDefault(session.Nick) != emoji) known[session.Nick] = emoji; else known.Remove(session.Nick);
    }

    private void Say(ulong session, int person, string text, double hours = 0, bool isAction = false, uint chat = 1) =>
        Tell(session, new ChatMessageEvent(chat, isAction, Troupe[person], text, false, Ago(hours), [], $"{chat}-{text}"));

    public void CloseSession(ulong session) { lock (gate) sessions.Remove(session); }

    public ulong Send(ulong session, BridgeCommand command)
    {
        ulong request;
        Session? known;
        lock (gate)
        {
            if (!sessions.TryGetValue(session, out known)) return 0;
            request = ++last;
            sent.Add((session, command));
        }
        if (Answers)
        {
            var problem = Answer(known, command);
            Tell(session, problem is null ? new RequestDoneEvent(request) : new RequestFailedEvent(request, problem, ""));
        }
        return request;
    }

    /// <summary>Later, unless the session was closed meanwhile.</summary>
    private void After(Session session, double seconds, Action action) => Later?.Invoke(TimeSpan.FromSeconds(seconds), () =>
    {
        bool isOpen;
        lock (gate) isOpen = sessions.ContainsKey(session.Id);
        if (isOpen) action();
    });

    private static readonly string[] Replies = ["Bonne idée !", "Je m’en occupe ce soir.", "Tu peux compter sur moi 🙂", "On en reparle samedi ?", "Oh, *merci* !"];

    private string? Answer(Session session, BridgeCommand command)
    {
        var id = session.Id;
        switch (command)
        {
            case ChatSayCommand c:
                var mine = $"own-{++session.Answered}";
                Tell(id, new ChatMessageEvent(c.Chat, false, session.Self, c.Text, true, Now, SentWith(c.Files), session.Chats.Exists(chat => chat.Id == c.Chat && chat.PrivateChat == true) ? null : mine));
                // Someone likes it.
                After(session, 2, () =>
                {
                    session.Reactions[mine] = new() { ["Camille"] = "👍" };
                    Tell(id, new ChatReactionChangedEvent(c.Chat, mine, "👍", 1, true, "Camille"));
                });
                var (who, reply) = (session.Answered % 2, Replies[session.Answered % Replies.Length]);
                After(session, 1.2, () => Tell(id, new ChatTypingChangedEvent(c.Chat, Troupe[who].Id, Troupe[who].Nick, true)));
                After(session, 3.5, () => Say(id, who, reply, chat: c.Chat));
                break;
            case ChatMeCommand c: Tell(id, new ChatMessageEvent(c.Chat, true, session.Self, c.Text, true, Now, [])); break;
            case ChatTopicCommand c: Tell(id, new ChatTopicChangedEvent(c.Chat, session.Nick, c.Text, Now)); break;
            case IdentitySetCommand c:
                (session.Nick, session.Status) = (c.Nick, c.Status);
                Tell(id, new ChatPersonEvent(1, "changed", session.Self, false));
                break;
            case ConnectionRetryCommand: Welcome(session); break;
            case TrustAnswerCommand { Accept: true }: Online(session); break;
            case TrustAnswerCommand: Tell(id, new ConnectionEvent("stopped", session.Configuration.Host, 0, 0, "identity_refused")); break;
            case ChatJoinCommand c:
                SetChat(session, c.Chat, chat => chat with { Joined = true });
                Tell(id, new ChatPeopleEvent(c.Chat, c.Chat == 2 ? [session.Self, Troupe[1], Troupe[3]] : [session.Self]));
                if (c.Chat == 2) After(session, 1, () => Say(id, 3, "On répare quoi aujourd’hui ?", chat: 2));
                break;
            case ChatLeaveCommand c:
                if (session.Chats.RemoveAll(chat => chat.Id == c.Chat && chat.PrivateChat == true) > 0) TellChats(session); else SetChat(session, c.Chat, chat => chat with { Joined = false });
                break;
            case ChatCreateCommand c:
                session.Chats.Add(new(++session.LastChat, c.Name ?? "", c.Name is null, false, false, null, c.Name is null ? true : null));
                TellChats(session);
                if (c.Name is null) Tell(id, new ChatPeopleEvent(session.LastChat, [session.Self]));
                break;
            case ChatDeleteCommand c: session.Chats.RemoveAll(chat => chat.Id == c.Chat); TellChats(session); break;
            case ChatInviteCommand c when Troupe.FirstOrDefault(person => person.Id == c.User) is { } guest:
                After(session, 1.5, () => Tell(id, new ChatPersonEvent(c.Chat, "joined", guest, false)));
                After(session, 3, () => Say(id, Array.IndexOf(Troupe, guest), "Me voilà. De quoi s’agit-il ?", chat: c.Chat));
                break;
            case ChatAnswerCommand { Accept: true } c:
                session.Chats.Add(new(c.Chat, "", true, false, false, null, true));
                session.LastChat = Math.Max(session.LastChat, c.Chat);
                TellChats(session);
                Tell(id, new ChatPeopleEvent(c.Chat, [session.Self, .. Troupe.Where(person => person.Id == c.User)]));
                After(session, 1.5, () => Say(id, 3, "On prépare une surprise pour Mirabelle, tu en es ?", chat: c.Chat));
                break;
            case ChatReactionsCommand c: Tell(id, new ChatReactionsEvent(c.Chat, c.Message, ReactionsOf(session, c.Message))); break;
            case ChatReactCommand c:
                React(session, c.Message, c.Emoji, c.Add);
                Tell(id, new ChatReactionsEvent(c.Chat, c.Message, ReactionsOf(session, c.Message)));
                break;
            case ThreadReactCommand c:
                React(session, $"{c.Thread}/{c.Post}", c.Emoji);
                Tell(id, new ThreadReactionsEvent(c.Thread, ReactionsOf(session, $"{c.Thread}/{c.Post}"), c.Post));
                break;
            case ThreadReactionsCommand c: Tell(id, new ThreadReactionsEvent(c.Thread, ReactionsOf(session, $"{c.Thread}/{c.Post}"), c.Post)); break;
            case ThreadEditCommand c when session.Posts.TryGetValue(c.Thread, out var posts):
                posts[posts.FindIndex(post => post.Id == (c.Post ?? ""))] = posts.Find(post => post.Id == (c.Post ?? ""))! with { Text = c.Text, EditTime = Now };
                if (c.Post is null) foreach (var threads in session.Threads.Values) if (threads.FindIndex(thread => thread.Id == c.Thread) is >= 0 and var edited) { threads[edited] = threads[edited] with { Subject = c.Subject }; Tell(id, new ThreadChangedEvent("changed", c.Thread, threads[edited].Board, c.Subject)); }
                break;
            case ThreadDeleteCommand { Post: { } removed } c when session.Posts.TryGetValue(c.Thread, out var posts): posts.RemoveAll(post => post.Id == removed); break;
            case ThreadDeleteCommand c:
                foreach (var threads in session.Threads.Values) threads.RemoveAll(thread => thread.Id == c.Thread);
                Tell(id, new ThreadChangedEvent("deleted", c.Thread));
                break;
            case PersonKickCommand c: Remove(session, c.User, "kicked", c.Reason); break;
            case PersonDisconnectCommand c: Remove(session, c.User, "disconnected", c.Reason); break;
            case PersonBanCommand c: Remove(session, c.User, "banned", c.Reason); break;
            case PersonInfoCommand c when Troupe.FirstOrDefault(person => person.Id == c.User) is { } person:
                Tell(id, new PersonDetailsEvent(person.Id, person.Nick, person.Status, person.Nick == "Oskar" ? "guest" : "demo", "192.0.2.17", "", "Wired Client 3.0", "macOS 26.7 (arm64)", "ChaCha20-Poly1305", Ago(3), Ago(0.2)));
                break;
            case ConversationOpenCommand c when Troupe.FirstOrDefault(person => person.Id == c.User) is { } person: Open(session, person.Nick, $"demo{person.Id}", person.Id); break;
            case ConversationOpenAccountCommand c: Open(session, c.Nick, c.Login, null); break;
            case ConversationRestoreCommand c:
                session.Conversations[c.Id] = (c.Nick, c.Login, Troupe.FirstOrDefault(person => person.Nick == c.Nick)?.Id);
                TellConversation(session, c.Id);
                break;
            case ConversationFindCommand c: TellConversation(session, c.Conversation); break;
            case ConversationSendCommand c: return Converse(session, c);
            case AttachmentShowCommand c: Tell(id, new AttachmentShownEvent(c.Attachment, own.GetValueOrDefault(c.Attachment) ?? Drawing(c.Whole ? 960 : 320, c.Attachment.GetHashCode(StringComparison.Ordinal)))); break;
            case AttachmentSaveCommand c: Tell(id, new AttachmentSavedEvent(c.Attachment, Path.Combine(c.Folder, c.Name))); break;
            case FilesSearchCommand c:
                Tell(id, new FilesFoundEvent(c.Text, [.. Folders(session).Values.SelectMany(files => files).Where(file => file.Name.Contains(c.Text, StringComparison.CurrentCultureIgnoreCase))], true, true, false));
                break;
            case FilesPreviewCommand c: Tell(id, new FilesPreviewedEvent(c.Path, c.Path.EndsWith(".txt", StringComparison.Ordinal) ? System.Text.Encoding.UTF8.GetBytes("Bienvenue au jardin partagé.\n\nLes photos vont dans « Photos », le reste dans « À trier ».\nMerci de ne rien laisser au soleil.") : Drawing(800, c.Path.Length * 31))); break;
            case BoardsSearchCommand c:
                Tell(id, new BoardsFoundEvent(c.Text, [.. session.Threads.Values.SelectMany(threads => threads).SelectMany(thread => session.Posts[thread.Id].Where(post => post.Text.Contains(c.Text, StringComparison.CurrentCultureIgnoreCase) || post.Id.Length == 0 && thread.Subject.Contains(c.Text, StringComparison.CurrentCultureIgnoreCase))
                    .Select(post => new BoardHit(thread.Board, thread.Id, thread.Subject, post.Id.Length == 0 ? thread.Nick : post.Nick, post.Id.Length == 0 ? thread.Time : post.Time, post.Text.Length > 120 ? post.Text[..120] + "…" : post.Text, post.Id.Length == 0 ? null : post.Id)))]));
                break;
            case FilesListCommand c: return List(session, c.Path);
            case FilesDetailsCommand c when Find(session, c.Path) is { } file:
                Tell(id, new FilesInfoEvent(file, session.Comments.GetValueOrDefault(c.Path, "Rangé par Camille."), "admin", "", Ago(900), session.Labels.GetValueOrDefault(c.Path), file.Kind == "dropbox" ? session.Rights.GetValueOrDefault(c.Path) ?? BoardsModel.UsualRights("camille") : null));
                break;
            case FilesCommentCommand c: session.Comments[c.Path] = c.Text; break;
            case FilesLabelCommand c when Find(session, c.Path) is { } file:
                session.Labels[c.Path] = c.Label;
                var beside = Folders(session)[Parent(c.Path)];
                beside[beside.IndexOf(file)] = file with { Label = c.Label };
                break;
            case FilesSetRightsCommand c: session.Rights[c.Path] = c.Rights; break;
            case FilesKindCommand c when Find(session, c.Path) is { } file:
                var inside = Folders(session)[Parent(c.Path)];
                inside[inside.IndexOf(file)] = file with { Kind = c.Kind };
                break;
            case BoardCreateCommand c: session.Boards.Add(new(c.Path, true, true)); session.Rights[c.Path] = c.Rights; TellBoards(session); break;
            case BoardRenameCommand c: MoveBoard(session, c.Path, c.To); break;
            case BoardMoveCommand c: MoveBoard(session, c.Path, c.To); break;
            case BoardDeleteCommand c: session.Boards.RemoveAll(board => board.Path == c.Path || board.Path.StartsWith(c.Path + "/", StringComparison.Ordinal)); TellBoards(session); break;
            case BoardRightsCommand c: Tell(id, new BoardRightsEvent(c.Path, session.Rights.GetValueOrDefault(c.Path) ?? BoardsModel.UsualRights("admin"))); break;
            case BoardSetRightsCommand c: session.Rights[c.Path] = c.Rights; break;
            case ThreadMoveCommand c when session.Threads.Values.FirstOrDefault(threads => threads.Exists(thread => thread.Id == c.Thread)) is { } from:
                var moved = from.Find(thread => thread.Id == c.Thread)!;
                from.Remove(moved);
                if (!session.Threads.TryGetValue(c.Board, out var to)) session.Threads[c.Board] = to = [];
                to.Add(moved with { Board = c.Board });
                Tell(id, new ThreadChangedEvent("moved", c.Thread, c.Board));
                break;
            case BroadcastSendCommand c: Tell(id, new BroadcastEvent(session.Self, c.Text, Now)); break;
            case TrackerListCommand when Tracked is { } tracked: Tell(id, tracked); break;
            case TrackerListCommand:
                Tell(id, new TrackerServersEvent(["Jardins", "Musique"],
                [
                    new("Jardins", "wired://garden.example/", "Jardin partagé", "Graines, outils et rendez-vous", 6, 1_204, 48_318_382_080, false), new("Musique", "wired://radio.example/", "Night Radio", "Late sets, live", 12, 8_410, 912_000_000_000, false),
                    new("Musique", "wired://harbour.example:4900/", "Harbour Tapes", "Field recordings", 3, 640, 73_000_000_000, false),
                ]));
                break;
            case AccountsListCommand: Tell(id, new AccountsEvent([.. session.Accounts.Where(account => !account.IsGroup)], [.. session.Accounts.Where(account => account.IsGroup)])); break;
            case AccountReadCommand c when session.Accounts.Find(account => account.Name == c.Name && account.IsGroup == c.IsGroup) is { } account: Tell(id, new AccountEvent(account)); break;
            case AccountReadCommand: return "account_not_found";
            case AccountSaveCommand c:
                session.Accounts.RemoveAll(account => account.Name == (c.Former ?? c.Account.Name) && account.IsGroup == c.Account.IsGroup);
                session.Accounts.Add(c.Account with { EditedBy = session.Configuration.Login, Changed = Now });
                break;
            case AccountDeleteCommand c: session.Accounts.RemoveAll(account => account.Name == c.Name && account.IsGroup == c.IsGroup); break;
            case ActivityReadCommand:
                // Two who are there, and two files that go on their way.
                var arrived = (ulong)(Environment.TickCount64 / 4) % 90_000_000;
                Tell(id, new ActivityEvent([
                    new(session.Self, Now), .. Troupe.Select(person => new Active(person, Ago(0.3))),
                    new(new(900, "Oskar", "", false, 0), Ago(0.1), "download", "/Photos/Récolte d’août.zip", arrived, 90_000_000, 4_000_000, 0),
                    new(new(901, "Lou", "", false, 0), Ago(0.1), "upload", "/À trier/Visite du jardin.mp4", 0, 310_000_000, 0, 2)]));
                break;
            case BansListCommand: Tell(id, new BansEvent([.. session.Bans])); break;
            case BanAddCommand c: session.Bans.Add(new(c.Address, c.Until)); break;
            case BanRemoveCommand c: session.Bans.RemoveAll(ban => ban.Address == c.Address); break;
            case LogOpenCommand:
                Tell(id, new LogEvent([new(Ago(3), 1, "Server started"), new(Ago(2), 1, "Camille logged in from 192.0.2.17"), new(Ago(1), 2, "Login from 203.0.113.9 failed for 'admin': Wrong password"), new(Ago(0.2), 3, "Cannot save the search index: disk full")], true));
                After(session, 4, () => Tell(id, new LogEvent([new(Now, 1, "Oskar listed /Photos")], false)));
                break;
            case ActsFirstCommand: Tell(id, new ActsFirstEvent(Ago(24 * 40))); break;
            case ActsListCommand c:
                IReadOnlyList<ServerAct> acts = [new(Ago(0.5), "board.added_thread", "Théo", "theo", "192.0.2.21", ["La porte de la cabane", "Jardin"]), new(Ago(1), "user.login_failed", "", "admin", "203.0.113.9", []), new(Ago(1.5), "file.created_directory", "Camille", "camille", "192.0.2.17", ["/Photos"]), new(Ago(2), "user.logged_in", "Camille", "camille", "192.0.2.17", [])];
                // The servers tell those of a period from the first to the last.
                if (c.From is { } begins) acts = [new(begins + 3_600_000, "user.logged_in", "Oskar", "oskar", "192.0.2.30", []), new(begins + 90_000_000, "transfer.completed_file_upload", "Oskar", "oskar", "192.0.2.30", ["/Photos/Semis.jpg"])];
                Tell(id, new ActsEvent(acts, c.From));
                if (c.From is null) After(session, 6, () => Tell(id, new ActEvent(new(Now, "file.previewed_file", "Oskar", "oskar", "192.0.2.30", ["/Photos/Semis.jpg"]))));
                break;
            case SettingsReadCommand: Tell(id, session.Settings); break;
            case SettingsSaveCommand c:
                var before = session.Settings;
                session.Settings = new(c.Name ?? before.Name, c.Description ?? before.Description, c.Downloads ?? before.Downloads, c.Uploads ?? before.Uploads, c.DownloadSpeed ?? before.DownloadSpeed, c.UploadSpeed ?? before.UploadSpeed,
                    c.Registers ?? before.Registers, c.Trackers ?? before.Trackers, c.IsTracker ?? before.IsTracker, c.Categories ?? before.Categories, c.Banner ?? before.Banner);
                break;
            case FilesCreateFolderCommand c: return Create(session, c.Path, c.Kind ?? "folder");
            case FilesLinkCommand c:
                if (Find(session, c.Path) is not { } linked) return "file_not_found";
                if (Find(session, c.To) is not null) return "file_exists";
                Folders(session)[Parent(c.To)].Add(linked with { Path = c.To, Name = c.To.Split('/')[^1] });
                if (linked.Kind != "file") Folders(session)[c.To] = [];
                break;
            case FilesMoveCommand c: return Move(session, c.Path, c.To);
            case FilesDeleteCommand c: foreach (var files in session.Folders.Values) files.RemoveAll(file => file.Path == c.Path); break;
            case TransferDownloadCommand c: Transfer(session, c.Path.Split('/')[^1], false, c.Whole == true ? 42_000_000 : Math.Max(c.Size ?? 0, 1), Path.Combine(c.Folder, c.Path.Split('/')[^1]), c.Path, c.Whole == true ? (uint)(Folders(session).GetValueOrDefault(c.Path)?.Count ?? 0) : null); break;
            case TransferUploadCommand { Whole: true } c:
                var folder = c.Folder.TrimEnd('/') + "/" + Path.GetFileName(c.File);
                if (Find(session, folder) is null) Create(session, folder);
                Transfer(session, Path.GetFileName(c.File), true, 12_000_000, c.File, folder, 8);
                break;
            case TransferUploadCommand c: Transfer(session, Path.GetFileName(c.File), true, (ulong)(File.Exists(c.File) ? new FileInfo(c.File).Length : 40_000_000), c.File, c.Folder.TrimEnd('/') + "/" + Path.GetFileName(c.File)); break;
            case TransferCancelCommand c: session.Cancelled.Add(c.Transfer); break;
            case BoardsOpenCommand: OpenBoards(session); break;
            case ThreadsAllCommand: foreach (var (path, all) in session.Threads.ToList()) Tell(id, new ThreadsEvent(path, [.. all], true, true, false)); break;
            case BoardThreadsCommand c: Tell(id, new ThreadsEvent(c.Board, session.Threads.GetValueOrDefault(c.Board) ?? [], true, true, false)); break;
            case ThreadOpenCommand c when session.Posts.TryGetValue(c.Thread, out var posts): Tell(id, new ThreadPostsEvent(c.Thread, [.. posts], true, true, false)); break;
            case ThreadOpenCommand: return "thread_not_found";
            case ThreadCreateCommand c:
                AddThread(session, c.Board, c.Subject, session.Nick, 0, isOwn: true, c.Text);
                var made = session.Threads[c.Board][^1].Id;
                session.Posts[made][0] = session.Posts[made][0] with { Attachments = SentWith(c.Files) };
                break;
            case ThreadReplyCommand c when session.Posts.TryGetValue(c.Thread, out var posts):
                posts.Add(new(Guid.NewGuid().ToString(), session.Nick, c.Text, true, Now, SentWith(c.Files)));
                var list = session.Threads.Values.First(threads => threads.Any(thread => thread.Id == c.Thread));
                var at = list.FindIndex(thread => thread.Id == c.Thread);
                list[at] = list[at] with { Replies = list[at].Replies + 1, LastReplyTime = Now };
                Tell(id, new ThreadChangedEvent("replied", c.Thread, list[at].Board, list[at].Subject, session.Nick, list[at].Replies));
                break;
        }
        return null;
    }

    private void Remove(Session session, uint user, string how, string reason)
    {
        if (Troupe.FirstOrDefault(person => person.Id == user) is { } person) Tell(session.Id, new ChatPersonEvent(1, how, person, false, session.Nick, reason.Length > 0 ? reason : null));
        After(session, 12, () => Tell(session.Id, new ChatPersonEvent(1, "joined", Troupe.First(known => known.Id == user), false)));
    }

    // Private messages

    private void Open(Session session, string nick, string login, uint? user)
    {
        var known = session.Conversations.FirstOrDefault(entry => entry.Value.Login == login || entry.Value.Nick == nick).Key;
        var conversation = known ?? $"demo-{session.Configuration.Host}-{login}";
        session.Conversations[conversation] = (nick, login, user);
        TellConversation(session, conversation);
    }

    private void Whisper(Session session, string nick, string text)
    {
        if (session.Conversations.FirstOrDefault(entry => entry.Value.Nick == nick).Key is { } conversation)
            Tell(session.Id, new ConversationMessageEvent(conversation, Guid.NewGuid().ToString(), nick, text, false, Now, false, false, true, []));
    }

    private void TellConversation(Session session, string id)
    {
        if (session.Conversations.TryGetValue(id, out var known)) Tell(session.Id, new ConversationEvent(id, known.Nick, known.User is null ? "absent" : "connected", known.Login, known.User));
    }

    private string? Converse(Session session, ConversationSendCommand command)
    {
        if (!session.Conversations.TryGetValue(command.Conversation, out var known)) return "conversation_not_found";
        var isAway = known.User is null;
        Tell(session.Id, new ConversationMessageEvent(command.Conversation, Guid.NewGuid().ToString(), session.Nick, command.Text, true, Now, isAway, isAway, true, SentWith(command.Files)));
        if (isAway) return null;
        var reply = Replies[session.Answered++ % Replies.Length];
        After(session, 2.5, () => Tell(session.Id, new ConversationMessageEvent(command.Conversation, Guid.NewGuid().ToString(), known.Nick, reply, false, Now, false, false, true, [])));
        return null;
    }

    // Pictures and files

    private readonly Dictionary<string, byte[]> own = [];

    private static Attachment Picture(string name, int number) => new($"1111111{number}-1111-1111-1111-111111111111", name, "image/png", 402_112, "", true, 960, 600);

    private Attachment[] SentWith(IReadOnlyList<string>? files) => [.. (files ?? []).Select(path =>
    {
        var id = Guid.NewGuid().ToString();
        var isPicture = Path.GetExtension(path).ToUpperInvariant() is ".PNG" or ".JPG" or ".JPEG" or ".GIF" or ".WEBP" or ".BMP";
        var data = File.ReadAllBytes(path);
        if (isPicture) own[id] = data;
        return new Attachment(id, Path.GetFileName(path), isPicture ? "image/png" : "application/octet-stream", (ulong)data.Length, "", isPicture);
    })];

    /// <summary>A landscape made of three colours, in the simplest format there is (BMP).</summary>
    private static byte[] Drawing(int width, int seed)
    {
        var (height, row) = (width * 5 / 8, (width * 3 + 3) / 4 * 4);
        var file = new byte[54 + row * height];
        "BM"u8.CopyTo(file);
        void Number(int at, int value) => System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at), value);
        Number(2, file.Length); Number(10, 54); Number(14, 40); Number(18, width); Number(22, height); Number(26, 1 | 24 << 16);
        var sky = new Shade(0.82, 0.07, 200 + seed % 60).Rgb;
        var (far, near) = (new Shade(0.62, 0.10, 150).Rgb, new Shade(0.45, 0.11, 135).Rgb);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var (across, up) = ((double)x / width, (double)y / height);
                var color = up < 0.28 + 0.07 * Math.Sin(across * 7) ? near : up < 0.48 + 0.10 * Math.Sin(across * 4 + 1) ? far : sky;
                var at = 54 + y * row + x * 3;
                (file[at], file[at + 1], file[at + 2]) = (color.B, color.G, color.R);
            }
        }
        return file;
    }

    // Files

    private FileEntry Entry(string path, string kind, ulong size = 0, uint items = 0, double hours = 100, bool isWritable = true) => new(path, path.Split('/')[^1], kind, size, items, true, isWritable, Ago(hours));

    private Dictionary<string, List<FileEntry>> Folders(Session session)
    {
        var all = session.Folders;
        if (all.Count > 0) return all;
        all["/"] = [Entry("/Photos", "folder", items: 12), Entry("/À trier", "uploads", items: 0), Entry("/Boîte de Camille", "dropbox", items: 0, isWritable: true), Entry("/Lisez-moi.txt", "file", 1_830, hours: 900), Entry("/Plan du jardin.pdf", "file", 2_460_000, hours: 40), Entry("/Conférence.mp4", "file", 1_830_000_000, hours: 300)];
        all["/Photos"] = [.. Enumerable.Range(1, 12).Select(number => Entry($"/Photos/Jardin {number}.jpg", "file", 2_100_000 + (ulong)number * 97_000, hours: 24 * number))];
        (all["/À trier"], all["/Boîte de Camille"]) = ([], []);
        // Deep enough to see the columns go by.
        all["/"].Insert(1, Entry("/Archives", "folder", items: 2) with { Label = 3 });
        all["/Archives"] = [Entry("/Archives/2025", "folder", items: 1), Entry("/Archives/2026", "folder", items: 0)];
        all["/Archives/2025"] = [Entry("/Archives/2025/Potager", "folder", items: 2)];
        all["/Archives/2025/Potager"] = [Entry("/Archives/2025/Potager/Semis.txt", "file", 2_300, hours: 5_000), Entry("/Archives/2025/Potager/Récoltes.csv", "file", 18_000, hours: 4_000) with { Label = 4 }];
        all["/Archives/2026"] = [];
        return all;
    }

    private static string Parent(string path) => path[..Math.Max(1, path.LastIndexOf('/'))];
    private FileEntry? Find(Session session, string path) => Folders(session).GetValueOrDefault(Parent(path))?.FirstOrDefault(file => file.Path == path);

    private string? List(Session session, string path)
    {
        if (!Folders(session).TryGetValue(path, out var files)) return "file_not_found";
        Tell(session.Id, new FilesEvent(path, [.. files], true, true, false, 312_000_000_000));
        return null;
    }

    private string? Create(Session session, string path, string kind = "folder")
    {
        if (Find(session, path) is not null) return "file_exists";
        Folders(session)[path] = [];
        Folders(session)[Parent(path)].Add(Entry(path, kind, hours: 0));
        return null;
    }

    private string? Move(Session session, string from, string to)
    {
        if (Find(session, from) is not { } file) return "file_not_found";
        if (Find(session, to) is not null) return "file_exists";
        Folders(session)[Parent(from)].Remove(file);
        Folders(session)[Parent(to)].Add(file with { Path = to, Name = to.Split('/')[^1] });
        if (session.Folders.Remove(from, out var inside)) session.Folders[to] = [.. inside.Select(item => item with { Path = to + item.Path[from.Length..] })];
        return null;
    }

    /// <summary>About eight seconds whatever the size, to be seen; nothing is written on the disk.</summary>
    private void Transfer(Session session, string name, bool isUpload, ulong size, string local, string remote, uint? files = null)
    {
        ulong number;
        lock (gate) number = ++last;
        void Step(int step)
        {
            var done = size * (ulong)Math.Min(step, 20) / 20;
            var state = session.Cancelled.Contains(number) ? "cancelled" : step >= 20 ? "finished" : step == 0 ? "connecting" : "running";
            if (state == "finished" && isUpload && files is null) Folders(session).GetValueOrDefault(Parent(remote))?.Add(Entry(remote, "file", size, hours: 0));
            Tell(session.Id, new TransferEvent(number, isUpload, name, state, 0, done, size, state == "running" ? size / 8.0 : 0, local, remote, null, files, files is null ? null : files * (uint)Math.Min(step, 20) / 20, files is null ? null : 0));
            if (state is "running" or "connecting") After(session, 0.4, () => Step(step + 1));
        }
        Tell(session.Id, new TransferEvent(number, isUpload, name, "waiting", 0, 0, size, 0, local, remote, null, files));
        Step(0);
    }

    // Boards

    private void OpenBoards(Session session)
    {
        if (session.Threads.Count == 0)
        {
            (session.Threads["Jardin"], session.Threads["Jardin/Semis"], session.Threads["Annonces"]) = ([], [], []);
            AddThread(session, "Jardin", "Que planter en janvier ?", "Camille", 72, false,
                "On me demande souvent par quoi commencer. Voici ce qui marche chez nous :\n\n**Sous abri** : fèves, pois, laitues d’hiver.\n**Dehors** : l’ail, s’il ne gèle pas à cœur.\n\nLe calendrier complet : https://example.org/semis",
                ("Oskar", 70, "> Dehors : l’ail, s’il ne gèle pas à cœur.\n\nHere it always does. I start it in pots and move it in March."),
                ("Théo", 20, "Et les oignons ? J’en ai trop, *servez-vous*."));
            session.Reactions[$"{session.Threads["Jardin"][0].Id}/"] = new() { ["Mirabelle"] = "🌱", ["Oskar"] = "🌱", ["Théo"] = "👏" };
            var first = session.Posts[session.Threads["Jardin"][0].Id];
            first[2] = first[2] with { Attachments = [Picture("oignons.png", 2)] };
            AddThread(session, "Jardin", "La porte de la cabane", "Théo", 30, false, "Elle ne ferme plus depuis l’orage. Quelqu’un a une charnière ?", ("Mirabelle", 28, "J’en ai deux, je les apporte samedi."));
            AddThread(session, "Jardin/Semis", "Échange de graines", "佐藤", 200, false, "紫蘇の種があります。\nI have shiso seeds to share.");
        }
        TellBoards(session);
    }

    private void TellBoards(Session session) => Tell(session.Id, new BoardsEvent([.. session.Boards]));

    private void MoveBoard(Session session, string from, string to)
    {
        for (var index = 0; index < session.Boards.Count; index++)
        {
            var path = session.Boards[index].Path;
            if (path != from && !path.StartsWith(from + "/", StringComparison.Ordinal)) continue;
            var now = to + path[from.Length..];
            session.Boards[index] = session.Boards[index] with { Path = now };
            if (session.Threads.Remove(path, out var threads)) session.Threads[now] = [.. threads.Select(thread => thread with { Board = now })];
        }
        TellBoards(session);
    }

    private void AddThread(Session session, string board, string subject, string nick, double hours, bool isOwn, string text, params (string Nick, double Hours, string Text)[] replies)
    {
        var id = Guid.NewGuid().ToString();
        session.Posts[id] = [new("", "", text, false, 0, []), .. replies.Select(reply => new Post(Guid.NewGuid().ToString(), reply.Nick, reply.Text, false, Ago(reply.Hours), []))];
        if (!session.Threads.TryGetValue(board, out var threads)) session.Threads[board] = threads = [];
        threads.Add(new(id, board, subject, nick, isOwn, (uint)replies.Length, Ago(hours), replies.Length > 0 ? Ago(replies[^1].Hours) : null));
    }

    public void Dispose() { lock (gate) sessions.Clear(); }

    /// <summary>The servers of the demonstration.</summary>
    public static IReadOnlyList<SavedServer> Servers { get; } =
    [
        Server(1, "Jardin partagé", "garden.example", true), Server(2, "Night Radio", "radio.example", true),
        Server(3, "Atelier", "changed.example", false), Server(4, "Old Library", "away.example", true),
    ];

    private static SavedServer Server(byte number, string name, string host, bool connects) =>
        new(new Guid(number, 0, 0, [0, 0, 0, 0, 0, 0, 0, 0]), name, host, ServerDraft.DefaultPort, "guest", "Rose", "", connects, true);
}

/// <summary>Kept in memory only: a demonstration leaves nothing behind.</summary>
public sealed class DemoStore : IServerStore, ISecretStore, IHistoryStore, IPreferenceStore
{
    public Preferences Preferences { get; private set; } = new();
    public Preferences LoadPreferences() => Preferences;
    public bool SavePreferences(Preferences preferences) { Preferences = preferences; return CanSave; }
    private readonly Dictionary<string, byte[]> secrets = [];
    private readonly Dictionary<(Guid, string), StoredConversation> conversations = [];
    private readonly Dictionary<Guid, ReadMarks> marks = [];

    public IReadOnlyList<SavedServer> Servers { get; private set; } = DemoBridge.Servers;
    public bool CanSave { get; set; } = true;
    public IReadOnlyList<SavedServer> Load() => Servers;
    public void Save(IReadOnlyList<SavedServer> servers) => Servers = servers;
    /// <summary>A copy: who reads a secret wipes it.</summary>
    public byte[]? Read(string name) => secrets.GetValueOrDefault(name)?.ToArray();
    public bool Write(string name, ReadOnlySpan<byte> secret) { secrets[name] = secret.ToArray(); return CanSave; }
    public void Remove(string name) => secrets.Remove(name);

    public IReadOnlyList<StoredConversation> Conversations(Guid server) => [.. conversations.Where(entry => entry.Key.Item1 == server).Select(entry => entry.Value)];
    public bool Save(Guid server, StoredConversation conversation)
    {
        if (CanSave) conversations[(server, conversation.Id)] = conversation with { Messages = [.. conversation.Messages] };
        return CanSave;
    }
    public void Remove(Guid server, string conversation) => conversations.Remove((server, conversation));
    public ReadMarks? Marks(Guid server) => marks.GetValueOrDefault(server);
    public void SaveMarks(Guid server, ReadMarks marks) => this.marks[server] = marks;
    public void Forget(Guid server) { foreach (var key in conversations.Keys.Where(key => key.Item1 == server).ToList()) conversations.Remove(key); marks.Remove(server); }

    private readonly Dictionary<Guid, IReadOnlyList<KeptTransfer>> transfers = [];
    public IReadOnlyList<KeptTransfer> Transfers(Guid server) => transfers.GetValueOrDefault(server) ?? [];
    public void SaveTransfers(Guid server, IReadOnlyList<KeptTransfer> transfers) => this.transfers[server] = [.. transfers];

    // The public chats
    private readonly Dictionary<(Guid, string, DateOnly), IReadOnlyList<KeptLine>> chats = [];
    public IReadOnlyList<DateOnly> ChatDays(Guid server, string chat) => [.. chats.Keys.Where(key => key.Item1 == server && key.Item2 == chat).Select(key => key.Item3)];
    public IReadOnlyList<KeptLine> ChatDay(Guid server, string chat, DateOnly day) => chats.GetValueOrDefault((server, chat, day)) ?? [];
    public void SaveChatDay(Guid server, string chat, DateOnly day, IReadOnlyList<KeptLine> lines) => chats[(server, chat, day)] = [.. lines];
    public void ForgetChats() => chats.Clear();

    /// <summary>With two conversations already there, for those who come to look.</summary>
    public DemoStore WithMessages(TimeProvider? clock = null)
    {
        long Ago(double hours) => (clock ?? TimeProvider.System).GetUtcNow().ToUnixTimeMilliseconds() - (long)(hours * 3_600_000);
        var garden = DemoBridge.Servers[0].Id;
        foreach (var server in DemoBridge.Servers) SaveMarks(server.Id, new(server.Id == garden ? Ago(24) : Ago(0), []));
        Preferences = Preferences with { SmartBoards = [new("demo-unread", "Non lus", UnreadOnly: true)] };
        Save(garden, new StoredConversation("demo-garden.example-demo2", "Camille", "demo2", 1,
        [
            new("a", "Camille", "Tu as encore la clé de la cabane ?", false, Ago(50), false, true, []), new("b", "Rose", "Oui, elle est chez moi.", true, Ago(49.9), false, true, []),
            new("c", "Camille", "Super. Tu peux la laisser sous le pot *bleu* ?", false, Ago(0.3), false, true, []),
        ]));
        Save(garden, new StoredConversation("demo-garden.example-lou", "Lou", "lou", 0,
        [
            new("d", "Lou", "Je pars une semaine, tu arroses ?", false, Ago(30), false, true, []), new("e", "Rose", "Promis. Raconte-moi au retour !", true, Ago(5), true, true, []),
        ]));
        return this;
    }
}

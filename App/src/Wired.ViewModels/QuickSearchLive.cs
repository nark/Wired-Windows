using System.Globalization;
using Wired.Bridge;

namespace Wired.ViewModels;

// What the results of the application lead to.

/// <summary>A favourite, or a server one passes by.</summary>
public sealed record ServerTarget(ServerModel Server) : SearchTarget;
/// <summary>Someone connected.</summary>
public sealed record PersonTarget(ServerModel Server, PersonModel Person) : SearchTarget;
/// <summary>A chat by its name or its topic.</summary>
public sealed record ChatTarget(ServerModel Server, ChatModel Chat) : SearchTarget;
/// <summary>A line of a chat, on screen or kept on this computer. <paramref name="Raw"/> is the text as it was said.</summary>
public sealed record ChatLineTarget(ServerModel Server, uint Chat, string ChatName, string Nick, string Text, string Raw, DateTimeOffset Time, bool IsPrivate, bool IsKept) : SearchTarget;
/// <summary>A conversation by the name of the person, or one of its messages.</summary>
public sealed record MessageTarget(ServerModel Server, ConversationModel Conversation, StoredMessage? Message, string Nick, string Text) : SearchTarget;
/// <summary>A thread or a post, found by its server.</summary>
public sealed record PostTarget(ServerModel Server, BoardHit Hit) : SearchTarget;
/// <summary>A file or a folder, found by its server.</summary>
public sealed record FileTarget(ServerModel Server, FileEntry Entry) : SearchTarget
{
    public bool IsFolder => Entry.Kind is "folder" or "uploads" or "dropbox" or "sync";
}

/// <summary>
/// Search Everywhere over the application: the favourites and the connections, the people connected, the chats and what was
/// kept of them, the private messages (those of the favourites that are not connected too, which are on this computer), and
/// the boards and the files that each connected server searches when the account may.
/// </summary>
public sealed class LiveSearchProvider(AppModel app) : ISearchProvider
{
    /// <summary>A server that does not answer in that time is left out of this search.</summary>
    public static readonly TimeSpan ServerPatience = TimeSpan.FromSeconds(20);
    /// <summary>What is read of the history: the most recent lines found.</summary>
    private const int KeptMost = 200;
    /// <summary>The files a server gives for one search, at most.</summary>
    private const int FilesMost = SearchResultSet.LimitPerServer * 2;

    /// <summary>The panel over the application, with its recent searches kept in the settings.</summary>
    public static SearchPanelModel Panel(AppModel app) =>
        new(new SearchEngine(new LiveSearchProvider(app), app.Thread), new SearchRecents(() => app.Preferences.RecentSearches, kept => app.Preferences = app.Preferences with { RecentSearches = kept }));

    private ITexts Texts => app.Texts;
    private IEnumerable<ServerModel> Online => app.Servers.Where(server => server.IsOnline);

    public IReadOnlyList<SearchServer> Servers() => [.. Online.Select(server => new SearchServer(server.Saved.Id, server.Name, SearchServer.SectionsFor(server.May)))];

    public IReadOnlyList<SearchResult> Local(SearchQuery query) => [.. ServerResults(query), .. People(query), .. Chats(query), .. Messages(query)];

    // The servers

    private IEnumerable<SearchResult> ServerResults(SearchQuery query)
    {
        foreach (var server in app.Servers)
        {
            if (SearchMatcher.Score(server.Name, [server.Address, server.Description], query) is not { } score) continue;
            List<string> parts = [server.Address];
            if (server.IsOnline) parts.Add(Texts["Search_Connected"]);
            if (!server.IsTemporary) parts.Add(Texts["Search_Favourite"]);
            yield return new(SearchSection.Servers, server.Saved.Id, server.Name, server.Name, new ServerTarget(server), server.Saved.Id.ToString("N"))
            {
                Subtitle = string.Join(" · ", parts.Where(part => part.Length > 0)),
                Score = score + (server.IsOnline ? 20 : 0),
            };
        }
    }

    // The people

    private IEnumerable<SearchResult> People(SearchQuery query)
    {
        foreach (var server in Online)
            foreach (var person in server.Everyone().Where(person => person is { IsSelf: false, IsHidden: false, IsFromElsewhere: false }))
            {
                if (SearchMatcher.Score(person.Nick, [person.Status], query) is not { } score) continue;
                yield return new(SearchSection.People, server.Saved.Id, server.Name, person.Nick, new PersonTarget(server, person), person.Id.ToString(CultureInfo.InvariantCulture))
                {
                    Subtitle = person.HasStatus ? person.Status : server.Name,
                    Score = score,
                };
            }
    }

    // The chats

    /// <summary>The same line, on screen and kept: they are not the same objects.</summary>
    private static string Signature(Guid server, uint chat, long time, string text) => $"{server:N}|{chat}|{time}|{text}";

    private string Readable(string text, IReadOnlyList<string>? files) =>
        SharedLink.ByTitle(text, Texts) is { Length: > 0 } said ? said : string.Join(", ", files ?? []);

    private IEnumerable<SearchResult> Chats(SearchQuery query)
    {
        foreach (var server in Online)
            foreach (var chat in server.Chats.Where(chat => !chat.IsGone))
            {
                if (SearchMatcher.Score(chat.Name, [chat.Topic], query) is { } named)
                    yield return new(SearchSection.Chats, server.Saved.Id, server.Name, chat.Title, new ChatTarget(server, chat), $"chat-{chat.Id}")
                    {
                        Subtitle = chat.HasTopic ? chat.TopicLine : server.Name,
                        Score = named + 100,
                    };
                foreach (var said in chat.Transcript.Everything())
                {
                    var text = Readable(said.Text, [.. said.Attachments.Select(attachment => attachment.Name)]);
                    var nick = said.IsOwn ? Texts["Line_You"] : said.Name;
                    if (SearchMatcher.Score(text, [said.IsOwn ? "" : said.Name], query) is not { } score) continue;
                    yield return Line(new(server, chat.Id, chat.Title, nick, text, said.Text, said.Time, chat.IsPrivate, IsKept: false), score, query, said.Id);
                }
            }
    }

    private static SearchResult Line(ChatLineTarget line, int score, SearchQuery query, string key) =>
        new(SearchSection.Chats, line.Server.Saved.Id, line.Server.Name, line.Nick, line, key)
        {
            Subtitle = line.ChatName,
            Excerpt = SearchMatcher.Excerpt(line.Text, query),
            Date = line.Time,
            Score = score,
        };

    /// <summary>The public chats kept on this computer, of every favourite, connected or not. The disk is read away from the window.</summary>
    public bool Kept(SearchQuery query, Func<bool> isStale, Action<IReadOnlyList<SearchResult>> then)
    {
        List<ArchiveRoom> rooms = [.. app.Servers.Where(server => !server.IsTemporary).SelectMany(ArchiveModel.RoomsOf)];
        if (rooms.Count == 0) return false;
        // What is in memory was found already.
        HashSet<string> there = [.. Online.SelectMany(server => server.Chats.SelectMany(chat => chat.Transcript.Everything().Concat(chat.Transcript.PutAside).Select(said => Signature(server.Saved.Id, chat.Id, said.Time.ToUnixTimeMilliseconds(), said.Text))))];
        var names = rooms.ToDictionary(room => room, room => room.Server.Chat(room.Chat) is { IsGone: false } open ? open.Title : room.Name);
        var you = Texts["Line_You"];
        var hidden = rooms.Select(room => room.Server).Distinct().ToDictionary(server => server, server => server.HiddenPeople.Now());
        List<(ArchiveRoom Room, KeptLine Line, int Score)> lines = [];
        app.Thread.Aside(() =>
        {
            foreach (var room in rooms)
            {
                foreach (var day in app.History.ChatDays(room.Server.Saved.Id, room.Key).OrderDescending())
                {
                    if (isStale() || lines.Count >= KeptMost) break;
                    foreach (var line in app.History.ChatDay(room.Server.Saved.Id, room.Key, day).Reverse())
                    {
                        if (!line.Own && hidden[room.Server](line.Nick, line.Author)) continue;
                        if (SearchMatcher.Score(KeptText(line), [line.Own ? "" : line.Name], query) is not { } score) continue;
                        if (there.Contains(Signature(room.Server.Saved.Id, room.Chat, line.Time, line.Text))) continue;
                        lines.Add((room, line, score));
                        if (lines.Count >= KeptMost) break;
                    }
                }
            }
        }, () =>
        {
            if (isStale()) return;
            then([.. lines.Select(found => Line(new(found.Room.Server, found.Room.Chat, names[found.Room], found.Line.Own ? you : found.Line.Name, Readable(found.Line.Text, found.Line.Files), found.Line.Text,
                DateTimeOffset.FromUnixTimeMilliseconds(found.Line.Time), IsPrivate: false, IsKept: true), found.Score, query, $"kept-{found.Room.Chat}-{found.Line.Time}-{found.Line.Nick}-{found.Line.Text.Length}"))]);
        });
        return true;
    }

    private static string KeptText(KeptLine line) => line.Files is { Count: > 0 } files ? $"{line.Text} {string.Join(' ', files)}" : line.Text;

    // The private messages

    private IEnumerable<SearchResult> Messages(SearchQuery query)
    {
        foreach (var server in app.Servers)
            foreach (var conversation in server.Messages.All)
            {
                var kept = conversation.Kept;
                if (SearchMatcher.Score(conversation.Nick, [conversation.Login ?? ""], query) is { } named)
                {
                    var last = kept.Count > 0 ? kept[^1] : null;
                    yield return new(SearchSection.Messages, server.Saved.Id, server.Name, conversation.Nick, new MessageTarget(server, conversation, null, conversation.Nick, ""), $"talk-{conversation.Id}")
                    {
                        Subtitle = server.Name,
                        Excerpt = conversation.Preview is { Length: > 0 } preview ? SearchMatcher.Excerpt(preview, query) : null,
                        Date = last is null ? null : DateTimeOffset.FromUnixTimeMilliseconds(last.Time),
                        Score = named + 100,
                    };
                }
                foreach (var message in kept.Where(message => message.Readable))
                {
                    var text = Readable(message.Text, [.. message.Attachments.Select(attachment => attachment.Name)]);
                    if (SearchMatcher.Score(text, [message.Own ? "" : message.Nick], query) is not { } score) continue;
                    var nick = message.Own ? Texts["Line_You"] : message.Nick;
                    yield return new(SearchSection.Messages, server.Saved.Id, server.Name, nick, new MessageTarget(server, conversation, message, nick, text), $"{conversation.Id}/{message.Id}")
                    {
                        Subtitle = conversation.Nick,
                        Excerpt = SearchMatcher.Excerpt(text, query),
                        Date = DateTimeOffset.FromUnixTimeMilliseconds(message.Time),
                        Score = score,
                    };
                }
            }
    }

    // The boards and the files, asked of the servers

    public void Ask(SearchSection section, SearchServer server, SearchQuery query, Action<IReadOnlyList<SearchResult>?> then)
    {
        if (app.Servers.FirstOrDefault(one => one.Saved.Id == server.Id && one.IsOnline) is not { } model || !section.IsAskedOfServers()) { then(null); return; }
        var isOver = false;
        List<FileEntry> coming = [];
        void End(IReadOnlyList<SearchResult>? found)
        {
            if (isOver) return;
            isOver = true;
            model.Found -= Heard;
            then(found);
        }
        void Heard(BridgeEvent told)
        {
            switch (told)
            {
                case BoardsFoundEvent e when section == SearchSection.Boards && e.Text == query.Text:
                    End([.. e.Hits.Where(hit => !model.Boards.IsHidden(hit)).Select(hit => Post(model, hit, query))]);
                    break;
                case FilesFoundEvent e when section == SearchSection.Files && e.Text == query.Text && e.Folder is null:
                    if (e.First) coming.Clear();
                    coming.AddRange(e.Entries.Take(FilesMost - coming.Count));
                    if (e.Last) End([.. coming.Select(entry => File(model, entry, query))]);
                    break;
            }
        }
        model.Found += Heard;
        model.Ask(section == SearchSection.Boards ? new BoardsSearchCommand(query.Text) : new FilesSearchCommand(query.Text), problem => { if (problem is not null) End(null); });
        app.Thread.PostAfter(ServerPatience, () => End(null));
    }

    private SearchResult Post(ServerModel server, BoardHit hit, SearchQuery query)
    {
        var subject = hit.Subject.Length > 0 ? hit.Subject : Texts["Board_NoSubject"];
        var snippet = MessageText.WithoutPlaces(hit.Snippet);
        return new(SearchSection.Boards, server.Saved.Id, server.Name, subject, new PostTarget(server, hit), $"{hit.Thread}/{hit.Post}")
        {
            Subtitle = hit.Board.Replace("/", " › ", StringComparison.Ordinal),
            Excerpt = snippet.Length > 0 ? SearchMatcher.Excerpt(snippet, query) : null,
            Date = hit.Time > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(hit.Time) : null,
            Score = SearchMatcher.Score(subject, [snippet, ThreadModel.Signed(hit.Nick, hit.Author)], query) ?? 300,
        };
    }

    private static SearchResult File(ServerModel server, FileEntry entry, SearchQuery query) =>
        new(SearchSection.Files, server.Saved.Id, server.Name, entry.Name, new FileTarget(server, entry), entry.Path)
        {
            Subtitle = Paths.Parent(entry.Path),
            Date = entry.Time is { } time ? DateTimeOffset.FromUnixTimeMilliseconds(time) : null,
            Score = SearchMatcher.Score(entry.Name, [entry.Path], query) ?? 300,
        };
}

/// <summary>What the preview of a result shows: plain lines of facts, or what was said with what is around it.</summary>
public sealed record SearchPreview(string Title, string Place, IReadOnlyList<(string Name, string Value)> Facts, IReadOnlyList<SearchPreviewLine> Lines, string? Note = null);

/// <summary>A line said, the one found or one around it.</summary>
public sealed record SearchPreviewLine(string Nick, string Text, bool IsFound, string When = "");

/// <summary>What Enter and Ctrl+Enter do with a result: show it in the window of its server, at the right place.</summary>
public sealed class SearchActions(AppModel app)
{
    /// <summary>Asks the user what to say about a thread or a post, where: the dialog of the window.</summary>
    public Action<ServerModel, SharedItem> ChatAbout { get; set; } = (_, _) => { };
    /// <summary>Opens the history of a public chat on a day, with the words found.</summary>
    public Action<ServerModel, uint, DateOnly, string> History { get; set; } = (_, _, _, _) => { };
    /// <summary>Where the downloads go.</summary>
    public Func<string> DownloadFolder { get; set; } = () => "";
    /// <summary>The words that were looked for, to set them off where the result is shown.</summary>
    public Func<string> Words { get; set; } = () => "";

    private ITexts Texts => app.Texts;

    /// <summary>The name of Enter, for the bottom of the panel.</summary>
    public string PrimaryTitle(SearchTarget target) => Texts[target switch
    {
        ServerTarget { Server.IsOnline: true } => "Search_ActShow",
        ServerTarget => "Search_ActConnect",
        PersonTarget => "Search_ActMessage",
        ChatTarget or ChatLineTarget { IsKept: false } => "Search_ActShowInChat",
        ChatLineTarget line => line.Server.IsOnline && line.Server.Chat(line.Chat) is { IsGone: false } ? "Search_ActShowInChat" : "Search_ActHistory",
        MessageTarget => "Search_ActShowMessage",
        PostTarget { Hit.Post: null } => "Search_ActOpenThread",
        PostTarget => "Search_ActOpenPost",
        _ => "Search_ActShowInFiles",
    }];

    /// <summary>The name of Ctrl+Enter; null when there is none.</summary>
    public string? SecondaryTitle(SearchTarget target) => target switch
    {
        PersonTarget { Server.CanCreatePrivate: true } => Texts["Search_ActPrivateChat"],
        ChatLineTarget { IsPrivate: false } line when line.IsKept || app.Preferences.KeepsChats => Texts["Search_ActHistory"],
        PostTarget { Server.IsOnline: true } => Texts["Search_ActChatAbout"],
        FileTarget { IsFolder: false, Server.IsOnline: true } file when file.Server.May("wired.account.transfer.download_files") => Texts["Search_ActDownload"],
        _ => null,
    };

    public void Open(SearchResult result, bool secondary)
    {
        if (secondary && SecondaryTitle(result.Target) is null) secondary = false;
        if (secondary) OpenSecondary(result); else Open(result);
    }

    private void Open(SearchResult result)
    {
        switch (result.Target)
        {
            case ServerTarget { Server: var server }:
                if (!app.Servers.Contains(server)) return;
                app.Bring(server);
                if (server.Connect.CanExecute(null)) server.Connect.Execute(null);
                break;
            case PersonTarget { Server: var server, Person: var person }:
                if (!server.IsOnline) return;
                app.Bring(server);
                server.Section = Section.Messages;
                server.WriteTo(person);
                break;
            case ChatTarget { Server: var server, Chat: var chat }:
                if (!server.Chats.Contains(chat)) return;
                app.Bring(server);
                (server.SelectedChat, server.Section) = (chat, Section.Chat);
                break;
            case ChatLineTarget line:
                if (line.Server.IsOnline && line.Server.Chat(line.Chat) is { IsGone: false } open)
                {
                    app.Bring(line.Server);
                    (line.Server.SelectedChat, line.Server.Section) = (open, Section.Chat);
                    open.Transcript.GoTo(line.Time, line.Raw, Words());
                }
                else ShowHistory(line);
                break;
            case MessageTarget { Server: var server, Conversation: var conversation } found:
                if (!server.Messages.All.Contains(conversation)) return;
                app.Bring(server);
                server.Section = Section.Messages;
                server.Messages.Selected = conversation;
                if (found.Message is { } message) conversation.Transcript.GoTo(DateTimeOffset.FromUnixTimeMilliseconds(message.Time), message.Text, Words());
                // A favourite that is not connected shows nothing of itself until it is.
                if (server.ShowsEmpty && server.Connect.CanExecute(null)) server.Connect.Execute(null);
                break;
            case PostTarget { Server: var server, Hit: var hit }:
                if (!server.IsOnline) return;
                server.Show(SharedLink.ToThread(hit.Board, hit.Thread, hit.Post));
                break;
            case FileTarget { Server: var server, Entry: var entry }:
                if (!server.IsOnline) return;
                server.ShowFile(entry.Path);
                break;
        }
    }

    private void OpenSecondary(SearchResult result)
    {
        switch (result.Target)
        {
            case PersonTarget { Server: var server, Person: var person }:
                app.Bring(server);
                server.CreatePrivate(person);
                break;
            case ChatLineTarget line:
                ShowHistory(line);
                break;
            case PostTarget { Server: var server, Hit: var hit }:
                var link = SharedLink.ToThread(hit.Board, hit.Thread, hit.Post);
                server.Show(link);
                ChatAbout(server, new(hit.Post is null ? SharedKind.Thread : SharedKind.Post, result.Title, link, ThreadModel.Signed(hit.Nick, hit.Author).Length > 0 ? ThreadModel.Signed(hit.Nick, hit.Author) : null));
                break;
            case FileTarget { Server: var server, Entry: var entry }:
                server.Files.Download([new FileModel(server, entry)], DownloadFolder());
                break;
        }
    }

    private void ShowHistory(ChatLineTarget line) =>
        History(line.Server, line.Chat, DateOnly.FromDateTime(line.Time.ToLocalTime().DateTime), Words());

    // The preview

    private static string When(DateTimeOffset time) => time.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    /// <summary>The result chosen, in more detail. The lines around one of a chat are read from the disk, away from the window.</summary>
    public void Preview(SearchResult result, Action<SearchPreview> then)
    {
        var place = result.ServerName;
        List<(string, string)> facts = [];
        void Fact(string key, string? value) { if (value is { Length: > 0 }) facts.Add((Texts[key], value)); }
        switch (result.Target)
        {
            case ServerTarget { Server: var server }:
                Fact("Search_FactAddress", server.Address);
                Fact("Search_FactLogin", server.UsedLogin);
                Fact("Search_FactState", server.StateText);
                Fact("Search_FactAbout", server.Description);
                then(new(result.Title, place, facts, []));
                return;
            case PersonTarget { Person: var person }:
                Fact("Search_FactStatus", person.Status);
                if (person.IsIdle) Fact("Search_FactIdle", Texts["Search_Yes"]);
                then(new(result.Title, place, facts, []));
                return;
            case ChatTarget { Chat: var chat }:
                Fact("Search_FactTopic", chat.TopicLine);
                Fact("Search_FactPeople", chat.People.Count.ToString(CultureInfo.CurrentCulture));
                Fact("Search_FactKind", Texts[chat.IsPrivate ? "Search_PrivateChat" : "Search_PublicChat"]);
                then(new(result.Title, place, facts, []));
                return;
            case ChatLineTarget line:
                Around(line, lines => then(new(line.ChatName, place, [], lines)));
                return;
            case MessageTarget { Message: { } message } found:
                then(new(found.Conversation.Nick, place, [], [new(found.Nick, found.Text, true, When(DateTimeOffset.FromUnixTimeMilliseconds(message.Time)))]));
                return;
            case MessageTarget { Conversation: var conversation }:
                Fact("Search_FactMessages", conversation.Kept.Count.ToString(CultureInfo.CurrentCulture));
                then(new(result.Title, place, facts, result.Excerpt is { } last ? [new(Texts["Search_Last"], last, false, result.Date is { } date ? When(date) : "")] : []));
                return;
            case PostTarget { Hit: var hit }:
                then(new(result.Title, place, [], [new(ThreadModel.Signed(hit.Nick, hit.Author), MessageText.WithoutPlaces(hit.Snippet), true, hit.Time > 0 ? When(DateTimeOffset.FromUnixTimeMilliseconds(hit.Time)) : "")], hit.Board.Replace("/", " › ", StringComparison.Ordinal)));
                return;
            case FileTarget { Entry: var entry } file:
                Fact("Search_FactPath", entry.Path);
                Fact("Search_FactSize", file.IsFolder ? Texts.Format("Search_Items", entry.Items) : ServerModel.SizeText(entry.Size));
                Fact("Search_FactModified", entry.Time is { } time ? When(DateTimeOffset.FromUnixTimeMilliseconds(time)) : null);
                then(new(result.Title, place, facts, []));
                return;
            default:
                then(new(result.Title, place, [], []));
                return;
        }
    }

    /// <summary>The line found with three before and after it, of the chat on screen or of the day it was kept.</summary>
    private void Around(ChatLineTarget line, Action<IReadOnlyList<SearchPreviewLine>> then)
    {
        const int Count = 3;
        var you = Texts["Line_You"];
        var time = line.Time.ToUnixTimeMilliseconds();
        if (!line.IsKept && line.Server.Chat(line.Chat) is { } chat)
        {
            var said = chat.Transcript.Everything().ToList();
            var index = said.FindIndex(one => one.Time.ToUnixTimeMilliseconds() == time && one.Text == line.Raw);
            if (index >= 0)
            {
                then([.. said.Skip(Math.Max(index - Count, 0)).Take(Math.Min(index, Count) + 1 + Count).Select(one => new SearchPreviewLine(one.IsOwn ? you : one.Name, one.Text, one == said[index]))]);
                return;
            }
        }
        var day = DateOnly.FromDateTime(line.Time.ToLocalTime().DateTime);
        IReadOnlyList<KeptLine> kept = [];
        var isHidden = line.Server.HiddenPeople.Now();
        app.Thread.Aside(() => kept = [.. app.History.ChatDay(line.Server.Saved.Id, $"chat-{line.Chat}", day).Where(one => one.Own || !isHidden(one.Nick, one.Author))], () =>
        {
            var index = kept.ToList().FindIndex(one => one.Time == time && one.Text == line.Raw);
            if (index < 0) { then([new(line.Nick, line.Text, true)]); return; }
            then([.. kept.Skip(Math.Max(index - Count, 0)).Take(Math.Min(index, Count) + 1 + Count).Select((one, at) => new SearchPreviewLine(one.Own ? you : one.Name, one.Text, ReferenceEquals(one, kept[index])))]);
        });
    }
}

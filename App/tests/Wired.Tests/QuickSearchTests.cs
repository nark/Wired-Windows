using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Tests;

/// <summary>
/// Search Everywhere: matching and ranking, the words set off, the answers of several servers put together, typing that
/// replaces a search, servers without the right to search; then the same over the application itself.
/// </summary>
internal sealed class QuickSearchTests
{
    private sealed record Plain : SearchTarget;

    private sealed class FakeProvider(HandThread thread) : ISearchProvider
    {
        public List<SearchServer> ServerList { get; } = [];
        public Func<SearchQuery, IReadOnlyList<SearchResult>> Found { get; set; } = _ => [];
        /// <summary>How long each server takes to answer, in seconds, by query.</summary>
        public Dictionary<string, double> Delays { get; } = [];
        public HashSet<Guid> Failing { get; } = [];
        public List<(SearchSection Section, Guid Server, string Text)> Asked { get; } = [];
        public List<string> LocalQueries { get; } = [];
        /// <summary>What the disk gives, and when; null: nothing kept.</summary>
        public (double Delay, Func<SearchQuery, IReadOnlyList<SearchResult>> Give)? Disk { get; set; }

        public IReadOnlyList<SearchServer> Servers() => ServerList;

        public IReadOnlyList<SearchResult> Local(SearchQuery query)
        {
            LocalQueries.Add(query.Text);
            return Found(query);
        }

        public bool Kept(SearchQuery query, Func<bool> isStale, Action<IReadOnlyList<SearchResult>> then)
        {
            if (Disk is not { } disk) return false;
            thread.PostAfter(TimeSpan.FromSeconds(disk.Delay), () => { if (!isStale()) then(disk.Give(query)); });
            return true;
        }

        public void Ask(SearchSection section, SearchServer server, SearchQuery query, Action<IReadOnlyList<SearchResult>?> then)
        {
            Asked.Add((section, server.Id, query.Text));
            void Answer() => then(Failing.Contains(server.Id) ? null : [Result(section, server, $"{query.Text} on {server.Name}")]);
            if (Delays.TryGetValue(query.Text, out var delay)) thread.PostAfter(TimeSpan.FromSeconds(delay), Answer); else Answer();
        }
    }

    private static SearchResult Result(SearchSection section, SearchServer? server, string title, int score = 500, DateTimeOffset? date = null, string? key = null) =>
        new(section, server?.Id, server?.Name ?? "", title, new Plain(), key ?? title) { Score = score, Date = date };

    private readonly SearchServer alpha = new(Guid.NewGuid(), "Alpha", [SearchSection.Boards, SearchSection.Files]);
    private readonly SearchServer beta = new(Guid.NewGuid(), "Beta", [SearchSection.Boards, SearchSection.Files]);

    private static (SearchEngine Engine, FakeProvider Provider, HandThread Thread) Engine(double pause = 0)
    {
        var thread = new HandThread(new HandClock());
        var provider = new FakeProvider(thread);
        return (new(provider, thread, TimeSpan.FromSeconds(pause)), provider, thread);
    }

    // Matching

    public void QueriesStartAtTwoLetters()
    {
        Check.That(!new SearchQuery(" a ").IsSearchable);
        Check.That(new SearchQuery("ab").IsSearchable);
        Check.Same("sauce tomate", string.Join(' ', new SearchQuery("  sauce   tomate ").Tokens));
    }

    public void ExactBeforePrefixBeforeWordBeforeInside()
    {
        var query = new SearchQuery("mix");
        var (exact, prefix, word, inside) = (SearchMatcher.Score("Mix", query)!.Value, SearchMatcher.Score("Mixtape", query)!.Value, SearchMatcher.Score("The mixtape", query)!.Value, SearchMatcher.Score("Remix", query)!.Value);
        Check.That(exact > prefix && prefix > word && word > inside, $"{exact} {prefix} {word} {inside}");
    }

    public void EveryWordMustBeFoundInAnyOrder()
    {
        Check.That(SearchMatcher.Score("Tomato sauce recipe", new SearchQuery("sauce tomato")) is not null);
        Check.That(SearchMatcher.Score("Tomato soup", new SearchQuery("sauce tomato")) is null);
    }

    public void AccentsAndCaseDoNotMatter()
    {
        Check.That(SearchMatcher.Score("Café Crème", new SearchQuery("cafe creme")) is not null);
        Check.Same(1000, SearchMatcher.Score("ÉTÉ", new SearchQuery("été")));
        // Written with the accent apart, as some keyboards do.
        Check.That(SearchMatcher.Score("Cafe\u0301", new SearchQuery("café")) is not null);
    }

    public void ATitleCountsMoreThanTheRest()
    {
        var query = new SearchQuery("nark");
        Check.That(SearchMatcher.Score("Nark", [], query) > SearchMatcher.Score("Someone", ["talks to nark"], query));
        // The words may be split between the title and the rest.
        Check.That(SearchMatcher.Score("Release notes", ["beta 31"], new SearchQuery("release beta")) is not null);
    }

    public void RankingKeepsTheMostRecentAmongEquals()
    {
        var old = Result(SearchSection.Chats, alpha, "a", date: DateTimeOffset.FromUnixTimeSeconds(10));
        var recent = Result(SearchSection.Chats, alpha, "b", date: DateTimeOffset.FromUnixTimeSeconds(20));
        var better = Result(SearchSection.Chats, alpha, "c", 900, DateTimeOffset.FromUnixTimeSeconds(1));
        Check.Same("c b a", string.Join(' ', new[] { old, recent, better }.Order(Comparer<SearchResult>.Create(SearchResult.Compare)).Select(result => result.Title)));
    }

    // The words set off

    public void HighlightRangesAreMergedAndInOrder()
    {
        const string text = "Le café de Café-Théâtre";
        Check.Same("café Café", string.Join(' ', SearchMatcher.Ranges(text, new SearchQuery("cafe")).Select(range => text.Substring(range.Start, range.Length))));
        const string overlapping = "abcdef";
        Check.Same("abcde", string.Join(' ', SearchMatcher.Ranges(overlapping, new SearchQuery("abc cde")).Select(range => overlapping.Substring(range.Start, range.Length))));
        Check.Same(0, SearchMatcher.Ranges("nothing here", new SearchQuery("zz")).Count);
    }

    public void TheHighlightedTextKeepsItsCharacters()
    {
        var pieces = SearchMatcher.Pieces("Une crème brûlée", new SearchQuery("creme"));
        Check.Same("Une crème brûlée", string.Concat(pieces.Select(piece => piece.Text)));
        Check.Same("crème", string.Join('|', pieces.Where(piece => piece.IsFound).Select(piece => piece.Text)));
        // A letter with its accent apart stays whole.
        var apart = SearchMatcher.Pieces("Cafe\u0301 noir", new SearchQuery("cafe"));
        Check.Same("Cafe\u0301", apart.Single(piece => piece.IsFound).Text);
    }

    public void AnExcerptIsCutAroundTheFirstWord()
    {
        var text = string.Concat(Enumerable.Repeat("blah ", 60)) + "needle" + string.Concat(Enumerable.Repeat(" blah", 60));
        var excerpt = SearchMatcher.Excerpt(text, new SearchQuery("needle"), radius: 30);
        Check.That(excerpt.Contains("needle", StringComparison.Ordinal), excerpt);
        Check.That(excerpt.StartsWith('…') && excerpt.EndsWith('…'), excerpt);
        Check.That(excerpt.Length <= 62, excerpt);
        Check.Same("short text", SearchMatcher.Excerpt("short\ntext", new SearchQuery("text")));
    }

    // Several servers

    public void AnswersOfSeveralServersAreMergedAndRanked()
    {
        var set = new SearchResultSet();
        set.Expect(SearchSection.Files, alpha.Id);
        set.Expect(SearchSection.Files, beta.Id);
        set.Receive([Result(SearchSection.Files, alpha, "low", 100)], SearchSection.Files, alpha.Id);
        Check.That(set.IsWaiting(SearchSection.Files));
        set.Receive([Result(SearchSection.Files, beta, "high", 900)], SearchSection.Files, beta.Id);
        set.Finish(SearchSection.Files, alpha.Id);
        set.Finish(SearchSection.Files, beta.Id);
        Check.That(!set.IsWaiting(SearchSection.Files) && !set.IsWaitingForAny);
        Check.Same("high low", string.Join(' ', set.Results(SearchSection.Files).Select(result => result.Title)));
        Check.Same("low", string.Join(' ', set.Results(SearchSection.Files, alpha.Id).Select(result => result.Title)));
        // A second answer of a server replaces its first.
        set.Receive([Result(SearchSection.Files, alpha, "again", 100)], SearchSection.Files, alpha.Id);
        Check.Same("high again", string.Join(' ', set.Results(SearchSection.Files).Select(result => result.Title)));
    }

    public void OneServerCannotFillASectionAlone()
    {
        var set = new SearchResultSet();
        set.Receive([.. Enumerable.Range(0, 200).Select(number => Result(SearchSection.Boards, alpha, $"post {number}"))], SearchSection.Boards, alpha.Id);
        Check.Same(SearchResultSet.LimitPerServer, set.Results(SearchSection.Boards).Count);
    }

    public void TheLayoutShowsAFewPerSectionThenAllOfOne()
    {
        var set = new SearchResultSet();
        set.SetLocal([.. Enumerable.Range(0, 8).Select(number => Result(SearchSection.People, alpha, $"person {number}")), Result(SearchSection.Servers, alpha, "Alpha")]);
        var all = new SearchLayout(set, null, null);
        Check.Same("Servers People", string.Join(' ', all.Groups.Select(group => group.Section)));
        Check.Same(SearchLayout.LinesPerSectionWhenAll + 1, all.Groups[1].Rows.Count);
        Check.That(all.Groups[1].Rows[^1] is { IsShowAll: true, Count: 8, Section: SearchSection.People });
        Check.Same(8, new SearchLayout(set, SearchSection.People, null).Rows.Count);
    }

    public void TheKeyboardMovesAcrossSections()
    {
        var set = new SearchResultSet();
        set.SetLocal([Result(SearchSection.Servers, alpha, "s1"), Result(SearchSection.Servers, alpha, "s2"), Result(SearchSection.Chats, alpha, "c1")]);
        var layout = new SearchLayout(set, null, null);
        var first = layout.RowAfter(null, 1)!;
        var second = layout.RowAfter(first.Id, 1)!;
        var third = layout.RowAfter(second.Id, 1)!;
        Check.Same(SearchSection.Chats, third.Section);
        Check.Same(third.Id, layout.RowAfter(third.Id, 1)!.Id);
        Check.Same(SearchSection.Chats, layout.FirstRowOfSectionAfter(first.Id, 1)!.Section);
        // Round the end.
        Check.Same(first.Id, layout.FirstRowOfSectionAfter(third.Id, 1)!.Id);
        Check.Same(SearchSection.Chats, layout.FirstRowOfSectionAfter(first.Id, -1)!.Section);
    }

    // Rights

    public void AServerWithoutTheRightIsNotAsked()
    {
        Check.Same("Boards Files", string.Join(' ', SearchServer.SectionsFor(_ => true)));
        Check.Same("Boards", string.Join(' ', SearchServer.SectionsFor(right => right == "wired.account.board.search_boards")));
        // An older server, which says nothing of these rights.
        Check.Same(0, SearchServer.SectionsFor(_ => false).Count);
    }

    public void TheEngineAsksOnlyWhatEachServerMaySearch()
    {
        var (engine, provider, _) = Engine();
        var old = new SearchServer(Guid.NewGuid(), "Old", []);
        provider.ServerList.AddRange([alpha, old]);
        engine.Text = "mix";
        Check.Same(alpha.Id.ToString(), string.Join(' ', provider.Asked.Select(asked => asked.Server).Distinct()));
        Check.Same("mix on Alpha", string.Join('|', engine.Results.Results(SearchSection.Files).Select(result => result.Title)));
        Check.That(!engine.Results.IsWaitingForAny);
    }

    public void AServerThatFailsLeavesNoTraceAndStopsWaiting()
    {
        var (engine, provider, _) = Engine();
        provider.ServerList.AddRange([alpha, beta]);
        provider.Failing.Add(beta.Id);
        engine.Text = "mix";
        Check.Same(alpha.Id, engine.Results.Results(SearchSection.Boards).Single().Server);
        Check.That(!engine.Results.IsWaitingForAny);
    }

    // Typing

    public void TypingWaitsForAPause()
    {
        var (engine, provider, thread) = Engine(pause: 0.25);
        engine.Text = "mi";
        engine.Text = "mix";
        engine.Text = "mixt";
        thread.Advance(0.1);
        Check.Same(0, provider.LocalQueries.Count);
        thread.Advance(0.2);
        Check.Same("mixt", string.Join(' ', provider.LocalQueries));
    }

    public void AnAnswerToAReplacedSearchIsDropped()
    {
        var (engine, provider, thread) = Engine();
        provider.ServerList.Add(alpha);
        provider.Delays["old"] = 0.2;
        engine.Text = "old";
        Check.That(engine.Results.IsWaiting(SearchSection.Files));
        engine.Text = "new";
        thread.Advance(0.5);
        Check.That(provider.Asked.Any(asked => asked.Text == "old"));
        Check.Same("new on Alpha", string.Join('|', engine.Results.Results(SearchSection.Files).Select(result => result.Title)));
        Check.Same("new", engine.AnsweredQuery?.Text);
    }

    public void TooShortATextClearsTheResults()
    {
        var (engine, provider, _) = Engine();
        provider.Found = query => [Result(SearchSection.Chats, null, query.Text)];
        engine.Text = "hello";
        Check.That(!engine.Results.IsEmpty);
        engine.Text = "h";
        Check.That(engine.Results.IsEmpty && engine.AnsweredQuery is null);
    }

    /// <summary>What was kept on the disk comes after the rest, in its section, and not for a search already replaced.</summary>
    public void WhatWasKeptComesLaterAndOnlyForItsSearch()
    {
        var (engine, provider, thread) = Engine();
        provider.Disk = (1, query => [Result(SearchSection.Chats, alpha, $"kept {query.Text}")]);
        engine.Text = "first";
        Check.That(engine.Results.IsWaiting(SearchSection.Chats));
        engine.Text = "second";
        thread.Advance(2);
        Check.Same("kept second", string.Join('|', engine.Results.Results(SearchSection.Chats).Select(result => result.Title)));
        Check.That(!engine.Results.IsWaitingForAny);
    }

    // The panel's keys and the recent searches

    private static (SearchPanelModel Panel, FakeProvider Provider, List<IReadOnlyList<string>> Written) Panel()
    {
        var (engine, provider, _) = Engine();
        IReadOnlyList<string> kept = [];
        List<IReadOnlyList<string>> written = [];
        return (new(engine, new SearchRecents(() => kept, now => { kept = now; written.Add(now); })), provider, written);
    }

    public void EscapeEmptiesTheFieldThenCloses()
    {
        var (panel, _, _) = Panel();
        var closed = 0;
        panel.Close = () => closed++;
        panel.Engine.Text = "something";
        panel.ToggleSection(SearchSection.Files);
        panel.Escape();
        Check.That(panel.Engine.OnlySection is null && panel.Engine.Text == "something");
        panel.Escape();
        Check.That(panel.Engine.Text.Length == 0 && closed == 0);
        panel.Escape();
        Check.Same(1, closed);
    }

    public void EnterOpensAndKeepsTheSearch()
    {
        var (panel, provider, written) = Panel();
        provider.Found = query => [Result(SearchSection.People, alpha, "Bob"), Result(SearchSection.People, alpha, "Bobby", 400)];
        (SearchResult Result, bool Secondary)? acted = null;
        var closed = false;
        (panel.Act, panel.Close) = ((result, secondary) => acted = (result, secondary), () => closed = true);
        panel.Engine.Text = "bob";
        panel.Move(1);
        panel.Activate(secondary: true);
        Check.That(closed && acted is { Result.Title: "Bobby", Secondary: true });
        Check.Same("bob", written[^1][0]);
    }

    public void RecentSearchesAreFewAndWithoutDoubles()
    {
        IReadOnlyList<string> kept = [];
        var recents = new SearchRecents(() => kept, now => kept = now);
        recents.Add("a");
        Check.Same(0, recents.All.Count);
        for (var index = 0; index < 12; index++) recents.Add($"query {index}");
        recents.Add("QUERY 5");
        Check.Same(SearchRecents.Limit, recents.All.Count);
        Check.Same("QUERY 5", recents.All[0]);
        Check.Same(1, recents.All.Count(text => text.Equals("query 5", StringComparison.OrdinalIgnoreCase)));
    }

    // Over the application

    /// <summary>The servers, the people, the chats on screen and the private messages, at once; what the disk kept, a moment later.</summary>
    public void TheApplicationIsSearchedEverywhere()
    {
        var store = new DemoStore();
        var away = DemoBridge.Servers[1];
        store.Save(away.Id, new StoredConversation("c1", "Camille", "camille", 0, [new("a", "Camille", "Do you still have the key of the shed?", false, 1_000, false, true, [])]));
        using var stage = new Stage(store: store);
        stage.Model.Preferences = stage.Model.Preferences with { KeepsChats = true };
        var main = stage.Online();
        stage.Tell(Stage.Said("Shall we plant the tomatoes today?"));
        var provider = new LiveSearchProvider(stage.Model);
        var found = provider.Local(new SearchQuery("tomatoes"));
        var line = found.Single(result => result.Section == SearchSection.Chats);
        Check.That(line.Target is ChatLineTarget { IsKept: false, Nick: "Bob" } && line.Excerpt!.Contains("tomatoes", StringComparison.Ordinal));
        Check.That(provider.Local(new SearchQuery("bob")).Any(result => result is { Section: SearchSection.People, Title: "Bob" }));
        Check.That(provider.Local(new SearchQuery(stage.Server.Name)).Any(result => result.Section == SearchSection.Servers && result.Target is ServerTarget { Server.IsOnline: true }));
        // The messages of a favourite that is not connected are on this computer.
        Check.That(stage.Model.Servers.Single(server => server.Saved.Id == away.Id) is { IsOnline: false });
        var messages = provider.Local(new SearchQuery("shed key")).Where(result => result.Section == SearchSection.Messages).ToList();
        Check.That(messages is [{ Target: MessageTarget { Message: not null }, Title: "Camille" }] && messages[0].Server == away.Id, $"{messages.Count}");

        // Kept on the disk, from a former day: not what is on screen again.
        var day = DateOnly.FromDateTime(stage.Clock.GetLocalNow().DateTime).AddDays(-2);
        stage.Store.SaveChatDay(stage.Server.Saved.Id, "chat-1", day, [new("Ann", "The tomatoes were late last year", false, false, stage.Clock.GetUtcNow().AddDays(-2).ToUnixTimeMilliseconds())]);
        IReadOnlyList<SearchResult>? kept = null;
        Check.That(provider.Kept(new SearchQuery("tomatoes"), () => false, given => kept = given));
        stage.Thread.Run();
        Check.That(kept is [{ Target: ChatLineTarget { IsKept: true, Nick: "Ann" } }], $"{kept?.Count}");
        Check.That(main.Transcript.Lines.Count > 0);
    }

    /// <summary>The boards and the files are asked of the bridge; a server without the right is not, and what comes for another search is left.</summary>
    public void BoardsAndFilesAreAskedOfTheServer()
    {
        using var stage = new Stage();
        stage.Online();
        var provider = new LiveSearchProvider(stage.Model);
        Check.Same(0, provider.Servers().Single().RemoteSections.Count);
        stage.Tell(new PrivilegesEvent(["wired.account.board.search_boards", "wired.account.file.search_files"]));
        var server = provider.Servers().Single();
        Check.Same("Boards Files", string.Join(' ', server.RemoteSections));

        IReadOnlyList<SearchResult>? boards = null, files = null;
        provider.Ask(SearchSection.Boards, server, new SearchQuery("mac se"), found => boards = found);
        provider.Ask(SearchSection.Files, server, new SearchQuery("mac se"), found => files = found);
        Check.Same("mac se", stage.Sent<BoardsSearchCommand>().Text);
        Check.That(stage.Sent<FilesSearchCommand>() is { Text: "mac se", Folder: null });
        stage.Tell(new BoardsFoundEvent("other words", [new("Old Macs", "T1", "Not this", "Bob", 1_000, "")]));
        Check.That(boards is null);
        stage.Tell(new BoardsFoundEvent("mac se", [new("Old Macs/Classic", "T2", "My Mac SE", "Bob", 1_000, "It boots", "P2")]));
        Check.That(boards is [{ Title: "My Mac SE", Subtitle: "Old Macs › Classic", Target: PostTarget { Hit.Post: "P2" } }]);
        stage.Tell(new FilesFoundEvent("mac se", [new("/Mac SE.dsk", "Mac SE.dsk", "file", 800, 0, true, false)], true, false, false));
        Check.That(files is null);
        stage.Tell(new FilesFoundEvent("mac se", [new("/Docs/Mac SE.pdf", "Mac SE.pdf", "file", 900, 0, true, false)], false, true, false));
        Check.That(files is { Count: 2 } && files.Any(result => result is { Title: "Mac SE.pdf", Subtitle: "/Docs" }), $"{files?.Count}");

        // A refusal ends the wait at once.
        IReadOnlyList<SearchResult>? refused = [];
        provider.Ask(SearchSection.Boards, server, new SearchQuery("nothing"), found => refused = found);
        stage.Answer("internal");
        Check.That(refused is null);
    }
}

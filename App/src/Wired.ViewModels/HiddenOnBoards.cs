using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>The threads and the posts of people the user does not want to see. They stay known, unread, and come back as they were.</summary>
public sealed partial class BoardsModel
{
    /// <summary>The threads looked into, to know who answered last.</summary>
    private const int MostLookedInto = 30;

    private bool IsHidden(ThreadSummary thread) => server.HidesSomebody && !thread.Own && server.Hides(thread.Nick, thread.Author);
    /// <summary>The first post is the thread itself, which its list tells of.</summary>
    private bool IsHidden(Post post) => server.HidesSomebody && !post.Own && post.Id.Length > 0 && server.Hides(post.Nick, post.Author);
    /// <summary>A search gives the name alone: on a board of another server, it is of someone there.</summary>
    internal bool IsHidden(BoardHit hit) => server.HidesSomebody && (Summary(hit.Thread) is { } thread && IsHidden(thread) || hit.Nick != server.CurrentNick && server.Hides(hit.Nick, SharedBoard(hit.Board)?.Origin));

    private IEnumerable<ThreadSummary> Seen(IEnumerable<ThreadSummary> threads) => server.HidesSomebody ? threads.Where(thread => !IsHidden(thread)) : threads;
    private IEnumerable<ThreadSummary> AllSeen => Seen(threadsOf.Values.SelectMany(all => all));

    /// <summary>The posts of the thread on screen, hidden ones too.</summary>
    private IReadOnlyList<Post> whole = [];

    // The list of the threads does not say who answered last. It is known of what was told since, and of the threads that were read.

    private sealed record Answer(string Id, long Time, string Nick, string? Origin, bool IsHideable);
    private readonly Dictionary<string, List<Answer>> answers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Answer>> comingAnswers = new(StringComparer.OrdinalIgnoreCase);

    private void KeepAnswers(ThreadPostsEvent e)
    {
        if (e.First || !comingAnswers.TryGetValue(e.Thread, out var all)) comingAnswers[e.Thread] = all = [];
        all.AddRange(e.Posts.Where(post => post.Id.Length > 0).Select(post => new Answer(post.Id, post.Time, post.Nick, post.Author, !post.Own)));
        if (e.Last && comingAnswers.Remove(e.Thread)) answers[e.Thread] = all;
    }

    private void KeepAnswer(ThreadSummary now, ThreadSummary former, string? nick, string? origin, bool isOwn)
    {
        if (now.LastReply is not { } id) return;
        if (!answers.TryGetValue(now.Id, out var all))
        {
            // Whoever wrote the one before, it is as good as seen.
            answers[now.Id] = all = former.LastReply is { } last && last != id ? [new(last, former.LastReplyTime ?? former.Time, "", null, false)] : [];
            // An older server tells of answers without saying which one was the last: nothing is known of that thread.
            if (former.LastReply is null && former.Replies > 0) { answers.Remove(now.Id); return; }
        }
        if (all.TrueForAll(one => one.Id != id)) all.Add(new(id, now.LastReplyTime ?? 0, nick ?? "", origin, !isOwn && nick is { Length: > 0 }));
    }

    /// <summary>As if the last answers of hidden people had not come: they make nothing unread.</summary>
    private ThreadSummary AsSeen(ThreadSummary thread)
    {
        if (!server.HidesSomebody || thread.LastReply is not { } last || !answers.TryGetValue(thread.Id, out var all)) return thread;
        var at = all.FindIndex(one => one.Id.Equals(last, StringComparison.OrdinalIgnoreCase));
        if (at < 0) return thread;
        while (at >= 0 && all[at].IsHideable && server.Hides(all[at].Nick, all[at].Origin)) at--;
        return at < 0 ? thread with { LastReply = null, LastReplyTime = null, Replies = 0 } : thread with { LastReply = all[at].Id, LastReplyTime = all[at].Time };
    }

    private bool isLookingForAnswers;

    /// <summary>Where something is unread, perhaps only because of someone hidden: the last ones, one after the other.</summary>
    private void LookForLastAnswers()
    {
        if (!server.HidesSomebody || !hasAll || isLookingForAnswers) return;
        var left = new Queue<ThreadSummary>(AllSeen.Where(item => item.LastReply is not null && !answers.ContainsKey(item.Id) && IsUnread(item)).OrderByDescending(TimeOf).Take(MostLookedInto));
        isLookingForAnswers = left.Count > 0;
        if (isLookingForAnswers) Next();
        void Next()
        {
            if (server.IsOnline && left.TryDequeue(out var asked)) { server.Sharing.Posts(asked.Id, (_, _) => Next()); return; }
            isLookingForAnswers = false;
            CountUnread();
            if (Known() is not null) ShowThreads();
        }
    }

    /// <summary>Someone was hidden, or shown again.</summary>
    internal void HidingChanged()
    {
        foreach (var model in reactions.Values) model.HideAgain();
        if (Known() is not null)
        {
            ShowThreads();
            if (ThreadShelf is { IsLoaded: true, IsLoading: false }) ThreadShelf.Loaded(Threads.Count > 0);
        }
        if (thread is not null && Posts.Count + whole.Count > 0 && PostShelf is { IsLoaded: true, IsLoading: false })
        {
            var shown = Posts.ToDictionary(post => post.Id);
            Posts.Become([.. whole.Where(post => !IsHidden(post)).Select(post => shown.GetValueOrDefault(post.Id) ?? new PostModel(server, post, thread, Search))]);
            PostShelf.Loaded(Posts.Count > 0);
        }
        Hits = [.. found.Where(hit => !IsHidden(hit.Hit))];
        if (IsSearching && SearchShelf is { IsLoaded: true, IsLoading: false }) SearchShelf.Loaded(Hits.Count > 0);
        SearchChanged();
        CountUnread();
        foreach (var id in named.Keys.Where(id => !IsNamed(id))) server.Notices.Remove(Notices.KeyOf(server, "post", id));
        LookForLastAnswers();
    }
}

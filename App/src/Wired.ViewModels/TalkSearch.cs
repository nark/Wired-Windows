namespace Wired.ViewModels;

/// <summary>A message in which something was found.</summary>
public sealed class TalkHit
{
    internal TalkHit(ServerModel server, Talk talk, string nick, string text, DateTimeOffset time, bool isOwn, string words)
    {
        (Talk, Text, Time) = (talk, text, time);
        Pieces = MessageText.Mark([.. MessageText.Blocks(Around(text.ReplaceLineEndings(" "), words)).Take(1)], words) is [var first, ..] ? first.Pieces : [new(text)];
        Detail = $"{(isOwn ? server.Texts["Line_You"] : nick)} · {talk.Title} · {server.ShortTime(time)}";
    }

    public Talk Talk { get; }
    public string Text { get; }
    public DateTimeOffset Time { get; }
    public IReadOnlyList<TextPiece> Pieces { get; }
    public string Detail { get; }
    public override string ToString() => $"{Text}, {Detail}";

    /// <summary>A long message shows the place where the first of the words is.</summary>
    private static string Around(string text, string words)
    {
        var at = words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(word => text.IndexOf(word, StringComparison.CurrentCultureIgnoreCase)).Where(place => place >= 0).DefaultIfEmpty(0).Min();
        if (at < 60) return text.Length > 300 ? text[..300] : text;
        var from = text.LastIndexOf(' ', at - 40) is >= 0 and var space ? space + 1 : at - 40;
        if (char.IsLowSurrogate(text[from])) from++;
        return "… " + text[from..Math.Min(text.Length, from + 300)];
    }
}

/// <summary>
/// What was said, in all the chats of a server or in all the private messages: what is in memory, and what
/// was kept of the former days. The disk is read away from the window.
/// </summary>
public sealed class TalkSearch : Observable
{
    private const int Most = 200;
    private readonly ServerModel server;
    private readonly bool isPrivate;
    private int asked;

    internal TalkSearch(ServerModel server, bool isPrivate) => (this.server, this.isPrivate) = (server, isPrivate);

    public string Words { get; private set; } = "";
    public bool IsSearching => Words.Length > 0;
    public bool IsLooking { get; private set; }
    public IReadOnlyList<TalkHit> Hits { get; private set; } = [];
    public string Text => !IsSearching ? "" : IsLooking && Hits.Count == 0 ? server.Texts["Find_Looking"]
        : Hits.Count == 0 ? server.Texts.Format(isPrivate ? "Find_NoMessage" : server.KeepsChats ? "Find_NoChat" : "Find_NoChatNotKept", Words)
        : Hits.Count == 1 ? server.Texts["Find_One"] : server.Texts.Format(Hits.Count >= Most ? "Find_Most" : "Find_Many", Hits.Count);

    /// <summary>Someone was hidden, or shown again.</summary>
    internal void Again() { if (IsSearching) Look(Words); }

    public void Find(string text)
    {
        var words = text.Trim();
        if (words != Words) Look(words);
    }

    private void Look(string words)
    {
        var turn = ++asked;
        (Words, Hits, IsLooking) = (words, [], words.Length > 0);
        if (words.Length > 0)
        {
            string[] wanted = words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            bool Fits(string nick, string said) => wanted.All(word => said.Contains(word, StringComparison.CurrentCultureIgnoreCase) || nick.Contains(word, StringComparison.CurrentCultureIgnoreCase));
            List<TalkHit> found = [];
            HashSet<(string, long, string)> there = [];
            foreach (var talk in isPrivate ? server.Messages.All.Cast<Talk>() : server.Chats)
            {
                foreach (var said in talk.Transcript.Everything())
                {
                    there.Add((talk.Title, said.Time.ToUnixTimeMilliseconds(), said.Text));
                    if (Fits(said.IsOwn ? "" : said.Name, said.Attachments.Count == 0 ? said.Text : $"{said.Text} {string.Join(' ', said.Attachments)}")) found.Add(new(server, talk, said.Name, said.Text.Length > 0 ? said.Text : string.Join(", ", said.Attachments), said.Time, said.IsOwn, words));
                }
            }
            Show(found);
            var kept = isPrivate ? [] : server.Chats.Where(chat => !chat.IsPrivate).Select(chat => (Chat: chat, chat.Kept)).ToList();
            if (kept.Count == 0) IsLooking = false;
            else
            {
                List<(ChatModel Chat, KeptLine Line)> former = [];
                foreach (var chat in server.Chats) foreach (var said in chat.Transcript.PutAside) there.Add((chat.Title, said.Time.ToUnixTimeMilliseconds(), said.Text));
                var isHidden = server.HiddenPeople.Now();
                server.Thread.Aside(() =>
                {
                    foreach (var (chat, history) in kept)
                    {
                        var count = 0;
                        foreach (var line in history.Lines())
                        {
                            // Another search has begun.
                            if (turn != Volatile.Read(ref asked) || count >= Most) break;
                            if (!line.Own && isHidden(line.Nick, line.Author) || !Fits(line.Own ? "" : line.Name, line.Files is { Count: > 0 } files ? $"{line.Text} {string.Join(' ', files)}" : line.Text)) continue;
                            former.Add((chat, line));
                            count++;
                        }
                    }
                }, () =>
                {
                    if (turn != asked) return;
                    IsLooking = false;
                    Show([.. found, .. former.Where(one => !there.Contains((one.Chat.Title, one.Line.Time, one.Line.Text)))
                        .Select(one => new TalkHit(server, one.Chat, one.Line.Name, one.Line.Text.Length > 0 ? one.Line.Text : string.Join(", ", one.Line.Files ?? []), DateTimeOffset.FromUnixTimeMilliseconds(one.Line.Time), one.Line.Own, words))]);
                });
            }
        }
        Tell();
    }

    private void Show(List<TalkHit> found)
    {
        Hits = [.. found.OrderByDescending(hit => hit.Time).Take(Most)];
        Tell();
    }

    /// <summary>To the message itself, among those around it.</summary>
    public void Open(TalkHit hit)
    {
        if (hit.Talk is ChatModel chat) { if (!server.Chats.Contains(chat)) return; server.SelectedChat = chat; }
        else if (hit.Talk is ConversationModel talk) { if (!server.Messages.All.Contains(talk)) return; server.Messages.Selected = talk; }
        hit.Talk.Transcript.GoTo(hit.Time, hit.Text, Words);
    }

    private void Tell() { foreach (var name in new[] { nameof(Words), nameof(IsSearching), nameof(IsLooking), nameof(Hits), nameof(Text) }) Changed(name); }
}

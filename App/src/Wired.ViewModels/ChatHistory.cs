using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wired.ViewModels;

/// <summary>A message of a public chat, as it is kept. Of its files only the names: the server does not keep them for ever.</summary>
public sealed record KeptLine(string Nick, string Text, bool Own, bool Action, long Time, IReadOnlyList<string>? Files = null, string? Author = null)
{
    /// <summary>With their server, when it is another one.</summary>
    [JsonIgnore] public string Name => ThreadModel.Signed(Nick, Author);
}

[JsonSerializable(typeof(List<KeptLine>))]
internal sealed partial class KeptJson : JsonSerializerContext;

/// <summary>
/// What was said in a public chat, day by day, on this computer alone and closed for this Windows
/// account. Only when the user wants it: the others who speak there did not choose it.
/// </summary>
internal sealed class ChatHistory(ServerModel server, string chat)
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(5);
    /// <summary>A day of a very busy chat. The oldest go first.</summary>
    private const int Longest = 5_000;

    private List<KeptLine>? today;
    private DateOnly day;
    private bool isComing;

    private static DateOnly DayOf(long time) => DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(time).LocalDateTime);

    public void Add(KeptLine line)
    {
        if (!server.KeepsChats) return;
        var now = DayOf(line.Time);
        if (today is null || now != day)
        {
            Save();
            (day, today) = (now, [.. server.History.ChatDay(server.Saved.Id, chat, now)]);
        }
        today.Add(line);
        if (today.Count > Longest) today.RemoveRange(0, today.Count - Longest);
        // Not at each message: a slow disk would hold everything else.
        if (isComing) return;
        isComing = true;
        server.Thread.PostAfter(Pause, Save);
    }

    public void Save()
    {
        if (!isComing) return;
        isComing = false;
        if (today is not null) server.History.SaveChatDay(server.Saved.Id, chat, day, today);
    }

    /// <summary>The day before that one, among those with something in them.</summary>
    public (DateOnly Day, IReadOnlyList<KeptLine> Lines)? Before(DateOnly limit)
    {
        foreach (var found in server.History.ChatDays(server.Saved.Id, chat).Where(found => found < limit).OrderDescending())
            if (server.History.ChatDay(server.Saved.Id, chat, found) is { Count: > 0 } lines) return (found, lines);
        return null;
    }

    /// <summary>All that was kept, the last first. Reads the disk: away from the thread of the interface.</summary>
    public IEnumerable<KeptLine> Lines()
    {
        foreach (var found in server.History.ChatDays(server.Saved.Id, chat).OrderDescending())
            foreach (var line in server.History.ChatDay(server.Saved.Id, chat, found).Reverse()) yield return line;
    }

    public bool HasBefore(DateOnly limit) => server.History.ChatDays(server.Saved.Id, chat).Any(found => found < limit);
}

/// <summary>The small signs people type for a face, and what they stand for. Those of the Mac, or those the user made.</summary>
public static class Smileys
{
    public static IReadOnlyList<Smiley> Usual { get; } = [new(":-)", "😊"), new(":)", "😊"), new(";-)", "😉"), new(";)", "😉"), new(":-D", "😀"), new(":D", "😀"), new("<3", "❤️"), new("+1", "👍")];

    /// <summary>Only a sign that stands alone, and never where something is quoted as it is.</summary>
    public static string Replace(string text, IReadOnlyList<Smiley>? table = null)
    {
        table ??= Usual;
        if (text.Contains('`', StringComparison.Ordinal) || text.StartsWith('/') || !table.Any(smiley => text.Contains(smiley.Sign, StringComparison.Ordinal))) return text;
        var known = table.DistinctBy(smiley => smiley.Sign).ToDictionary(smiley => smiley.Sign, smiley => smiley.Emoji);
        return string.Join('\n', text.Split('\n').Select(line => string.Join(' ', line.Split(' ').Select(word => known.GetValueOrDefault(word, word)))));
    }
}

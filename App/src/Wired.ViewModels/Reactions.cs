using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>One emoji under a message, and how many answered with it.</summary>
public sealed record ReactionChip(string Emoji, uint Count, bool IsOwn, string People, string AccessibleName)
{
    public string Text => $"{Emoji} {Count}";
    public override string ToString() => AccessibleName;
}

/// <summary>
/// The emojis a message or a post was answered with. A server keeps one for each account: another takes
/// the place of the first.
/// </summary>
public sealed class ReactionsModel : Observable
{
    /// <summary>Those offered at once. Any other can be typed, with the panel of Windows (Windows and the full stop).</summary>
    public static IReadOnlyList<string> Usual { get; } =
        ["👍", "❤️", "😂", "😮", "😢", "🎉", "👏", "🙏", "🔥", "👀", "✅", "👎", "😍", "🤔", "😅", "🥳", "💯", "☕"];

    private readonly ITexts texts;
    private readonly Func<bool> canReact;
    private readonly Action<string, bool, Action<string?>> react;
    private List<Reaction> all = [];

    internal ReactionsModel(ITexts texts, Func<bool> canReact, Action<string, bool, Action<string?>> react) => (this.texts, this.canReact, this.react) = (texts, canReact, react);

    /// <summary>Those the user does not want to see are not counted.</summary>
    internal Func<string, bool> Hides { get; init; } = _ => false;
    internal void HideAgain() { if (all.Count > 0) Show(); }

    public IReadOnlyList<ReactionChip> All { get; private set; } = [];
    public bool HasAny => All.Count > 0;
    public bool CanReact => canReact();
    /// <summary>Why the last one was not taken.</summary>
    public event Action<string>? Refused;

    /// <summary>Takes back one's own, or adds it.</summary>
    public void Toggle(string emoji)
    {
        if (emoji.Trim() is not { Length: > 0 and <= 32 } wanted || !CanReact) return;
        var isOwn = all.Exists(reaction => reaction.Emoji == wanted && reaction.Own);
        react(wanted, !isOwn, problem => { if (problem is not null) Refused?.Invoke(problem); });
    }

    /// <summary>A text can hold a word, or two emojis: only what reads as one goes.</summary>
    public static string? EmojiIn(string text)
    {
        var typed = text.Trim();
        return typed.Length > 0 && MessageText.IsShortEmoji(typed) ? System.Globalization.StringInfo.GetNextTextElement(typed) : null;
    }

    internal void Apply(IReadOnlyList<Reaction> now)
    {
        all = [.. now];
        Show();
    }

    /// <summary>What another person does. The count is that of the server; of the names, only those seen are known.</summary>
    internal void Change(string emoji, uint count, bool isAdded, string nick, bool isMine)
    {
        var index = all.FindIndex(reaction => reaction.Emoji == emoji);
        if (count == 0) { if (index >= 0) all.RemoveAt(index); }
        else
        {
            var known = index >= 0 ? all[index] : new(emoji, 0, false, []);
            var nicks = isAdded && nick.Length > 0 && !known.Nicks.Contains(nick) ? [.. known.Nicks, nick] : known.Nicks;
            var now = new Reaction(emoji, count, known.Own || isAdded && isMine, nicks);
            if (index >= 0) all[index] = now; else all.Add(now);
        }
        Show();
    }

    private void Show()
    {
        All = [.. all.Select(reaction =>
        {
            var seen = reaction.Nicks.Where(nick => !Hides(nick)).ToList();
            var (people, hidden) = (string.Join(", ", seen.Take(20)), (uint)(reaction.Nicks.Count - seen.Count));
            uint count = reaction.Count > hidden ? reaction.Count - hidden : reaction.Own ? 1u : 0;
            return new ReactionChip(reaction.Emoji, count, reaction.Own, people, texts.Format(reaction.Own ? "Reaction_AccessibleOwn" : "Reaction_Accessible", reaction.Emoji, count, people));
        }).Where(chip => chip.Count > 0)];
        Changed(string.Empty);
    }

    internal void Refresh() => Changed(nameof(CanReact));
}

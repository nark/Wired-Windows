using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>
/// The nicknames that complete what is being typed: a list opens after "@", and Tab completes a word. What completes, and with
/// what, is decided by the library, as in the other clients. Without any type of the screen: the field only has to follow it.
/// </summary>
public sealed class NickCompletion : Observable
{
    /// <summary>What is to be put in the field, in the place of what was typed, and where one goes on writing.</summary>
    public sealed record Change(int Start, int Length, string Text, int Cursor);

    private readonly IWiredBridge bridge;
    private readonly ITexts texts;
    private readonly Func<IReadOnlyList<string>> people;
    private string written = "";
    private int at, start;
    /// <summary>Where the "@" is of a list that was closed: it does not open again for the same word.</summary>
    private int? dismissed;

    internal NickCompletion(IWiredBridge bridge, ITexts texts, Func<IReadOnlyList<string>> people) => (this.bridge, this.texts, this.people) = (bridge, texts, people);

    public IReadOnlyList<string> Nicks { get; private set; } = [];
    public bool IsOpen => Nicks.Count > 0;
    public int Selected { get; private set; }
    /// <summary>For a screen reader: the keyboard stays in the text, not in the list.</summary>
    public string Spoken => IsOpen ? texts.Format("Nicks_Spoken", Nicks[Selected], Selected + 1, Nicks.Count) : "";

    /// <summary>The text changed, or the place in it.</summary>
    /// <param name="isAsked">By a press of Tab: a word without "@" is completed too.</param>
    /// <returns>True when there is something to choose.</returns>
    public bool Update(string text, int cursor, bool isAsked = false)
    {
        if (Look(text, cursor, isAsked) is not { } found) { Close(); return false; }
        (written, at, start) = (text, cursor, (int)found.Start);
        if (found.Nicks.SequenceEqual(Nicks)) return true;
        // The one that was chosen stays so while the list gets shorter; the first one gives way to a better one.
        var chosen = IsOpen && Selected > 0 ? found.Nicks.ToList().IndexOf(Nicks[Selected]) : 0;
        (Nicks, Selected) = (found.Nicks, Math.Max(0, chosen));
        Tell();
        return true;
    }

    private CompletionAnswer? Look(string text, int cursor, bool isAsked)
    {
        // Most of what is typed has no "@": nobody is asked for then.
        if (cursor < 0 || cursor > text.Length || !isAsked && text.LastIndexOf('@', Math.Max(0, cursor - 1), Math.Min(cursor, 80)) < 0) { dismissed = null; return null; }
        if (bridge.Complete(new(text, (uint)cursor, people(), isAsked)) is not { Nicks.Count: > 0 } found) { dismissed = null; return null; }
        if (!isAsked && dismissed == (int)found.Start) return null;
        dismissed = null;
        return found;
    }

    public void Move(int by)
    {
        if (!IsOpen) return;
        Selected = (Selected + by + Nicks.Count) % Nicks.Count;
        Tell();
    }

    /// <summary>Put away by the user: for this word, until they ask for it.</summary>
    public void Dismiss()
    {
        if (!IsOpen) return;
        dismissed = start;
        Close();
    }

    public void Close()
    {
        if (!IsOpen) return;
        (Nicks, Selected) = ([], 0);
        Tell();
    }

    /// <summary>Null when the text is no more the one it was made for.</summary>
    public Change? Choose(string text, int? index = null)
    {
        var chosen = index ?? Selected;
        if (chosen < 0 || chosen >= Nicks.Count || text != written) { Close(); return null; }
        var made = bridge.Complete(new(written, (uint)at, people(), true, Nicks[chosen]));
        Close();
        if (made is not { Text: { } whole, Cursor: { } cursor }) return null;
        var (from, length) = ((int)made.Start, (int)made.Length);
        return new(from, length, whole.Substring(from, whole.Length - (written.Length - length)), (int)cursor);
    }

    private void Tell() { foreach (var name in new[] { nameof(Nicks), nameof(IsOpen), nameof(Selected), nameof(Spoken) }) Changed(name); }
}

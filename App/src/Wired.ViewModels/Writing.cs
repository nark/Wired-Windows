namespace Wired.ViewModels;

/// <summary>The marks of a text, put around what is selected in the field.</summary>
public static class Writing
{
    /// <summary>What the text becomes, and what is selected then.</summary>
    public sealed record Written(string Text, int Start, int Length);

    /// <summary>Around the words that are selected; taken off when they are there already; around an example when there are none.</summary>
    public static Written Wrap(string text, int start, int length, string mark, string example)
    {
        (start, length) = Within(text, start, length);
        // Two words and the space after them: the space stays outside, or the marks do not count.
        while (length > 0 && char.IsWhiteSpace(text[start])) { start++; length--; }
        while (length > 0 && char.IsWhiteSpace(text[start + length - 1])) length--;
        if (length > 0 && start >= mark.Length && text[(start - mark.Length)..start] == mark && text[(start + length)..].StartsWith(mark, StringComparison.Ordinal) && !IsLonger(text, start, length, mark))
            return new(text.Remove(start + length, mark.Length).Remove(start - mark.Length, mark.Length), start - mark.Length, length);
        var inside = length > 0 ? text.Substring(start, length) : example;
        return new(text[..start] + mark + inside + mark + text[(start + length)..], start + mark.Length, inside.Length);
    }

    /// <summary>One star inside two is not italic.</summary>
    private static bool IsLonger(string text, int start, int length, string mark) =>
        mark.Length == 1 && start > 1 && text[start - 2] == mark[0] && start + length + 1 < text.Length && text[start + length + 1] == mark[0];

    /// <summary>With the address selected, to be written over.</summary>
    public static Written Link(string text, int start, int length, string example, bool isPicture = false)
    {
        (start, length) = Within(text, start, length);
        var name = length > 0 ? text.Substring(start, length) : example;
        // An address that is selected is the address.
        if (Uri.TryCreate(name.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https") return new($"{text[..start]}{(isPicture ? "!" : "")}[{example}]({name.Trim()}){text[(start + length)..]}", start + (isPicture ? 2 : 1), example.Length);
        var before = $"{(isPicture ? "!" : "")}[{name}](";
        return new($"{text[..start]}{before}https://){text[(start + length)..]}", start + before.Length, "https://".Length);
    }

    /// <summary>At the head of each line that is touched; taken off when all of them have it.</summary>
    public static Written Lines(string text, int start, int length, string mark)
    {
        (start, length) = Within(text, start, length);
        var from = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        var end = text.IndexOf('\n', Math.Max(from, start + length - (length > 0 ? 1 : 0)));
        if (end < 0) end = text.Length;
        var lines = text[from..end].Split('\n');
        var isThere = lines.All(line => line.StartsWith(mark, StringComparison.Ordinal));
        var made = string.Join('\n', lines.Select(line => isThere ? line[mark.Length..] : mark + line));
        return new(text[..from] + made + text[end..], from, made.Length);
    }

    private static (int Start, int Length) Within(string text, int start, int length) => (Math.Clamp(start, 0, text.Length), Math.Clamp(length, 0, text.Length - Math.Clamp(start, 0, text.Length)));
}

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Wired.ViewModels;

[Flags]
public enum TextStyle { Plain = 0, Bold = 1, Italic = 2, Strike = 4, Code = 8, Found = 16, Named = 32 }

/// <summary>A piece of a message, in one style. With a link, only to an address this program opens.</summary>
public sealed record TextPiece(string Text, TextStyle Style = TextStyle.Plain, Uri? Link = null);

/// <summary>A paragraph of a post, or lines quoted from another.</summary>
public sealed record TextBlockPart(bool IsQuote, IReadOnlyList<TextPiece> Pieces);

/// <summary>
/// The few marks people write in a chat: **bold**, *italic*, ~~struck~~, `code`, and addresses. What
/// is not one of them stays as it was typed: nothing a person wrote disappears.
/// </summary>
public static partial class MessageText
{
    /// <summary>Beyond, the text is shown as it is: looking for marks in it would hold the window.</summary>
    private const int LongestStyled = 16_000;

    private const string Address = @"(?:https?|wired3?)://[^\s<>""]+";

    [GeneratedRegex(@"```(?:[\w+-]*\n)?(?<block>.+?)```", RegexOptions.Singleline, 100)] private static partial Regex Fence();

    [GeneratedRegex(@"`(?<code>[^`\n]+)`|\[(?<title>[^\]\n]+)\]\((?<target>https?://[^\s)]+)\)|(?<url>" + Address + @")"
        + @"|\*\*(?=\S)(?<bold>.+?)(?<=\S)\*\*(?!\*)|~~(?=\S)(?<strike>.+?)(?<=\S)~~"
        + @"|(?<![\w*])\*(?=[^\s*])(?<italic>[^*\n]+?)(?<=[^\s*])\*(?![\w*])|(?<![\w_])_(?=[^\s_])(?<italic>[^_\n]+?)(?<=[^\s_])_(?![\w_])",
        RegexOptions.IgnoreCase, 100)]
    private static partial Regex Marks();

    public static IReadOnlyList<TextPiece> Pieces(string text)
    {
        if (text.Length > LongestStyled) return [new(text)];
        var pieces = new List<TextPiece>();
        try
        {
            var at = 0;
            foreach (Match fence in Fence().Matches(text))
            {
                Inline(text[at..fence.Index], TextStyle.Plain, 0, pieces);
                pieces.Add(new(fence.Groups["block"].Value.Trim('\n'), TextStyle.Code));
                at = fence.Index + fence.Length;
            }
            Inline(text[at..], TextStyle.Plain, 0, pieces);
        }
        catch (RegexMatchTimeoutException) { return [new(text)]; }
        return pieces.Count > 0 ? pieces : [new("")];
    }

    private static void Inline(string text, TextStyle style, int depth, List<TextPiece> pieces)
    {
        var at = 0;
        void Plain(int end) { if (end > at) pieces.Add(new(text[at..end], style)); }
        foreach (Match mark in Marks().Matches(text))
        {
            if (mark.Index < at) continue;
            var end = mark.Index + mark.Length;
            if (mark.Groups["url"].Success)
            {
                var url = WithoutTail(mark.Value);
                if (LinkTo(url) is not { } link) continue;
                Plain(mark.Index);
                pieces.Add(new(url, style, link));
                at = mark.Index + url.Length;
                continue;
            }
            Plain(mark.Index);
            if (mark.Groups["code"].Success) pieces.Add(new(mark.Groups["code"].Value, style | TextStyle.Code));
            else if (mark.Groups["target"].Success)
            {
                var (title, target) = (mark.Groups["title"].Value, mark.Groups["target"].Value);
                // A title that looks like an address could hide another one: the true one is shown.
                var isDisguise = title.Contains("://", StringComparison.Ordinal) || title.Contains("www.", StringComparison.OrdinalIgnoreCase) || HostLike().IsMatch(title);
                pieces.Add(new(isDisguise ? target : title, style, LinkTo(target)));
            }
            else
            {
                var (group, added) = mark.Groups["bold"].Success ? ("bold", TextStyle.Bold) : mark.Groups["strike"].Success ? ("strike", TextStyle.Strike) : ("italic", TextStyle.Italic);
                if (depth < 3) Inline(mark.Groups[group].Value, style | added, depth + 1, pieces);
                else pieces.Add(new(mark.Groups[group].Value, style | added));
            }
            at = end;
        }
        Plain(text.Length);
    }

    [GeneratedRegex(@"^[\w-]+(\.[\w-]+)+(/|$)", RegexOptions.None, 100)] private static partial Regex HostLike();

    /// <summary>The full stop of the sentence is not part of the address, nor a parenthesis opened before it.</summary>
    private static string WithoutTail(string url)
    {
        while (url.Length > 0)
        {
            var last = url[^1];
            if (".,;:!?'*_~…»".Contains(last, StringComparison.Ordinal)) url = url[..^1];
            else if (last == ')' && url.Count(letter => letter == ')') > url.Count(letter => letter == '(')) url = url[..^1];
            else break;
        }
        return url;
    }

    /// <summary>Null for what would open anything else than a page, a server, or what is shared on a server: a thread or a file, opened in Wired.</summary>
    public static Uri? LinkTo(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && (uri.Scheme is "http" or "https" or "wired" && uri.Host.Length > 0 || uri.Scheme == "wired3" && (InvitationLink.Is(address) || SharedLink.Parse(address) is not null)) ? uri : null;

    [GeneratedRegex(@"!?\[[^\]\n]*\]\(attachment://[^)\s]*\)[ \t]*\n?", RegexOptions.IgnoreCase, 100)] private static partial Regex Place();

    /// <summary>The places of the files alone, as they were written.</summary>
    /// <param name="kept">Those of these files, or of all of them.</param>
    public static string Places(string text, IReadOnlyCollection<string> kept) => string.Join('\n', Places(text).Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(line => kept.Any(id => line.Contains(id, StringComparison.OrdinalIgnoreCase))));

    public static string Places(string text)
    {
        if (!text.Contains("](attachment://", StringComparison.OrdinalIgnoreCase)) return "";
        try { return string.Join("\n\n", Place().Matches(text).Select(found => found.Value.Trim())); } catch (RegexMatchTimeoutException) { return ""; }
    }

    public static string WithoutPlaces(string text)
    {
        if (!text.Contains("](attachment://", StringComparison.OrdinalIgnoreCase)) return text;
        try { return Place().Replace(text, ""); } catch (RegexMatchTimeoutException) { return text; }
    }

    /// <summary>A post: its quotes apart from the rest.</summary>
    public static IReadOnlyList<TextBlockPart> Blocks(string text)
    {
        var blocks = new List<TextBlockPart>();
        var lines = new List<string>();
        var isQuote = false;
        void Flush()
        {
            var joined = string.Join('\n', lines).Trim('\n');
            if (joined.Length > 0) blocks.Add(new(isQuote, Pieces(joined)));
            lines.Clear();
        }
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var isQuoted = line.TrimStart().StartsWith('>');
            if (isQuoted != isQuote) { Flush(); isQuote = isQuoted; }
            lines.Add(isQuoted ? line.TrimStart()[1..].TrimStart(' ') : line);
        }
        Flush();
        return blocks;
    }

    /// <summary>The words that were looked for, shown where they are.</summary>
    public static IReadOnlyList<TextBlockPart> Mark(IReadOnlyList<TextBlockPart> blocks, string? words)
    {
        string[] wanted = [.. (words ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(word => word.Length > 1).Distinct(StringComparer.CurrentCultureIgnoreCase).OrderByDescending(word => word.Length).Take(8)];
        if (wanted.Length == 0) return blocks;
        IEnumerable<TextPiece> Split(TextPiece piece)
        {
            for (var at = 0; at < piece.Text.Length;)
            {
                var (next, length) = (piece.Text.Length, 0);
                foreach (var word in wanted) if (piece.Text.IndexOf(word, at, StringComparison.CurrentCultureIgnoreCase) is >= 0 and var found && found < next) (next, length) = (found, word.Length);
                if (next > at) yield return piece with { Text = piece.Text[at..next] };
                length = Math.Min(length, piece.Text.Length - next);
                if (length > 0) yield return piece with { Text = piece.Text.Substring(next, length), Style = piece.Style | TextStyle.Found };
                at = next + length;
            }
        }
        return [.. blocks.Select(block => block with { Pieces = [.. block.Pieces.SelectMany(Split)] })];
    }

    /// <summary>The name of the user, set off where the text holds it.</summary>
    /// <param name="find">Where a text names them.</param>
    public static IReadOnlyList<TextPiece> Name(IReadOnlyList<TextPiece> pieces, Func<string, IReadOnlyList<Wired.Bridge.TextPlace>> find)
    {
        IEnumerable<TextPiece> Split(TextPiece piece)
        {
            var at = 0;
            // An address is one thing, whatever is in it.
            foreach (var place in piece.Link is null ? find(piece.Text) : [])
            {
                var (start, end) = ((int)place.Start, (int)(place.Start + place.Length));
                if (start < at || end > piece.Text.Length) continue;
                if (start > at) yield return piece with { Text = piece.Text[at..start] };
                yield return piece with { Text = piece.Text[start..end], Style = piece.Style | TextStyle.Named };
                at = end;
            }
            if (at < piece.Text.Length || at == 0) yield return piece with { Text = piece.Text[at..] };
        }
        return [.. pieces.SelectMany(Split)];
    }

    /// <summary>The text of a post, each line marked as quoted, ready for an answer below.</summary>
    public static string Quoting(string text, string nick, DateTimeOffset time) =>
        $"> {nick} ({time.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)})\n" + string.Join('\n', text.Trim().ReplaceLineEndings("\n").Split('\n').Select(line => line.Length == 0 ? ">" : $"> {line}")) + "\n\n";

    /// <summary>One to three emoji and nothing else: they are shown large.</summary>
    public static bool IsShortEmoji(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length is 0 or > 40) return false;
        var elements = StringInfo.GetTextElementEnumerator(trimmed);
        var count = 0;
        while (elements.MoveNext()) if (++count > 3 || !IsEmoji(elements.GetTextElement())) return false;
        return true;
    }

    private static bool IsEmoji(string element)
    {
        var first = Rune.GetRuneAt(element, 0).Value;
        return first is >= 0x1F000 and <= 0x1FAFF || first is >= 0x2600 and <= 0x27BF || element.Contains('️', StringComparison.Ordinal) && first > 0x23 || element.Contains('⃣', StringComparison.Ordinal);
    }
}

using System.Collections.ObjectModel;

namespace Wired.ViewModels;

public enum WatchColor { Blue, Green, Yellow, Orange, Red, Pink, Purple, Gray }

/// <summary>A word to be told of, and the colour of the messages that hold it.</summary>
public sealed record WatchedWord(string Word, WatchColor Color = WatchColor.Blue)
{
    /// <summary>As a word of its own: "ail" is not in "travail".</summary>
    internal bool IsIn(string text)
    {
        if (Word.Length < 2) return false;
        for (var at = 0; (at = text.IndexOf(Word, at, StringComparison.CurrentCultureIgnoreCase)) >= 0; at++)
        {
            var end = at + Word.Length;
            if ((at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (end >= text.Length || !char.IsLetterOrDigit(text[end]))) return true;
        }
        return false;
    }
}

/// <summary>What is typed for a face, and what is sent instead.</summary>
public sealed record Smiley(string Sign, string Emoji);

/// <summary>What names the user: neither the colour of what is not read, nor that of an error, nor one of the watched words alone.</summary>
public static class MentionTint
{
    /// <summary>Under a white "@".</summary>
    public static Rgb Fill { get; } = new Shade(0.56, 0.15, 48).Readable([Rgb.White], 4.6, isDarker: true);
    public static Themed Ground { get; } = new(new Shade(0.955, 0.03, 60).Rgb, new Shade(0.31, 0.045, 55).Rgb);
    /// <summary>Behind the name, in the text.</summary>
    public static Themed Strong { get; } = new(new Shade(0.87, 0.085, 65).Rgb, new Shade(0.43, 0.085, 55).Rgb);
    public static Themed Edge { get; } = new(new Shade(0.60, 0.15, 48).Rgb, new Shade(0.74, 0.13, 55).Rgb);
}

/// <summary>The colours of the messages that hold a watched word: a soft ground, on which the text stays easy to read, and a strong edge.</summary>
public static class WatchTint
{
    private static readonly (double Hue, double Strength)[] Hues = [(255, 1), (145, 1), (95, 1), (60, 1), (27, 1), (350, 1), (305, 1), (0, 0)];
    public static IReadOnlyList<Themed> Grounds { get; } = [.. Hues.Select(hue => new Themed(new Shade(0.92, 0.06 * hue.Strength, hue.Hue).Rgb, new Shade(0.34, 0.06 * hue.Strength, hue.Hue).Rgb))];
    public static IReadOnlyList<Themed> Edges { get; } = [.. Hues.Select(hue => new Themed(new Shade(0.55, 0.15 * hue.Strength, hue.Hue).Rgb, new Shade(0.75, 0.13 * hue.Strength, hue.Hue).Rgb))];
}

/// <summary>A line of a table of the settings, which counts as soon as it is complete.</summary>
public abstract class TableRow(Action changed) : Observable
{
    protected void Put<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null) { if (Set(ref field, value, name)) changed(); }
}

public sealed class WatchedRow : TableRow
{
    private string word;
    private WatchColor color;
    internal WatchedRow(WatchedWord told, Action changed) : base(changed) => (word, color) = (told.Word, told.Color);
    public string Word { get => word; set => Put(ref word, value); }
    public WatchColor Color { get => color; set => Put(ref color, value); }
}

public sealed class SmileyRow : TableRow
{
    private string sign, emoji;
    internal SmileyRow(Smiley told, Action changed) : base(changed) => (sign, emoji) = (told.Sign, told.Emoji);
    public string Sign { get => sign; set => Put(ref sign, value); }
    public string Emoji { get => emoji; set => Put(ref emoji, value); }
}

/// <summary>The words one watches, being changed. A line without a word is not kept.</summary>
public sealed class WatchedTable(AppModel app)
{
    private const int Most = 100;
    public ObservableCollection<WatchedRow> Rows { get; } = [];
    public bool CanAdd => Rows.Count < Most;

    public WatchedTable Read() { Rows.Clear(); foreach (var word in app.Preferences.WatchedWords) Rows.Add(new(word, Write)); return this; }
    /// <summary>With the next colour, so that two words do not look alike.</summary>
    public WatchedRow Add()
    {
        var row = new WatchedRow(new("", (WatchColor)(Rows.Count % Enum.GetValues<WatchColor>().Length)), Write);
        Rows.Add(row);
        return row;
    }
    public void Remove(WatchedRow row) { Rows.Remove(row); Write(); }
    private void Write() => app.Preferences = app.Preferences with { WatchedWords = [.. Rows.Select(row => new WatchedWord(row.Word.Trim(), row.Color)).Where(word => word.Word.Length > 0).DistinctBy(word => word.Word, StringComparer.CurrentCultureIgnoreCase)] };
}

/// <summary>The signs that become emojis, being changed.</summary>
public sealed class SmileyTable(AppModel app) : Observable
{
    private const int Most = 200;
    public ObservableCollection<SmileyRow> Rows { get; } = [];
    public bool CanAdd => Rows.Count < Most;
    /// <summary>Something was changed: the first ones can be had again.</summary>
    public bool IsChanged => app.Preferences.Smileys is not null;

    public SmileyTable Read() { Rows.Clear(); foreach (var smiley in app.Preferences.Smileys ?? Smileys.Usual) Rows.Add(new(smiley, Write)); Changed(nameof(IsChanged)); return this; }
    public SmileyRow Add() { var row = new SmileyRow(new("", ""), Write); Rows.Add(row); return row; }
    public void Remove(SmileyRow row) { Rows.Remove(row); Write(); }
    public void BackToUsual() { app.Preferences = app.Preferences with { Smileys = null }; Read(); }

    /// <summary>The key of a text on what is wrong with a line, or null.</summary>
    public string? Problem(SmileyRow row)
    {
        var sign = row.Sign.Trim();
        return sign.Any(char.IsWhiteSpace) ? "Smiley_NoSpace" : sign.StartsWith('/') || sign.Contains('`', StringComparison.Ordinal) ? "Smiley_NotThis" : sign.Length > 0 && Rows.Any(other => other != row && Rows.IndexOf(other) < Rows.IndexOf(row) && other.Sign.Trim() == sign) ? "Smiley_Twice" : null;
    }

    private void Write()
    {
        Smiley[] now = [.. Rows.Where(row => Problem(row) is null).Select(row => new Smiley(row.Sign.Trim(), row.Emoji.Trim())).Where(smiley => smiley.Sign.Length > 0 && smiley.Emoji.Length > 0)];
        app.Preferences = app.Preferences with { Smileys = now.SequenceEqual(Smileys.Usual) ? null : now };
        Changed(nameof(IsChanged));
    }
}

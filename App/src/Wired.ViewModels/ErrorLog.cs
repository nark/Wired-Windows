using System.Text.Json;
using System.Text.Json.Serialization;
using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>Something that did not work, as it was said to the user.</summary>
public sealed record ErrorEntry(long Time, string Server, string Text);

[JsonSerializable(typeof(List<ErrorEntry>))]
internal sealed partial class ErrorJson : JsonSerializerContext;

/// <summary>A line of the window of the errors.</summary>
public sealed class ErrorLine(ErrorEntry entry, bool isKept = true)
{
    /// <summary>False for a server one only passes by: its name is not written.</summary>
    internal bool IsKept => isKept;
    internal ErrorEntry Entry => entry;
    public string Time => DateTimeOffset.FromUnixTimeMilliseconds(entry.Time).ToLocalTime().ToString("G", System.Globalization.CultureInfo.CurrentCulture);
    public string Server => entry.Server;
    public bool HasServer => entry.Server.Length > 0;
    public string Text => entry.Text;
    public override string ToString() => $"{Time}, {(HasServer ? Server + ", " : "")}{Text}";
}

/// <summary>
/// What did not work, with its date and its server: a message at the top of the window goes away. Kept a month on this
/// computer, closed for this Windows account since it names servers. The log of the faults of the program is another thing, and holds no name.
/// </summary>
public sealed class ErrorLog : Observable, IDisposable
{
    private const int Most = 500;
    private const string Purpose = "errors";
    private static readonly TimeSpan Kept = TimeSpan.FromDays(30), Pause = TimeSpan.FromSeconds(5);
    private readonly ITexts texts;
    private readonly IInterfaceThread thread;
    private readonly TimeProvider clock;
    private readonly List<ErrorLine> all = [];
    private readonly Lock writing = new();
    private (string Path, ISealer Sealer)? place;
    private bool isComing;

    internal ErrorLog(ITexts texts, IInterfaceThread thread, TimeProvider clock) => (this.texts, this.thread, this.clock) = (texts, thread, clock);

    /// <summary>The last on top.</summary>
    public LongList<ErrorLine> Shown { get; } = [];
    public bool HasAny => all.Count > 0;
    public string Search { get; set { if (Set(ref field, value)) Show(); } } = "";
    /// <summary>What stands in the place of the list.</summary>
    public string? Text => Shown.Count > 0 ? null : all.Count == 0 ? texts["Errors_None"] : texts.Format("Filter_Hides", Search.Trim(), all.Count);

    /// <summary>From now on also on the disk, with what was there.</summary>
    public void Keep(string path, ISealer sealer)
    {
        place = (path, sealer);
        try
        {
            if (!File.Exists(path) || sealer.Open(Purpose, File.ReadAllBytes(path)) is not { } json) return;
            var oldest = (clock.GetUtcNow() - Kept).ToUnixTimeMilliseconds();
            all.AddRange((JsonSerializer.Deserialize(json, ErrorJson.Default.ListErrorEntry) ?? []).Where(entry => entry is { Server: not null, Text: not null } && entry.Time > oldest).Take(Most - all.Count).Select(entry => new ErrorLine(entry)));
        }
        // It only tells of the past: nothing is lost by beginning again.
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { }
        Show();
    }

    internal void Add(string server, string text, bool isKept = true)
    {
        var now = clock.GetUtcNow().ToUnixTimeMilliseconds();
        // Said twice for one cause, or again at each try.
        if (text.Length == 0 || all.Take(5).Any(line => line.Entry.Server == server && line.Entry.Text == text && now - line.Entry.Time < 1_000)) return;
        var line = new ErrorLine(new(now, server, text), isKept);
        all.Insert(0, line);
        if (Fits(line)) Shown.Insert(0, line);
        if (all.Count > Most) { if (Shown.Count > 0 && Shown[^1] == all[^1]) Shown.RemoveAt(Shown.Count - 1); all.RemoveAt(all.Count - 1); }
        Told();
        if (isKept) SaveSoon();
    }

    public void Clear()
    {
        all.Clear();
        Show();
        SaveSoon();
    }

    private bool Fits(ErrorLine line) => Search.Trim() is var wanted && (wanted.Length == 0 || line.ToString().Contains(wanted, StringComparison.CurrentCultureIgnoreCase));
    private void Show() { Shown.Become([.. all.Where(Fits)]); Told(); }
    private void Told() { Changed(nameof(HasAny)); Changed(nameof(Text)); }

    private void SaveSoon()
    {
        if (isComing || place is null) return;
        isComing = true;
        thread.PostAfter(Pause, () =>
        {
            if (!isComing) return;
            isComing = false;
            List<ErrorEntry> now = [.. all.Where(line => line.IsKept).Select(line => line.Entry)];
            thread.Aside(() => Save(now), () => { });
        });
    }

    private void Save(List<ErrorEntry> entries)
    {
        if (place is not { } where) return;
        lock (writing)
        {
            try
            {
                if (entries.Count == 0) { File.Delete(where.Path); return; }
                if (where.Sealer.Seal(Purpose, JsonSerializer.SerializeToUtf8Bytes(entries, ErrorJson.Default.ListErrorEntry)) is not { } closed) return;
                Directory.CreateDirectory(Path.GetDirectoryName(where.Path)!);
                File.WriteAllBytes(where.Path + ".new", closed);
                File.Move(where.Path + ".new", where.Path, overwrite: true);
            }
            // To tell it would make another error to keep.
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The program ends: what waited is written.</summary>
    public void Dispose()
    {
        if (!isComing) return;
        isComing = false;
        Save([.. all.Where(line => line.IsKept).Select(line => line.Entry)]);
    }
}

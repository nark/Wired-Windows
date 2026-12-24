using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wired.Bridge;

namespace Wired.ViewModels;

public sealed record StoredMessage(string Id, string Nick, string Text, bool Own, long Time, bool Offline, bool Readable, IReadOnlyList<Attachment> Attachments);

/// <summary>A conversation as it is kept. The number of the person is not: the server gives another one at each session.</summary>
public sealed record StoredConversation(string Id, string Nick, string? Login, int Unread, IReadOnlyList<StoredMessage> Messages);

/// <summary>Which threads were read. As on the Mac, a server where one comes for the first time has everything to read.</summary>
/// <param name="Threads">When the last thing read in each was written; see BoardsModel.IsUnread.</param>
/// <param name="Last">Which it was: the number of the last reply, or of the thread when it had none. Absent from the files of the first versions.</param>
public sealed record ReadMarks(long Since, Dictionary<string, long> Threads, Dictionary<string, string>? Last = null);

/// <summary>A transfer as it was asked, and where it was.</summary>
/// <param name="From">The path on the server of what comes; the file of this computer that goes.</param>
/// <param name="To">The folder, of the other side.</param>
public sealed record KeptTransfer(string From, string To, bool IsFolder, bool IsPaused, TransferEvent Told);

/// <summary>What stays on this computer of the private messages and of the boards.</summary>
public interface IHistoryStore
{
    /// <summary>Not to be written to by the thread of the interface.</summary>
    bool MayBeSlow => false;
    IReadOnlyList<StoredConversation> Conversations(Guid server);
    /// <summary>True once it is on the disk for good.</summary>
    bool Save(Guid server, StoredConversation conversation);
    void Remove(Guid server, string conversation);
    ReadMarks? Marks(Guid server);
    void SaveMarks(Guid server, ReadMarks marks);
    void Forget(Guid server);
    /// <summary>What was coming and going, to go on with it another day.</summary>
    IReadOnlyList<KeptTransfer> Transfers(Guid server);
    void SaveTransfers(Guid server, IReadOnlyList<KeptTransfer> transfers);
    // The public chats, when the user keeps them.
    IReadOnlyList<DateOnly> ChatDays(Guid server, string chat);
    IReadOnlyList<KeptLine> ChatDay(Guid server, string chat, DateOnly day);
    void SaveChatDay(Guid server, string chat, DateOnly day, IReadOnlyList<KeptLine> lines);
    /// <summary>Of all the servers.</summary>
    void ForgetChats();
}

[JsonSerializable(typeof(StoredConversation))]
[JsonSerializable(typeof(ReadMarks))]
[JsonSerializable(typeof(List<KeptTransfer>))]
internal sealed partial class HistoryJson : JsonSerializerContext;

/// <summary>
/// One folder per server, one file per conversation, closed for this Windows account: a copy of the
/// disk does not give the private messages. The names of the files say nothing either.
/// </summary>
public sealed class HistoryFiles(string folder, ISealer sealer) : IHistoryStore
{
    public bool MayBeSlow => true;
    private string Of(Guid server) => Path.Combine(folder, server.ToString("N"));
    private static string Purpose(Guid server) => $"history:{server:N}";
    private string FileOf(Guid server, string conversation) =>
        Path.Combine(Of(server), Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(conversation)), 0, 16) + ".conversation");
    private string MarksOf(Guid server) => Path.Combine(Of(server), "threads.json");

    public IReadOnlyList<StoredConversation> Conversations(Guid server)
    {
        if (!Directory.Exists(Of(server))) return [];
        var found = new List<StoredConversation>();
        foreach (var path in Directory.EnumerateFiles(Of(server), "*.conversation"))
        {
            try
            {
                // One that does not open stays where it is: it may be another account's, or open another day.
                if (sealer.Open(Purpose(server), File.ReadAllBytes(path)) is { } json && JsonSerializer.Deserialize(json, HistoryJson.Default.StoredConversation) is { Id: not null, Messages: not null } stored)
                    found.Add(stored with { Nick = stored.Nick ?? "", Messages = [.. stored.Messages.Where(message => message is { Id: not null, Text: not null }).Select(message => message with { Nick = message.Nick ?? "", Attachments = message.Attachments ?? [] })] });
            }
            catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { }
        }
        return found;
    }

    public bool Save(Guid server, StoredConversation conversation)
    {
        if (sealer.Seal(Purpose(server), JsonSerializer.SerializeToUtf8Bytes(conversation, HistoryJson.Default.StoredConversation)) is not { } closed) return false;
        return Write(FileOf(server, conversation.Id), closed);
    }

    private static bool Write(string path, byte[] content)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + ".new";
            using (var file = new FileStream(temporary, FileMode.Create, FileAccess.Write))
            {
                file.Write(content);
                // The server deletes its copy of a message once told that it is saved.
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    public void Remove(Guid server, string conversation)
    {
        try { File.Delete(FileOf(server, conversation)); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    public ReadMarks? Marks(Guid server)
    {
        try
        {
            return File.Exists(MarksOf(server)) && JsonSerializer.Deserialize(File.ReadAllBytes(MarksOf(server)), HistoryJson.Default.ReadMarks) is { Threads: not null } marks ? marks : null;
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    public void SaveMarks(Guid server, ReadMarks marks) => Write(MarksOf(server), JsonSerializer.SerializeToUtf8Bytes(marks, HistoryJson.Default.ReadMarks));

    private string TransfersOf(Guid server) => Path.Combine(Of(server), "transfers.sealed");

    public IReadOnlyList<KeptTransfer> Transfers(Guid server)
    {
        try
        {
            return File.Exists(TransfersOf(server)) && sealer.Open(Purpose(server), File.ReadAllBytes(TransfersOf(server))) is { } json
                ? [.. (JsonSerializer.Deserialize(json, HistoryJson.Default.ListKeptTransfer) ?? []).Where(kept => kept is { From: not null, To: not null, Told: { Name: not null, State: not null, LocalPath: not null, RemotePath: not null } })] : [];
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { return []; }
    }

    public void SaveTransfers(Guid server, IReadOnlyList<KeptTransfer> transfers)
    {
        if (transfers.Count == 0) { try { File.Delete(TransfersOf(server)); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { } return; }
        if (sealer.Seal(Purpose(server), JsonSerializer.SerializeToUtf8Bytes([.. transfers], HistoryJson.Default.ListKeptTransfer)) is { } closed) Write(TransfersOf(server), closed);
    }

    private string ChatFolder(Guid server, string chat) => Path.Combine(Of(server), "chats", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(chat)), 0, 8));
    private static string NameOf(DateOnly day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    public IReadOnlyList<DateOnly> ChatDays(Guid server, string chat)
    {
        try
        {
            var folder = ChatFolder(server, chat);
            if (!Directory.Exists(folder)) return [];
            return [.. Directory.EnumerateFiles(folder, "*.day").Select(path => DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(path), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day) ? day : (DateOnly?)null)
                .OfType<DateOnly>()];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
    }

    public IReadOnlyList<KeptLine> ChatDay(Guid server, string chat, DateOnly day)
    {
        try
        {
            var path = Path.Combine(ChatFolder(server, chat), NameOf(day) + ".day");
            return File.Exists(path) && sealer.Open(Purpose(server), File.ReadAllBytes(path)) is { } json ? [.. (JsonSerializer.Deserialize(json, KeptJson.Default.ListKeptLine) ?? []).Where(line => line is { Text: not null, Nick: not null })] : [];
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { return []; }
    }

    public void SaveChatDay(Guid server, string chat, DateOnly day, IReadOnlyList<KeptLine> lines)
    {
        if (sealer.Seal(Purpose(server), JsonSerializer.SerializeToUtf8Bytes([.. lines], KeptJson.Default.ListKeptLine)) is { } closed) Write(Path.Combine(ChatFolder(server, chat), NameOf(day) + ".day"), closed);
    }

    public void ForgetChats()
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var server in Directory.EnumerateDirectories(folder)) if (Path.Combine(server, "chats") is var chats && Directory.Exists(chats)) Directory.Delete(chats, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    public void Forget(Guid server)
    {
        try { if (Directory.Exists(Of(server))) Directory.Delete(Of(server), recursive: true); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}

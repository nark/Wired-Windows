using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>
/// The history, for the thread of the interface: what is written goes to the disk behind it, in order,
/// since a disk that is slow or busy may take seconds. Of the same thing, only the last state is written.
/// What is read waits for what was still to be written.
/// </summary>
internal sealed class HistoryKeeper(IHistoryStore store, IInterfaceThread thread, Action<Exception>? fault = null) : IDisposable
{
    private sealed class Write(Func<bool> work)
    {
        public Func<bool> Work = work;
        public List<Action<bool>> Then { get; } = [];
    }

    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(20);
    private readonly Lock guard = new();
    private readonly Queue<Write> waiting = [];
    /// <summary>Those whose content may still be replaced by a newer one.</summary>
    private readonly Dictionary<string, Write> latest = [];
    private bool isOver;
    private readonly ManualResetEventSlim isDone = new(true);

    private void Put(string? name, Func<bool> work, Action<bool>? then = null)
    {
        if (!store.MayBeSlow) { var isWritten = work(); then?.Invoke(isWritten); return; }
        lock (guard)
        {
            if (name is not null && latest.TryGetValue(name, out var write)) write.Work = work;
            else
            {
                // What removes something must stay between what came before it and what comes after.
                if (name is null) latest.Clear();
                waiting.Enqueue(write = new(work));
                if (name is not null) latest[name] = write;
            }
            if (then is not null) write.Then.Add(then);
            if (!isDone.IsSet) return;
            isDone.Reset();
        }
        Task.Run(Work);
    }

    private void Work()
    {
        while (true)
        {
            Write write;
            lock (guard)
            {
                if (!waiting.TryDequeue(out write!)) { isDone.Set(); return; }
                foreach (var name in latest.Where(known => known.Value == write).Select(known => known.Key).ToList()) latest.Remove(name);
            }
            // The stores tell a refusal of the disk by themselves. Anything else must not stop what follows.
            bool isWritten;
#pragma warning disable CA1031 // As it says.
            try { isWritten = write.Work(); } catch (Exception error) { isWritten = false; fault?.Invoke(error); }
#pragma warning restore CA1031
            if (write.Then.Count > 0) thread.Post(() => { if (!isOver) foreach (var then in write.Then) then(isWritten); });
        }
    }

    private void Finish() => isDone.Wait(Longest);

    /// <summary>Servers one only passes by: nothing of them is written, as long as they are not kept.</summary>
    private readonly HashSet<Guid> passing = [];
    public void PassBy(Guid server) => passing.Add(server);
    public void Keep(Guid server) => passing.Remove(server);

    public IReadOnlyList<StoredConversation> Conversations(Guid server) { Finish(); return store.Conversations(server); }
    public ReadMarks? Marks(Guid server) { Finish(); return store.Marks(server); }
    public IReadOnlyList<KeptTransfer> Transfers(Guid server) { Finish(); return store.Transfers(server); }
    public void SaveTransfers(Guid server, IReadOnlyList<KeptTransfer> transfers) { if (!passing.Contains(server)) Put($"{server} transfers", () => { store.SaveTransfers(server, transfers); return true; }); }
    public IReadOnlyList<DateOnly> ChatDays(Guid server, string chat) => store.ChatDays(server, chat);
    public IReadOnlyList<KeptLine> ChatDay(Guid server, string chat, DateOnly day) { Finish(); return store.ChatDay(server, chat, day); }

    /// <param name="then">Told whether it is on the disk for good.</param>
    public void Save(Guid server, StoredConversation conversation, Action<bool>? then = null)
    {
        // Not told as saved: the server keeps what was left for the user.
        if (passing.Contains(server)) return;
        var kept = conversation with { Messages = [.. conversation.Messages] };
        Put($"{server} {conversation.Id}", () => store.Save(server, kept), then);
    }

    public void SaveMarks(Guid server, ReadMarks marks)
    {
        if (passing.Contains(server)) return;
        var kept = marks with { Threads = new(marks.Threads), Last = marks.Last is { } last ? new(last) : null };
        Put($"{server}", () => { store.SaveMarks(server, kept); return true; });
    }

    public void SaveChatDay(Guid server, string chat, DateOnly day, IReadOnlyList<KeptLine> lines)
    {
        if (passing.Contains(server)) return;
        KeptLine[] kept = [.. lines];
        Put($"{server} {chat} {day.DayNumber}", () => { store.SaveChatDay(server, chat, day, kept); return true; });
    }

    public void Remove(Guid server, string conversation) => Put(null, () => { store.Remove(server, conversation); return true; });
    public void Forget(Guid server) => Put(null, () => { store.Forget(server); return true; });
    public void ForgetChats() => Put(null, () => { store.ForgetChats(); return true; });

    /// <summary>The program ends: what it said it keeps is written first.</summary>
    public void Dispose()
    {
        isOver = true;
        Finish();
    }
}

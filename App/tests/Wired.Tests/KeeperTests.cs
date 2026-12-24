using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>What is kept, when the disk takes its time.</summary>
internal sealed class HistoryKeeperTests
{
    /// <summary>A disk that writes only when the gate is open.</summary>
    private sealed class SlowDisk : IHistoryStore
    {
        public ManualResetEventSlim Gate { get; } = new(false);
        public List<string> Done { get; } = [];
        public bool IsFull;
        private bool Do(string what) { Gate.Wait(5_000); lock (Done) Done.Add(what); return !IsFull; }

        public bool MayBeSlow => true;
        public IReadOnlyList<StoredConversation> Conversations(Guid server) { lock (Done) Done.Add("read"); return []; }
        public bool Save(Guid server, StoredConversation conversation) => Do($"{conversation.Id}:{conversation.Messages.Count}");
        public void Remove(Guid server, string conversation) => Do($"-{conversation}");
        public ReadMarks? Marks(Guid server) => null;
        public void SaveMarks(Guid server, ReadMarks marks) => Do($"marks:{marks.Threads.Count}");
        public void Forget(Guid server) => Do("forget");
        public IReadOnlyList<DateOnly> ChatDays(Guid server, string chat) => [];
        public IReadOnlyList<KeptLine> ChatDay(Guid server, string chat, DateOnly day) => [];
        public void SaveChatDay(Guid server, string chat, DateOnly day, IReadOnlyList<KeptLine> lines) => Do($"day:{lines.Count}");
        public void ForgetChats() => Do("forget chats");
        public IReadOnlyList<KeptTransfer> Transfers(Guid server) => [];
        public void SaveTransfers(Guid server, IReadOnlyList<KeptTransfer> transfers) { }
        public string All { get { lock (Done) return string.Join(' ', Done); } }
    }

    private static StoredMessage Message(int number) => new($"m{number}", "Bob", "x", false, number, false, true, []);

    public void ASlowDiskHoldsNobody()
    {
        var (disk, server, told) = (new SlowDisk(), Guid.NewGuid(), new List<bool>());
        using var thread = new TrialThread();
        var keeper = new HistoryKeeper(disk, thread);
        var messages = new List<StoredMessage>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var number = 0; number < 100; number++) { messages.Add(Message(number)); keeper.Save(server, new("a", "Bob", "bob", 0, messages), told.Add); }
        keeper.Save(server, new("b", "Zoé", "zoe", 0, messages));
        messages.Clear();
        Check.That(watch.ElapsedMilliseconds < 1_000 && told.Count == 0, "nothing waits, and nothing is said to be kept that is not");
        disk.Gate.Set();
        keeper.Conversations(server);
        // The first may have been on its way already; the last state is there, with what it held when it was given.
        Check.That(disk.All is "a:100 b:100 read" or "a:1 a:100 b:100 read", disk.All);
        thread.Ask(() => 0);
        Check.That(told.Count == 100 && told.TrueForAll(isKept => isKept), "each one is told");
        disk.IsFull = true;
        keeper.Save(server, new("a", "Bob", "bob", 0, []), told.Add);
        keeper.Conversations(server);
        thread.Ask(() => 0);
        Check.That(!told[^1], "a refusal of the disk is told");
    }

    public void WhatIsRemovedStaysRemoved()
    {
        var (disk, server) = (new SlowDisk(), Guid.NewGuid());
        using var thread = new TrialThread();
        var keeper = new HistoryKeeper(disk, thread);
        keeper.Save(server, new("z", "", null, 0, []));
        keeper.Save(server, new("a", "", null, 0, []));
        keeper.Remove(server, "a");
        keeper.Save(server, new("a", "", null, 0, [Message(1)]));
        keeper.Save(server, new("a", "", null, 0, [Message(1), Message(2)]));
        disk.Gate.Set();
        keeper.Dispose();
        Check.Same("z:0 a:0 -a a:2", disk.All);
    }
}

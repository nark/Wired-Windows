using System.Diagnostics;
using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>The longest lists the bridge lets through. The times are far above what is measured: they catch what grows with the square of the length, not a slow computer.</summary>
internal sealed class LengthTests
{
    private static void Within(double seconds, string what, Action action)
    {
        GC.Collect();
        var (before, watch) = (GC.GetTotalMemory(true), Stopwatch.StartNew());
        action();
        watch.Stop();
        var memory = (GC.GetTotalMemory(true) - before) / 1_048_576.0;
        Console.WriteLine($"measure {what}: {watch.ElapsedMilliseconds} ms, {memory:0.0} MB");
        Check.That(watch.Elapsed.TotalSeconds < seconds, $"{what}: {watch.Elapsed.TotalSeconds:0.0} s");
    }

    public void AFolderOfAHundredThousandFiles()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Server.Section = Section.Files;
        var files = stage.Server.Files;
        var entries = Enumerable.Range(0, 100_000).Select(index => new FileEntry($"/Fichier {index * 7919 % 100_000}.txt", $"Fichier {index * 7919 % 100_000}.txt", "file", 10, 0, true, true, 1_000)).ToList();
        void Tell() { for (var at = 0; at < entries.Count; at += 250) stage.Tell(new FilesEvent("/", entries.GetRange(at, 250), at == 0, at + 250 >= entries.Count, false)); }
        Within(5, "100 000 files", Tell);
        Check.That(files.Entries.Count == 100_000 && files.Entries[2].Name == "Fichier 2.txt");
        Within(5, "100 000 files, again", Tell);
    }

    public void AChatOfFiveThousandPeople()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        var people = Enumerable.Range(10, 5_000).Select(index => new Person((uint)index, $"Personne {index * 7919 % 5_000}", "", false, 0)).ToList();
        Within(3, "5 000 people", () => stage.Tell(new ChatPeopleEvent(1, people)));
        // A server that restarts sees them all leave, then come.
        Within(5, "2 000 who leave and come back", () =>
        {
            foreach (var person in people.Take(2_000)) stage.Tell(new ChatPersonEvent(1, "left", person, false));
            foreach (var person in people.Take(2_000)) stage.Tell(new ChatPersonEvent(1, "joined", person, false));
        });
        Check.Same(5_000, chat.People.Count);
        Check.That(chat.Transcript.Lines.Count < 10, "two lines, not four thousand");
    }

    public void ADayOfABusyChat()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        Within(8, "50 000 messages", () => { for (var index = 0; index < 50_000; index++) stage.Tell(Stage.Said($"message {index}, avec un https://example.org/{index}", time: index) with { Message = $"m{index}" }); });
        Check.That(chat.Transcript.Lines.Count <= Transcript.Maximum * 1.2, $"{chat.Transcript.Lines.Count}");
    }

    public void ABoardOfTwentyThousandThreads()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Server.Section = Section.Boards;
        var boards = stage.Server.Boards;
        stage.Tell(new BoardsEvent([new("News", true, true)]));
        boards.SelectedBoard = boards.Boards[0];
        var threads = Enumerable.Range(0, 20_000).Select(index => new ThreadSummary($"t{index}", "News", $"Sujet {index}", "Bob", false, 3, index, index + 5)).ToList();
        Within(5, "20 000 threads", () => { for (var at = 0; at < threads.Count; at += 250) stage.Tell(new ThreadsEvent("News", threads.GetRange(at, 250), at == 0, at + 250 >= threads.Count, false)); });
        Within(5, "100 replies in this board", () => { for (var index = 0; index < 100; index++) stage.Tell(new ThreadChangedEvent("replied", $"t{index * 37}", "News", null, "Bob", 4)); });
        boards.SelectedThread = boards.Threads[0];
        var posts = Enumerable.Range(0, 10_000).Select(index => new Post($"p{index}", "Bob", $"Réponse {index}\n> citation", false, index, [])).ToList();
        Within(8, "10 000 posts", () => { for (var at = 0; at < posts.Count; at += 250) stage.Tell(new ThreadPostsEvent(boards.SelectedThread!.Id, posts.GetRange(at, 250), at == 0, at + 250 >= posts.Count, false)); });
        Within(8, "10 000 posts, again after a reply", () => { for (var at = 0; at < posts.Count; at += 250) stage.Tell(new ThreadPostsEvent(boards.SelectedThread!.Id, posts.GetRange(at, 250), at == 0, at + 250 >= posts.Count, false)); });
    }

    public void ALongPrivateConversation()
    {
        using var stage = new Stage();
        stage.Online();
        Within(8, "3 000 private messages", () => { for (var index = 0; index < 3_000; index++) stage.Tell(new ConversationMessageEvent("c", $"m{index}", "Bob", $"message {index}", false, 1_766_000_000_000 + index, false, false, true, [])); });
        Check.That(stage.Server.Messages.All.Single().Transcript.Lines.Count <= Transcript.Maximum * 1.2);
    }
}

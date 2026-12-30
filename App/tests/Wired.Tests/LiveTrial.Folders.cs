using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

/// <summary>The part of "live6" about the folders: "/Plans" of The Workshop, with a folder inside, a small text and a large file, is shared.</summary>
internal sealed partial class LiveTrial
{
    private const string Theirs = "The Workshop";
    private static FileModel? Root(ServerModel server) => server.Files.Columns.Count > 0 ? server.Files.Columns[0].Entries.FirstOrDefault(file => file.IsShareRoot) : null;

    private bool Goes(Person person, string path, Func<FilesModel, bool> isThere) { person.Do(server => server.Files.Go(path)); return person.Wait(server => server.Files.Path == path && isThere(server.Files)); }

    private void TryFolders(Person workshop, Person garden, Person guest, Action<string?> refused)
    {
        foreach (var person in new[] { workshop, garden, guest }) person.Do(server => { server.Files.Layout = FilesLayout.Columns; server.Section = Section.Files; });
        Say(workshop.Wait(server => server.Files.Entries.Any(file => file.Name == "Plans")), "the files are there");
        ShareDraft? draft = null;
        string? wrong = null;
        void Ask(string name) { (draft, wrong) = (null, null); workshop.Do(server => server.Files.Share(server.Files.Entries.First(file => file.Name == name), (found, problem) => (draft, wrong) = (found, problem))); workshop.Wait(_ => draft is not null || wrong is not null); }
        workshop.Do(server => server.Files.Create("Letters", refused, "dropbox"));
        // A new folder is opened at once.
        workshop.Wait(server => server.Files.Path == "/Letters" || server.Files.Entries.Any(file => file.Name == "Letters"));
        Goes(workshop, "/", files => files.Shelf.IsLoaded);
        if (workshop.Wait(server => server.Files.Entries.Any(file => file.Name == "Letters")))
        {
            Ask("Letters");
            Say(draft is { HasPrivate: true }, $"a folder closed to others: {wrong ?? draft?.PrivateText}");
            Ask("DropBox");
            Say(draft is null && wrong == "Linked_NoDropBox", $"a drop box: {wrong ?? draft?.PrivateText}");
        }
        else Say(false, "a folder with rights is made");
        Ask("Plans");
        Say(draft is { HasWriting: false, HasPrivate: false }, $"the window: {draft?.Title} {draft?.Choices.Count}");
        if (draft is not { } sharing) return;
        workshop.Do(_ => { sharing.Choices[0].IsChosen = true; sharing.Save(refused); });
        Say(garden.Wait(server => Root(server) is { Name: Theirs, IsAway: false }) && guest.Wait(server => Root(server) is not null), $"it arrives, under the name of its server: {garden.Thread.Ask(() => string.Join(", ", garden.Server.Files.Entries.Select(file => file.Name)))}");
        Say(workshop.Wait(server => server.Administration.Links.All[0].SharedText.Contains("Plans", StringComparison.Ordinal)), $"the list says it: {workshop.Thread.Ask(() => workshop.Server.Administration.Links.All[0].SharedText)}");
        Say(workshop.Wait(server => server.Files.Entries.Any(file => file is { Name: "Plans", HasMark: true })), "it is marked where it is");
        Say(Goes(workshop, "/Plans", files => files.HasSource && files.Entries.Count > 0 && files.Entries.All(file => !file.HasMark)), $"who shares it is told: {workshop.Thread.Ask(() => workshop.Server.Files.SourceText)}");
        Say(Goes(workshop, "/Plans/Lathes", files => files.HasSource), "below it too");

        var root = garden.Thread.Ask(() => Root(garden.Server)!.Path);
        foreach (var person in new[] { garden, guest })
            Say(Goes(person, $"{root}/Plans", files => files.Entries.Any(file => file.Name == "Notes.txt")), $"read: {person.Thread.Ask(() => $"{string.Join(", ", person.Server.Files.Entries.Select(file => file.Name))}; {person.Server.Files.SourceText}; {string.Join(" > ", person.Server.Files.Crumbs.Select(crumb => crumb.Name))}")}");
        Say(garden.Thread.Ask(() => garden.Server.Files is { CanUpload: false, CanCreate: false, CanUploadFolder: false } files && files.Entries.All(file => file is { CanRename: false, CanDelete: false, CanLabel: false, CanDownload: true, CanLook: true }) && !files.WeighUpload(files.FolderAt(files.Path)).IsPossible), "nothing can be changed there");
        byte[]? seen = null;
        garden.Do(server => server.Files.Preview(server.Files.Entries.First(file => file.Name == "Notes.txt"), (data, problem) => { seen = data; refused(problem); }));
        Say(garden.Wait(_ => seen is not null) && seen!.Length > 0, "looked at without fetching it");
        FileCard? card = null;
        garden.Do(server => server.Files.Look(server.Files.Entries.First(file => file.Name == "Notes.txt"), found => card = found));
        Say(garden.Wait(_ => card is not null) && card!.Details is { CanChange: false }, $"about it: {string.Join("; ", card?.Lines.Select(line => $"{line.Key} {line.Value}") ?? [])}");
        garden.Do(server => server.Files.Find("Headstock"));
        Say(garden.Wait(server => server.Files is { IsSearching: true, HasSearchFolder: false } files && files.Shelf.IsLoaded && files.Entries.Count == 0), "a search does not look there");
        garden.Do(server => server.Files.Find(""));
        garden.Wait(server => server.Files.Entries.Count > 0);

        // The whole folder
        var local = Path.Combine(folder, "from-the-workshop");
        if (Directory.Exists(local)) Directory.Delete(local, true);
        Directory.CreateDirectory(local);
        garden.Do(server => server.Files.Go(root + "/Plans"));
        garden.Wait(server => server.Files.Entries.Any(file => file.Name == "Lathes"));
        garden.Do(server => server.Files.Download([server.Files.Entries.First(file => file.Name == "Lathes")], local));
        Say(garden.Wait(server => server.Transfers.All.Count > 0 && server.Transfers.All[0].IsOver, 180) && garden.Thread.Ask(() => garden.Server.Transfers.All[0].IsFinished), $"the whole folder is fetched: {garden.Thread.Ask(() => $"{garden.Server.Transfers.All.FirstOrDefault()?.Detail}, {garden.Server.Transfers.All.FirstOrDefault()?.ServerName}")}");
        Say(File.Exists(Path.Combine(local, "Lathes", "Headstock.bin")), "with what is inside it");
    }

    /// <summary>One that is long enough to be cut on its way.</summary>
    private void FetchLarge(Person garden)
    {
        garden.Do(server => server.Files.Go(Root(server)!.Path + "/Plans"));
        garden.Wait(server => server.Files.Entries.Any(file => file.Name == "Film.bin"));
        garden.Do(server => server.Files.Download([server.Files.Entries.First(file => file.Name == "Film.bin")], Path.Combine(folder, "from-the-workshop")));
        Say(garden.Wait(server => server.Transfers.All.Any(transfer => transfer.Name == "Film.bin" && transfer.IsRunning && transfer.Percent > 5)), "a large file is on its way");
    }

    private void TryFoldersAway(Person garden)
    {
        TransferModel Film(ServerModel server) => server.Transfers.All.First(transfer => transfer.Name == "Film.bin");
        Say(garden.Wait(server => !Film(server).IsRunning, 60) && !garden.Thread.Ask(() => Film(garden.Server).IsFinished), $"it is cut: {garden.Thread.Ask(() => Film(garden.Server).Detail)}");
        Say(garden.Wait(server => Root(server) is { IsAway: true }), $"the folder is greyed: {garden.Thread.Ask(() => garden.Server.Files.SourceText)}");
        garden.Do(server => server.Files.Go(Root(server)!.Path + "/Plans/Lathes"));
        Say(garden.Wait(server => server.Files.Shelf is { IsLoading: false, HasText: true } || server.Files.Entries.Count > 0), $"what is in it waits: {garden.Thread.Ask(() => garden.Server.Files.Shelf.Text)}");
    }

    private void TryFoldersBack(Person workshop, Person garden, Action<string?> refused)
    {
        Say(garden.Wait(server => Root(server) is { IsAway: false } && server.Files.Entries.Any(file => file.Name == "Headstock.bin"), 30), $"it is read again by itself: {garden.Thread.Ask(() => $"{garden.Server.Files.Shelf.Text} {garden.Server.Files.SourceText}")}");
        // Tried again, it is another one, in its place.
        TransferModel? Film(ServerModel server) => server.Transfers.All.FirstOrDefault(transfer => transfer.Name == "Film.bin");
        double least = 100;
        garden.Do(server => { if (Film(server) is { CanRetry: true } cut) cut.Retry.Execute(null); });
        Say(garden.Wait(server => { if (Film(server) is { IsRunning: true, Percent: > 0 } film) least = Math.Min(least, film.Percent); return Film(server) is { IsFinished: true }; }, 120), $"it goes on from {least:F0} %: {garden.Thread.Ask(() => Film(garden.Server)?.Detail)}");
        Say(least is > 5 and < 100 && new FileInfo(Path.Combine(folder, "from-the-workshop", "Film.bin")).Length == 700_000_000, "what was there is kept");
        ShareDraft? draft = null;
        workshop.Do(server => { server.Section = Section.Files; server.Files.Go("/"); });
        workshop.Wait(server => server.Files.Entries.Any(file => file.Name == "Plans"));
        workshop.Do(server => server.Files.Share(server.Files.Entries.First(file => file.Name == "Plans"), (found, problem) => { draft = found; refused(problem); }));
        Say(workshop.Wait(_ => draft is not null) && draft!.Choices[0].IsChosen, "what is shared is ticked");
        if (draft is not { } ending) return;
        workshop.Do(_ => { ending.Choices[0].IsChosen = false; ending.Save(refused); });
        Say(garden.Wait(server => Root(server) is null && server.Files.Path == "/"), $"no longer shared, one is back at the top: {garden.Thread.Ask(() => garden.Server.Files.Path)}");
    }
}

using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Tests;

/// <summary>Servers in windows of their own; the directory offered at first; the question about the addresses.</summary>
internal sealed class WindowTests
{
    private static void Online(Stage stage, ServerModel server)
    {
        server.Connect.Execute(null);
        void Tell(BridgeEvent told) { stage.Bridge.Tell(server.Session, told); stage.Thread.Run(); }
        Tell(new ConnectionEvent("online", "x", 0, 0));
        Tell(new ServerEvent("Y", "", "1", "", 3, 5_000, 0, "c", true, 1, false));
        Tell(new PrivilegesEvent(["wired.account.message.send_messages"]));
        Tell(new ChatsEvent([new(1, "Main", true, false, false)]));
        Tell(new ChatPeopleEvent(1, [Stage.Me, Stage.Bob]));
    }

    private static void Say(Stage stage, ServerModel server, string text) { stage.Bridge.Tell(server.Session, Stage.Said(text)); stage.Thread.Run(); }

    public void AServerIsInOneWindowOnly()
    {
        using var stage = new Stage();
        var model = stage.Model;
        var (first, second) = (model.Servers[0], model.Servers[1]);
        var (windows, forward) = (new HashSet<ServerModel>(), new List<ServerModel?>());
        // At the moment its window is made, the main one does not show it any more.
        model.ApartChanged += server => { if (server.IsApart) { Check.That(model.Selected != server && windows.Add(server)); } else Check.That(windows.Remove(server)); };
        model.ForwardAsked += forward.Add;
        Check.Same(first, model.Selected);
        model.TakeApart(first);
        Check.That(windows.Single() == first && model.Selected == second && forward.Single() == first && first.AccessibleName.EndsWith("Server_Apart", StringComparison.Ordinal));
        // Asked for again, by any way: the same window comes.
        model.TakeApart(first);
        model.Selected = first;
        Check.That(windows.Count == 1 && model.Selected == second && forward.Count == 2);
        foreach (var server in model.Servers.ToList()) model.TakeApart(server);
        Check.That(windows.Count == 4 && model.Selected is null && !model.HasSelected && model.HasServers);
        // Closed, the server comes back in the main window, which showed none.
        model.BringBack(second);
        Check.That(model.Selected == second && !second.IsApart && windows.Count == 3);
        model.BringBack(first);
        Check.That(model.Selected == second, "what one looks at does not change");
        // One that is removed takes its window with it.
        model.Remove(model.Servers[3]);
        Check.That(windows.Count == 1 && model.Preferences.ApartOpen.Count == 1);
    }

    public void ClosingAWindowCutsNothing()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        stage.Model.TakeApart(stage.Server);
        chat.Draft = "à moitié écr";
        stage.Server.Section = Section.Boards;
        stage.Model.BringBack(stage.Server);
        Check.That(stage.Server.IsOnline && stage.Server.Session != 0 && stage.Server.Chats[0] == chat && chat.Draft == "à moitié écr" && stage.Server.Section == Section.Boards && stage.Bridge.Opened.Count == 1);
    }

    public void OnlyTheWindowInFrontReads()
    {
        using var stage = new Stage();
        var model = stage.Model;
        var (here, there) = (model.Servers[0], model.Servers[1]);
        Online(stage, here);
        Online(stage, there);
        model.TakeApart(there);
        var raised = new List<Notice>();
        model.Notices.Raised += raised.Add;
        model.Preferences = model.Preferences with { Tidings = new([Happening.ChatSaid], [Happening.ChatSaid], []) };
        var called = new List<ServerModel?>();
        model.Notices.Called += called.Add;

        // The main window is in front: the other server is not read, though its window is on screen. The numbers beside the servers say it.
        model.IsActive = true;
        Say(stage, there, "un");
        Say(stage, here, "deux");
        stage.Thread.Advance(2);
        Check.That(there.Unread == 1 && here.Unread == 0 && raised.Count == 0 && called.Count == 0 && model.Unread == 1);

        // The window of the other comes in front: read. What comes in the main one now is told, since no number is in sight.
        model.IsActive = false;
        model.Front(there, true);
        Check.That(there.Unread == 0 && model.Current == there);
        Say(stage, there, "trois");
        Say(stage, here, "quatre");
        stage.Thread.Advance(2);
        Check.That(there.Unread == 0 && here.Unread == 1 && raised.Count == 1 && called.Single() == here);

        // Another program in front: neither is read, and each window calls for itself.
        model.Front(there, false);
        called.Clear();
        Say(stage, there, "cinq");
        Check.That(there.Unread == 1 && called.Single() == there);
        // Back to the main one: it reads its own, and leaves the other.
        model.IsActive = true;
        Check.That(here.Unread == 0 && there.Unread == 1 && model.Current == here);
        // The two may tell of the change in any order.
        model.Front(there, true);
        model.IsActive = false;
        Check.That(there.Unread == 0 && model.Current == there);
    }

    public void NotificationsAndAddressesGoToTheRightWindow()
    {
        using var stage = new Stage();
        var model = stage.Model;
        var there = model.Servers[1];
        Online(stage, model.Servers[0]);
        Online(stage, there);
        model.TakeApart(there);
        ServerModel? forward = null;
        var asked = new List<LinkRequest>();
        var told = new List<ServerModel?>();
        model.ForwardAsked += server => forward = server;
        model.LinkAsked += asked.Add;
        model.Told += (_, server) => told.Add(server);
        var main = model.Selected;
        Check.That(model.Open($"{there.Saved.Id:N}/chat/1") && forward == there && model.Selected == main);
        Check.That(!model.Open($"{Guid.NewGuid():N}/chat/1"));
        forward = null;
        Check.That(model.Follow($"wired://{there.Saved.Host}:{there.Saved.Port}/") && forward == there && asked.Count == 0);
        // A file: the question is asked where the server is. An address without a server is about the window one is in.
        model.Front(there, true);
        Check.That(model.Follow("wired:///x/a.txt") && asked.Single().Server == there);
        asked[0].Accept("C:\\T");
        Check.That(there.Section == Section.Files && model.Selected == main && model.Servers[0].Section == Section.Chat);
        there.Say("refusé");
        Check.Same(there, told.Single());
        // What a server asks for, it asks once it is on screen, wherever.
        there.Section = Section.Administration;
        Check.That(there.IsWatchingAdministration);
    }

    public void TheWindowsComeBackWhereTheyWere()
    {
        var store = new DemoStore();
        var place = new WindowPlace(100, 120, 800, 600, false);
        using (var stage = new Stage(store: store))
        {
            var model = stage.Model;
            model.TakeApart(model.Servers[2]);
            model.KeepPlace(model.Servers[2], place);
            model.TakeApart(model.Servers[0]);
            model.BringBack(model.Servers[0]);
            // One that is only passed by leaves no trace.
            model.ConnectOnly(new() { Address = "passing.example" });
            model.TakeApart(model.Servers[^1]);
            model.KeepPlace(model.Servers[^1], place);
            model.Leaving(null);
        }
        Check.That(store.Preferences.ApartOpen.Count == 1 && store.Preferences.ApartPlaces.Count == 1);
        using var again = new Stage(store: store);
        var opened = new List<ServerModel>();
        ServerModel? forward = again.Model.Servers[3];
        again.Model.ApartChanged += opened.Add;
        again.Model.ForwardAsked += server => forward = server;
        again.Model.OpenFormerWindows();
        Check.That(opened.Single() == again.Model.Servers[2] && again.Model.PlaceOf(opened[0]) == place && forward is null, "the main one stays in front");
        // Written, and read again.
        var folder = Directory.CreateTempSubdirectory("wired-tests-");
        try
        {
            var file = new PreferenceFile(Path.Combine(folder.FullName, "p.json"));
            file.SavePreferences(store.Preferences);
            Check.That(file.LoadPreferences() is { ApartOpen.Count: 1 } read && read.ApartPlaces.Single().Value == place);
            File.WriteAllText(Path.Combine(folder.FullName, "p.json"), """{"Nick":"Rosa","ApartOpen":[null,"a"],"ApartPlaces":{"a":null}}""");
            Check.That(file.LoadPreferences() is { Nick: "Rosa", ApartOpen: ["a"], ApartPlaces.Count: 0 });
        }
        finally { folder.Delete(true); }
    }

    public void ADirectoryIsOfferedOnce()
    {
        var store = new DemoStore();
        using (var stage = new Stage(store: store))
        {
            TrackerBrowser.Offer(stage.Model);
            Check.That(stage.Model.Preferences.Directories.Single() is { Host: "wired.read-write.fr", Port: 4871, Login: "guest", Name: "Wired Tracker" } && stage.Bridge.Opened.Count == 0, "nothing is asked to it before one looks");
            using var browser = new TrackerBrowser(stage.Model);
            browser.Remove(browser.Rows[0]);
        }
        using (var again = new Stage(store: store))
        {
            TrackerBrowser.Offer(again.Model);
            Check.Same(0, again.Model.Preferences.Directories.Count);
        }
        // Who has a list already keeps it as it is, with that one in it or not.
        foreach (var host in new[] { "wired.read-write.fr", "autre.example" })
        {
            var known = new DemoStore();
            known.SavePreferences(new() { Directories = [new(Guid.NewGuid(), "À moi", host, 4871, "guest")] });
            using var stage = new Stage(store: known);
            TrackerBrowser.Offer(stage.Model);
            Check.That(stage.Model.Preferences.Directories.Single().Name == "À moi" && known.Preferences.WasDirectoryOffered);
        }
    }

    private sealed class Table : ILinkRegistry
    {
        public string? Command { get; set; }
        public string? Common { get; set; }
        public string? Effective => Command ?? Common;
        public bool Refuses { get; set; }
        public int Writings { get; private set; }
        public bool Set(string? command) { if (Refuses) return false; Writings++; Command = command; return true; }
    }

    public void TheAddressesAreAskedForOnce()
    {
        var store = new DemoStore();
        var table = new Table();
        LinkOffer Offer(Stage stage) => new(stage.Model, new(table, "C:\\Wired.exe"));
        // Closed without an answer: asked again the next time. Nothing was written.
        using (var stage = new Stage(store: store)) Check.That(Offer(stage) is { IsDue: true, IsOn: false } && table.Writings == 0);
        using (var stage = new Stage(store: store))
        {
            var offer = Offer(stage);
            Check.That(offer.IsDue && offer.Answer(false) && !offer.IsDue && table.Writings == 0);
        }
        using (var stage = new Stage(store: store))
        {
            var offer = Offer(stage);
            Check.That(!offer.IsDue, "no is an answer");
            // The settings: another program, for everyone on this computer, is named, then found again.
            table.Common = "\"C:\\Autre dossier\\Autre.exe\" \"%1\"";
            Check.Same("Autre.exe", offer.Other);
            Check.That(offer.Answer(true) && offer.IsOn && offer.Other is null);
            Check.That(offer.Answer(false) && table.Command is null && offer.Other == "Autre.exe");
            // One of the user: given back.
            table.Command = "C:\\Sien.exe %1";
            Check.Same("Sien.exe", offer.Other);
            Check.That(offer.Answer(true) && stage.Model.Preferences.FormerLinkProgram == "C:\\Sien.exe %1" && offer.Answer(false) && table.Command == "C:\\Sien.exe %1");
            string? told = null;
            stage.Model.Told += (text, _) => told = text;
            table.Refuses = true;
            Check.That(!offer.Answer(true) && !offer.IsOn && told == "Links_Refused");
        }
        // Turned on by a version before this question: that was an answer.
        table = new() { Command = "\"C:\\Wired.exe\" --open \"%1\"" };
        using var former = new Stage();
        Check.That(!Offer(former).IsDue && former.Store.Preferences.WereLinksAnswered && table.Writings == 0);
    }
}

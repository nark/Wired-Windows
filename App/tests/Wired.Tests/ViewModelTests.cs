using System.Text.RegularExpressions;
using System.Xml.Linq;
using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Tests;

/// <summary>A clock moved by hand, at noon of an ordinary day.</summary>
internal sealed class HandClock : TimeProvider
{
    private DateTimeOffset now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Local;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => now.Ticks;
    public void Advance(TimeSpan by) => now += by;
}

/// <summary>Runs what is posted when the test says so, as a window that is busy would.</summary>
internal sealed class HandThread(HandClock? clock = null) : IInterfaceThread
{
    private readonly Queue<Action> waiting = new();
    private readonly List<(DateTimeOffset Due, Action Action)> later = [];
    public void Post(Action action) { lock (waiting) waiting.Enqueue(action); }
    public void Aside(Action work, Action then) { work(); if (IsSlow) Post(then); else then(); }
    public bool IsSlow { get; set; }
    public void PostAfter(TimeSpan delay, Action action) { if (clock is not null) later.Add((clock.GetUtcNow() + delay, action)); }

    public void Run()
    {
        while (true)
        {
            Action next;
            lock (waiting) { if (!waiting.TryDequeue(out next!)) return; }
            next();
        }
    }

    public void Advance(double seconds)
    {
        clock!.Advance(TimeSpan.FromSeconds(seconds));
        while (later.Where(entry => entry.Due <= clock.GetUtcNow()).OrderBy(entry => entry.Due).FirstOrDefault() is { Action: not null } due)
        {
            later.Remove(due);
            due.Action();
            Run();
        }
        Run();
    }
}

internal sealed class KeyTexts : ITexts
{
    public HashSet<string> Used { get; } = [];
    public bool Has(string key) => true;
    public string this[string key] { get { Used.Add(key); return key; } }
    public string Format(string key, params object[] values) => $"{this[key]}({string.Join(",", values)})";
}

internal sealed class Stage : IDisposable
{
    public DemoBridge Bridge { get; }
    public DemoStore Store { get; } = new();
    public HandClock Clock { get; } = new();
    public HandThread Thread { get; }
    public KeyTexts Texts { get; } = new();
    public AppModel Model { get; }
    public ServerModel Server => Model.Servers[0];

    public Stage(bool answers = false, DemoStore? store = null)
    {
        Store = store ?? Store;
        Thread = new(Clock);
        Bridge = new(Clock) { Answers = answers, Later = Thread.PostAfter };
        Model = new(Bridge, Store, Store, Store, Store, Texts, Thread, Clock);
    }

    /// <summary>The refusal, or the success, of what was asked last.</summary>
    public void Answer(string? problem = null)
    {
        // The numbers of the demonstration go up with each session and each request.
        var request = (ulong)Bridge.Sent.Count + Server.Session;
        Tell(problem is null ? new RequestDoneEvent(request) : new RequestFailedEvent(request, problem, ""));
    }

    public void Tell(BridgeEvent told) { Bridge.Tell(Server.Session, told); Thread.Run(); }
    public T Sent<T>() where T : BridgeCommand => Bridge.Sent.Select(sent => sent.Command).OfType<T>().Last();
    public int Count<T>() where T : BridgeCommand => Bridge.Sent.Count(sent => sent.Command is T);

    /// <summary>The first server connected, in its main chat with Bob.</summary>
    public ChatModel Online()
    {
        Server.Connect.Execute(null);
        Tell(new ConnectionEvent("online", "x", 0, 0));
        Tell(new ServerEvent("X", "", "1", "", 3, 5_000, 0, "c", true, 1, false));
        Tell(new PrivilegesEvent(["wired.account.user.get_info", "wired.account.chat.set_topic", "wired.account.message.send_messages", "wired.account.message.send_offline_messages",
                                  "wired.account.board.add_threads", "wired.account.board.add_posts", "wired.account.attachment.upload", "wired.account.transfer.download_files", "wired.account.transfer.upload_files",
                                  "wired.account.file.create_directories", "wired.account.file.delete_files", "wired.account.file.get_info"]));
        Tell(new ChatsEvent([new(1, "Main", true, false, false), new(2, "Other", false, false, false)]));
        Tell(new ChatPeopleEvent(1, [Me, Bob]));
        return Server.Chats[0];
    }

    public static readonly Person Me = new(1, "Me", "", false, 0), Bob = new(2, "Bob", "", false, 0);
    public static ChatMessageEvent Said(string text, Person? by = null, uint chat = 1, long time = 0, bool own = false) =>
        new(chat, false, by ?? Bob, text, own, new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds() + time, []);
    public void Dispose() => Model.Dispose();
}

internal sealed class ServerTests
{
    public void ADemonstrationFromStartToEnd()
    {
        using var stage = new Stage(answers: true);
        stage.Model.Start();
        stage.Thread.Run();
        var garden = stage.Model.Servers[0];
        Check.That(garden.IsOnline);
        Check.Same(6, garden.Chats[0].People.Count);
        Check.That(garden.Chats[0].Transcript.Lines.Count > 3);
        Check.Same(ServerState.Offline, stage.Model.Servers[2].State);
        Check.Same(ServerState.Waiting, stage.Model.Servers[3].State);

        garden.Chats[0].Draft = "Hello";
        garden.Chats[0].Send.Execute(null);
        stage.Thread.Run();
        Check.That(garden.Chats[0].Transcript.Lines[^1] is { Text: "Hello", IsOwn: true });
        // Someone writes, then answers.
        stage.Thread.Advance(1.5);
        Check.That(garden.Chats[0].TypingText.StartsWith("Chat_Typing", StringComparison.Ordinal));
        stage.Thread.Advance(2.5);
        Check.That(!garden.Chats[0].HasTyping && !garden.Chats[0].Transcript.Lines[^1].IsOwn);
        // The one not on screen has something unread; reading it is showing it.
        var radio = stage.Model.Servers[1];
        Check.That(radio.HasUnread);
        stage.Model.Selected = radio;
        Check.Same(0, radio.ChatUnread);

        var changed = stage.Model.Servers[2];
        changed.Connect.Execute(null);
        stage.Thread.Run();
        Check.That(changed.HasQuestion && !changed.IsOnline);
        changed.Question!.Accept();
        stage.Thread.Run();
        Check.That(changed.IsOnline && !changed.HasQuestion);
    }

    public void AMessageGoesBackToTheInputWhenItIsRefused()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        Check.That(!chat.Send.CanExecute(null), "nothing typed");
        chat.Draft = " \n";
        Check.That(!chat.Send.CanExecute(null));
        chat.Draft = "Bonjour";
        chat.Send.Execute(null);
        Check.Same("", chat.Draft);
        Check.Same("Bonjour", stage.Sent<ChatSayCommand>().Text);
        stage.Answer("permission_denied");
        Check.Same("Bonjour", chat.Draft);
        Check.Same("Reason_permission_denied", chat.SendProblem);

        chat.Send.Execute(null);
        Check.Same(null, chat.SendProblem);
        chat.Draft = "typed since";
        stage.Answer("too_long");
        Check.Same("typed since", chat.Draft);

        chat.Draft = "/me waves";
        chat.Send.Execute(null);
        Check.Same("waves", stage.Sent<ChatMeCommand>().Text);
    }

    public void ACutKeepsTheLinesAndClosesTheInput()
    {
        using var stage = new Stage();
        var chat = stage.Online();
        stage.Tell(Stage.Said("one"));
        stage.Tell(new ConnectionEvent("waiting", "x", 1, 2.4, "lost"));
        Check.Same(ServerState.Waiting, stage.Server.State);
        Check.Same("State_Waiting(Reason_lost,2)", stage.Server.StateText);
        Check.That(!chat.CanWrite && chat.People.Count == 0 && chat.Transcript.Lines.Count == 2 && stage.Server.ShowsBanner && !stage.Server.ShowsEmpty);
        stage.Tell(new ConnectionEvent("online", "x", 0, 0));
        stage.Tell(new ChatsEvent([new(1, "Main", true, false, false)]));
        Check.That(chat.CanWrite && ReferenceEquals(chat, stage.Server.Chats.Single()) && ReferenceEquals(chat, stage.Server.SelectedChat));
    }

    public void WhatIsNotOnScreenIsUnread()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Tell(new ChatsEvent([new(1, "Main", true, false, false), new(2, "Other", true, false, false)]));
        stage.Tell(Stage.Said("seen"));
        stage.Tell(Stage.Said("not seen", chat: 2));
        stage.Tell(Stage.Said("mine", by: Stage.Me, chat: 2, own: true));
        Check.Same(1, stage.Server.Unread);
        Check.That(stage.Server.AccessibleName.EndsWith(",1)", StringComparison.Ordinal));
        stage.Model.IsActive = false;
        stage.Tell(Stage.Said("the window is behind"));
        Check.Same(2, stage.Server.Unread);
        stage.Model.IsActive = true;
        Check.Same(1, stage.Server.Unread);
        stage.Server.SelectedChat = stage.Server.Chats[1];
        Check.Same(0, stage.Server.Unread);
    }

    public void TheQuestionOfAServerIsAnsweredOnce()
    {
        using var stage = new Stage();
        stage.Online();
        ServerModel? asked = null;
        stage.Model.QuestionAsked += server => asked = server;
        stage.Tell(new ConnectionEvent("asking", "x", 0, 0, "identity_changed"));
        stage.Tell(new TrustQuestionEvent("q1", "h:1", true, "identity_changed", "aabbccdd", "", "11", "22"));
        var question = stage.Server.Question!;
        Check.Same(stage.Server, asked);
        Check.Same("aabb ccdd", question.Recorded);
        Check.Same("Trust_None", question.Shown);
        Check.That(question.IsPostQuantumChanged);
        question.Accept();
        question.Accept();
        question.Refuse();
        Check.Same(1, stage.Count<TrustAnswerCommand>());
        Check.That(stage.Sent<TrustAnswerCommand>() is { Question: "q1", Accept: true });
        // Another identity meanwhile: another question, which the former answer does not reach.
        stage.Tell(new TrustQuestionEvent("q2", "h:1", false, "identity_strict", "a", "b", "", ""));
        question.Accept();
        Check.That(stage.Server.Question is { CanAccept: false } && stage.Count<TrustAnswerCommand>() == 1);
    }

    public void ForgettingAnIdentityConnectsOnlyOnceItIsForgotten()
    {
        using var stage = new Stage();
        stage.Online();
        // In the middle of a connection, it goes on: the next one is the one that looks again.
        Check.That(stage.Server is { CanForgetIdentity: true, ForgetsLater: true });
        stage.Server.ForgetIdentity();
        stage.Answer();
        Check.That(stage.Count<TrustForgetCommand>() == 1 && stage.Count<ConnectionRetryCommand>() == 0 && stage.Server is { IsOnline: true, IdentityText: "Identity_Forgotten" });
        stage.Tell(new ConnectionEvent("asking", "x", 0, 0, "identity_strict"));
        stage.Server.ForgetIdentity();
        Check.That(stage.Count<TrustForgetCommand>() == 2 && stage.Count<ConnectionRetryCommand>() == 0);
        stage.Answer();
        Check.Same(1, stage.Count<ConnectionRetryCommand>());
        // Without a connection at all, the next one is told to forget.
        stage.Server.Disconnect.Execute(null);
        stage.Server.ForgetIdentity();
        Check.That(stage.Bridge.Opened[^1].Forgets == true && stage.Server.State == ServerState.Connecting);
        stage.Server.Disconnect.Execute(null);
        stage.Server.Connect.Execute(null);
        Check.Same(null, stage.Bridge.Opened[^1].Forgets);
    }

    public void EventsOfAClosedSessionAreLeftOut()
    {
        using var stage = new Stage();
        stage.Online();
        var session = stage.Server.Session;
        stage.Server.Disconnect.Execute(null);
        stage.Bridge.Tell(session, new ConnectionEvent("online", "x", 0, 0));
        stage.Thread.Run();
        Check.Same(ServerState.Offline, stage.Server.State);
        stage.Server.Connect.Execute(null);
        Check.That(stage.Server.Session != session && stage.Server.Session != 0);
    }

    public void ServersAreKeptWithoutTheirPassword()
    {
        using var stage = new Stage();
        var draft = new ServerDraft { Address = " Example.ORG:4872 ", Login = "alice", Password = "secret", Nick = "A" };
        Check.That(stage.Model.Save(draft));
        var added = stage.Model.Servers[^1];
        Check.Same(added, stage.Model.Selected);
        Check.That(added.Saved is { Host: "example.org", Port: 4872, Name: "example.org", Login: "alice" });
        Check.Same("secret", System.Text.Encoding.UTF8.GetString(stage.Store.Read(added.Saved.SecretName)!));
        // Changed without touching the password: it stays.
        Check.That(stage.Model.Save(new ServerDraft(added.Saved) { Name = "Renamed" }));
        Check.Same("Renamed", added.Name);
        Check.That(stage.Store.Read(added.Saved.SecretName) is not null);
        stage.Model.Remove(added);
        Check.Same(null, stage.Store.Read(added.Saved.SecretName));
        Check.That(stage.Model.Selected is not null && stage.Store.Servers.Count == 4);
        while (stage.Model.Servers.Count > 0) stage.Model.Remove(stage.Model.Servers[0]);
        Check.That(!stage.Model.HasServers && stage.Model.Selected is null);
    }

    public void APasswordThatIsNotSavedIsSaid()
    {
        var store = new DemoStore { CanSave = false };
        using var model = new AppModel(new DemoBridge(), store, store, store, store, new KeyTexts(), new HandThread());
        var told = "";
        model.Told += (text, _) => told = text;
        Check.That(model.Save(new ServerDraft { Address = "h", Password = "p" }));
        Check.Same("App_PasswordNotSaved", told);
    }

    public void TheNetworkComesBack()
    {
        using var stage = new Stage();
        stage.Online();
        stage.Model.NetworkChanged();
        Check.Same(1, stage.Count<ConnectionVerifyCommand>());
        stage.Tell(new ConnectionEvent("waiting", "x", 1, 30, "lost"));
        stage.Model.NetworkChanged();
        Check.Same(1, stage.Count<ConnectionRetryCommand>());
    }

    public void AddressesAreUnderstood()
    {
        foreach (var (text, wanted) in new (string, (string, uint)?)[]
        {
            ("example.org", ("example.org", 4871)), ("wired://Example.org/", ("example.org", 4871)), ("10.0.0.1:1", ("10.0.0.1", 1)), ("été.example", ("été.example", 4871)),
            ("", null), ("a b", null), ("h:", null), ("h:0", null), ("h:65536", null), ("h:-1", null), ("h: 1", null), ("a@b", null), ("::1", null), ("a/b", null), (new string('a', 254), null),
        }) Check.Same(wanted, ServerDraft.Parse(text), text);
    }

    public void ADamagedFileOfServersIsPutAside()
    {
        var folder = Directory.CreateTempSubdirectory("wired-tests-");
        try
        {
            var path = Path.Combine(folder.FullName, "servers.json");
            var file = new ServerFile(path);
            file.Save(DemoBridge.Servers);
            Check.That(file.Load().SequenceEqual(DemoBridge.Servers));
            File.WriteAllText(path, "{ damaged");
            Check.Same(0, file.Load().Count);
            Check.Same(1, folder.GetFiles("*.damaged-*").Length);
        }
        finally { folder.Delete(recursive: true); }
    }
}

internal sealed class PumpTests
{
    private sealed record Numbered(int Number) : BridgeEvent;

    /// <summary>A server faster than the window: the bridge waits, nothing is lost, and the window is let go regularly.</summary>
    public void AFastBridgeWaitsForASlowWindow()
    {
        var thread = new HandThread();
        var seen = new List<int>();
        using var pump = new EventPump(thread, received => seen.Add(((Numbered)received).Number), capacity: 100);
        var sent = 0;
        var bridge = new Thread(() => { for (var index = 0; index < 10_000; index++) { pump.Add(new Numbered(index)); Interlocked.Increment(ref sent); } });
        bridge.Start();
        Thread.Sleep(200);
        Check.Same(100, Volatile.Read(ref sent));
        while (!bridge.Join(0) || seen.Count < 10_000) thread.Run();
        Check.That(seen.SequenceEqual(Enumerable.Range(0, 10_000)));
    }

    /// <summary>Closing the bridge waits for its callback, which may be waiting for the window that closes it.</summary>
    public void ClosingLetsTheBridgeGo()
    {
        var pump = new EventPump(new HandThread(), _ => { }, capacity: 1);
        var bridge = new Thread(() => { for (var index = 0; index < 100; index++) pump.Add(new Numbered(index)); });
        bridge.Start();
        Thread.Sleep(50);
        pump.Dispose();
        Check.That(bridge.Join(2_000));
    }
}

internal sealed class PaletteTests
{
    private static IEnumerable<Pixel> Points(params (double Red, double Green, double Blue, int Count)[] colors) =>
        colors.SelectMany(color => Enumerable.Repeat(new Pixel(new(color.Red, color.Green, color.Blue), 1), color.Count));

    public void EveryColorThatCarriesTextCanBeRead()
    {
        var random = new Random(1);
        for (var turn = 0; turn < 400; turn++)
        {
            var palette = turn % 2 == 0 ? ServerPalette.Of($"server {turn}")
                : ServerPalette.Of(Points((random.NextDouble(), random.NextDouble(), random.NextDouble(), 10), (random.NextDouble(), random.NextDouble(), random.NextDouble(), 5)));
            Check.That(palette.Fill.Contrast(Rgb.White) >= 4.5 && palette.LensTop.Contrast(Rgb.White) >= 4.5 && palette.LensBottom.Contrast(Rgb.White) >= 4.5);
            Check.That(palette.Accent.Light.Contrast(new(0.918, 0.918, 0.918)) >= 4.5 && palette.Accent.Dark.Contrast(new(0.196, 0.196, 0.196)) >= 4.5);
        }
    }

    public void ABannerGivesItsHue()
    {
        Check.That(Shade.Distance(new Shade(ServerPalette.Of(Points((0.1, 0.2, 0.9, 10), (1, 1, 1, 50))).LensBottom).Hue, 264) < 12);
        // Grey has none; and no banner gives the colours of an alert.
        Check.That(new Shade(ServerPalette.Of(Points((0.5, 0.5, 0.5, 10))).Fill).Chroma < 0.04);
        Check.That(new Shade(ServerPalette.Of(Points((0.9, 0.5, 0.1, 10))).Fill).Hue is not (>= 12 and < 80));
        Check.That(ServerPalette.Of([]) is not null);
    }

    public void ColorsComeBackFromTheirShade()
    {
        foreach (var rgb in new Rgb[] { new(0.2, 0.4, 0.6), Rgb.White, Rgb.Black, new(1, 0, 0), new(0.9, 0.1, 0.5) })
        {
            var back = new Shade(rgb).Rgb;
            Check.That(Math.Abs(back.Red - rgb.Red) + Math.Abs(back.Green - rgb.Green) + Math.Abs(back.Blue - rgb.Blue) < 0.01, $"{rgb} {back}");
        }
        // The same number as in the other clients.
        Check.Same(0xaf63dc4c8601ec8cUL, ServerPalette.StableHash("a"));
    }
}

/// <summary>No text is missing, in either language.</summary>
internal sealed partial class TextTests
{
    [GeneratedRegex(@"""((?:Composer|Update|Mention|Nick|Nicks|Limit|Limits|HitMenu|Find|Happening|Told|ServerWindow|Links|Taskbar|Emoji|Write|People|Archive|Acts|ActsAll|ActCategory|Tracked|TrackerMenu|Tree|Linked|Hiding|Report|LinkedFault|Link|Errors|Identity|Protocol|Smiley|Watch|Pick|Trouble|Sheet|Change|Risk|Transfers|TransferMenu|Picture|Web|Keys|MenuBar|Filter|Thread|Transcript|Activity|ActivityMenu|SmartBoard|App|State|Server|Chat|Trust|Reason|Draft|RemoveTalk|Remove|Forget|List|Day|Line|Talk|Person|Command|Stats|Card|Shelf|Conversation|Board|Attachment|FileCard|FileMenu|FileOrder|FileName|Drag|Drop|DeleteFiles|Preview|Delete|DeleteChat|DeletePost|DeleteThread|Place|Notice|Obstacle|Closing|PrivilegeGroup|PrivilegeHelp|Dashboard|Privilege|LogPeriod|LogMenu|ActMenu|Act|Account|AccountColor|Ban|Log|Admin|AccountMenu|BanMenu|Settings|BoardMenu|BoardDialog|PlaceDialog|Boards|Order|Label|Announcements|Tracker|Reactions|Reaction|LineMenu|PersonMenu|PostMenu|ThreadMenu|ChatMenu|Moderation|Invitation|Guest|Password|PostDialog|Preferences|Files|File|Transfer|Search)_\w*)")] private static partial Regex Used();
    [GeneratedRegex("""x:Uid="(\w+)" """)] private static partial Regex Uid();
    [GeneratedRegex("""(?:code: "|return \.network\(code: "|stop\("|scheduleRetry\("|lost\("|reason: ")([a-z_]+)""")] private static partial Regex Codes();
    [GeneratedRegex(@"\{\d\}")] private static partial Regex Holes();

    private static Dictionary<string, string> Texts(string language) =>
        XDocument.Parse(File.Exists(Path.Combine(Repository.Root, "App", "src", "Wired.App", "App.xaml")) ? Repository.Read("App", "src", "Wired.App", "Strings", language, "Resources.resw") : throw new SkippedException("the sources are not here")).Root!.Elements("data").ToDictionary(data => data.Attribute("name")!.Value, data => data.Element("value")!.Value);

    private static List<string> Sources(string folder, string pattern)
    {
        var root = Path.Combine(Repository.Root, "App", "src", folder);
        List<string> found = !Directory.Exists(root) ? [] : [.. Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
            .Where(path => !path[root.Length..].Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && !path[root.Length..].Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(File.ReadAllText)];
        // A copy of the tests alone, on another computer.
        return found.Count > 0 ? found : throw new SkippedException("the sources are not here");
    }

    public void BothLanguagesHaveEveryText()
    {
        var (english, french) = (Texts("en-US"), Texts("fr-FR"));
        Check.Same(string.Join(' ', english.Keys.Order()), string.Join(' ', french.Keys.Order()));
        foreach (var (key, text) in english)
            Check.Same(string.Concat(Holes().Matches(text).Select(hole => hole.Value).Order()), string.Concat(Holes().Matches(french[key]).Select(hole => hole.Value).Order()), key);
    }

    public void EveryTextAskedForIsThere()
    {
        var texts = Texts("en-US");
        var asked = Sources("Wired.ViewModels", "*.cs").Concat(Sources("Wired.App", "*.cs")).SelectMany(source => Used().Matches(source)).Select(match => match.Groups[1].Value).ToHashSet();
        Check.That(asked.Count > 20, string.Join(' ', asked));
        // Those that end with "_" go on with a word of the bridge.
        foreach (var key in asked) Check.That(key.EndsWith('_') ? texts.Keys.Any(known => known.StartsWith(key, StringComparison.Ordinal)) : texts.ContainsKey(key), key);
        foreach (var uid in Sources("Wired.App", "*.xaml").SelectMany(source => Uid().Matches(source + " ")).Select(match => match.Groups[1].Value))
            Check.That(texts.Keys.Any(known => known.StartsWith(uid + ".", StringComparison.Ordinal)), uid);
        // Nor is any there for nothing.
        foreach (var key in texts.Keys.Where(key => !key.Contains('.', StringComparison.Ordinal) && key != "AppName")) Check.That(asked.Any(used => used == key || used.EndsWith('_') && key.StartsWith(used, StringComparison.Ordinal)), $"{key} is not used");
        foreach (var command in Wired.ViewModels.ChatCommand.All) Check.That(texts.ContainsKey($"Command_{command.Word[1..]}"));
        foreach (var change in new[] { "joined", "left", "kicked", "banned", "disconnected" }) Check.That(texts.ContainsKey($"Chat_{change}"));
    }

    /// <summary>
    /// A text given to a property that its control does not have ends the program when the window opens,
    /// and the compiler says nothing of it.
    /// </summary>
    public void TextsGoToPropertiesThatExist()
    {
        var known = new Dictionary<string, string>
        {
            ["TextBlock"] = "Text", ["Button"] = "Content", ["ToggleButton"] = "", ["TextBox"] = "Header PlaceholderText Description", ["CalendarDatePicker"] = "PlaceholderText", ["PasswordBox"] = "Header PlaceholderText", ["CheckBox"] = "Content",
            ["MenuFlyoutItem"] = "Text", ["ToggleMenuFlyoutItem"] = "Text", ["NavigationViewItem"] = "Content", ["InfoBar"] = "Title Message", ["ContentDialog"] = "Title PrimaryButtonText SecondaryButtonText CloseButtonText", ["ListView"] = "", ["ItemsControl"] = "", ["ToggleSwitch"] = "Header", ["ComboBox"] = "Header PlaceholderText", ["AutoSuggestBox"] = "PlaceholderText", ["NumberBox"] = "Header", ["ProgressBar"] = "", ["SelectorBar"] = "", ["DropDownButton"] = "Content", ["Choice"] = "Header", ["Ending"] = "Header", ["SelectorBarItem"] = "Text", ["RadioButtons"] = "Header", ["BreadcrumbBar"] = "", ["HyperlinkButton"] = "Content", ["ItemsRepeater"] = "",
        };
        XName name = XName.Get("Uid", "http://schemas.microsoft.com/winfx/2006/xaml");
        var controls = Sources("Wired.App", "*.xaml").SelectMany(source => XDocument.Parse(source).Descendants()).Where(element => element.Attribute(name) is not null)
            .Select(element => (Uid: element.Attribute(name)!.Value, Control: element.Name.LocalName)).ToLookup(entry => entry.Uid, entry => entry.Control);
        foreach (var key in Texts("en-US").Keys.Where(key => key.Contains('.', StringComparison.Ordinal)))
        {
            var (uid, property) = (key[..key.IndexOf('.', StringComparison.Ordinal)], key[(key.IndexOf('.', StringComparison.Ordinal) + 1)..]);
            Check.That(controls[uid].Any(), $"{uid} is in no XAML");
            if (property.StartsWith('['))
            {
                Check.That(property is "[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name" or "[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip", key);
                continue;
            }
            foreach (var control in controls[uid]) Check.That(known.TryGetValue(control, out var properties) && properties.Split(' ').Contains(property), $"{control} has no {property}: {key}");
        }
    }

    /// <summary>A symbol says nothing to someone who listens: what can be pressed has a name, or a text.</summary>
    public void WhatCanBePressedHasAName()
    {
        XName name = XName.Get("Uid", "http://schemas.microsoft.com/winfx/2006/xaml");
        var texts = Texts("en-US");
        var count = 0;
        foreach (var control in Sources("Wired.App", "*.xaml").SelectMany(source => XDocument.Parse(source).Descendants()).Where(element => element.Name.LocalName is "Button" or "ToggleButton" or "DropDownButton" or "ToggleSwitch" or "ComboBox" or "AutoSuggestBox" or "NumberBox" or "TextBox" or "PasswordBox" or "CheckBox"))
        {
            count++;
            var uid = control.Attribute(name)?.Value;
            var isNamed = uid is not null && texts.Keys.Any(key => key.StartsWith(uid + ".", StringComparison.Ordinal) && (key.EndsWith("AutomationProperties.Name", StringComparison.Ordinal) || key.EndsWith(".Content", StringComparison.Ordinal) || key.EndsWith(".Header", StringComparison.Ordinal)))
                || control.Attributes().Any(attribute => attribute.Name.LocalName is "AutomationProperties.Name");
            // One shows a text of the server; the name of a picture is given by the code.
            var known = control.Attributes().Any(attribute => attribute.Value is "Subject" or "Picture" && attribute.Name.LocalName == "Name");
            Check.That(isNamed || known, control.ToString()[..Math.Min(200, control.ToString().Length)]);
        }
        Check.That(count > 60, $"{count}");
    }

    /// <summary>The colours come from the theme, or a contrast theme could not replace them.</summary>
    public void NoColourIsWrittenInTheScreens()
    {
        foreach (var source in Sources("Wired.App", "*.xaml"))
            foreach (var attribute in XDocument.Parse(source).Descendants().Attributes().Where(attribute => attribute.Name.LocalName is "Foreground" or "Background" or "Fill" or "BorderBrush" or "Stroke"))
                Check.That(attribute.Value is "Transparent" || attribute.Value.StartsWith('{'), attribute.ToString());
    }

    /// <summary>Every reason the bridge gives for a connection that stops is explained in words.</summary>
    public void EveryReasonOfTheBridgeIsExplained()
    {
        var texts = Texts("en-US");
        var source = string.Concat(new[] { "Session.swift", "Link.swift", "Chats.swift", "Conversations.swift", "BoardsAndFiles.swift", "Attachments.swift", "Transfers.swift", "Folders.swift", "Administration.swift" }.Select(name => Repository.Read("Bridge", "Sources", "WiredBridge", name)));
        var codes = Codes().Matches(source).Select(match => match.Groups[1].Value).ToHashSet();
        Check.That(codes.Count > 15, string.Join(' ', codes));
        // Mistakes of the program rather than of the user, or of screens to come.
        foreach (var code in codes.Except(["no_such_question", "not_acceptable", "not_saved", "login", "server_error", "message_not_found", "not_readable", "already_open", "transfer_not_found", "cancelled"])) Check.That(texts.ContainsKey($"Reason_{code}"), code);
    }
}

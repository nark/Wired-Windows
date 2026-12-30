using System.Collections.ObjectModel;
using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>One connection to the server, and what it carries. A file has a connection of its own, with the name of its owner.</summary>
public sealed class ActivityModel : Observable
{
    private readonly ServerModel server;
    private Active told;
    internal ActivityModel(ServerModel server, Active told) => (this.server, this.told, Person) = (server, told, new(server, told.Person));

    public PersonModel Person { get; }
    public uint Id => told.Person.Id;
    public string Nick => Person.Nick;
    /// <summary>A linked server, there for what its users download.</summary>
    public bool IsServer => HasTransfer && server.Administration.Links.All.Any(link => link.Name == Nick) && server.Everyone().All(person => person.Id != Id);
    public bool HasTransfer => told.Transfer is not null;
    public bool IsUpload => told.Transfer == "upload";
    public string? Path => told.Path;
    public bool IsMeasured => HasTransfer && told is { Position: null or 0, Total: > 0 };
    public double Percent => told is { Total: { } total and > 0, Done: { } done } ? Math.Min(100, 100.0 * done / total) : 0;
    internal ulong Speed => told.Position is > 0 ? 0 : told.Speed ?? 0;

    public string Detail
    {
        get
        {
            if (!HasTransfer) return told.Person.Idle ? server.Texts.Format("Activity_Idle", server.ShortTime(DateTimeOffset.FromUnixTimeMilliseconds(told.Since))) : told.Person.Status.Length > 0 ? told.Person.Status : server.Texts["Activity_Here"];
            // The servers do not say which file to those who may not know.
            var what = string.IsNullOrEmpty(told.Path) ? server.Texts[IsUpload ? "Activity_SendsSome" : "Activity_ReceivesSome"] : server.Texts.Format(IsUpload ? "Activity_Sends" : "Activity_Receives", told.Path);
            if (told.Position is > 0 and var place) return $"{what} — {server.Texts.Format("Transfer_Queued", place)}";
            var size = ServerModel.SizeText(told.Total ?? 0);
            return $"{what} — {server.Texts.Format("Activity_Progress", ServerModel.SizeText(told.Done ?? 0), size, ServerModel.SizeText(Speed))}";
        }
    }

    public override string ToString() => $"{Nick}, {Detail}";

    internal void Update(Active now)
    {
        if (now == told) return;
        told = now;
        Person.Update(now.Person);
        Changed(string.Empty);
    }

    internal bool Fits(string search, bool onlyTransfers) => (!onlyTransfers || HasTransfer) && (search.Length == 0 || new[] { Nick, told.Person.Status, told.Path ?? "" }.Any(text => text.Contains(search, StringComparison.CurrentCultureIgnoreCase)));
}

/// <summary>What each one is doing on the server, asked for again as long as someone looks.</summary>
public sealed class ActivityList : Observable
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(2);
    private readonly ServerModel server;
    private readonly Dictionary<uint, ActivityModel> all = [];
    private string search = "";
    private bool onlyTransfers, isAsking, isComing;
    private long asked;

    internal ActivityList(ServerModel server, Action forgetSearch)
    {
        this.server = server;
        Shelf = new(server, "Activity_None", Ask)
        {
            Hides = () => Shown.Count > 0 || all.Count == 0 ? null
                : search.Length > 0 ? new(server.Texts.Format("Filter_Hides", search, all.Count), server.Texts["Filter_ShowAll"], () => { OnlyTransfers = false; forgetSearch(); })
                : new(server.Texts.Format("Activity_NoTransfer", all.Count), server.Texts["Filter_ShowAll"], () => { OnlyTransfers = false; forgetSearch(); }),
        };
    }

    public Shelf Shelf { get; }
    /// <summary>Everyone, whatever is looked for.</summary>
    internal IReadOnlyCollection<ActivityModel> All => all.Values;
    /// <summary>Told each time the list changes: the dashboard follows it too.</summary>
    internal event Action? Moved;
    /// <summary>Changed in place: a list made anew every two seconds could neither be read nor clicked.</summary>
    public ObservableCollection<ActivityModel> Shown { get; } = [];
    public bool OnlyTransfers { get => onlyTransfers; set { if (Set(ref onlyTransfers, value)) Show(); } }
    internal string Search { set { if (search != value) { search = value; Show(); } } }

    public string Summary
    {
        get
        {
            string Speed(bool isUpload) => ServerModel.SizeText(all.Values.Where(one => one.HasTransfer && one.IsUpload == isUpload).Aggregate(0ul, (sum, one) => sum + one.Speed));
            return server.Texts.Format("Activity_Summary", all.Values.Count(one => !one.HasTransfer), all.Values.Count(one => one is { HasTransfer: true, IsUpload: false }), Speed(false), all.Values.Count(one => one.IsUpload), Speed(true));
        }
    }

    private void Ask()
    {
        if (isAsking) return;
        isAsking = true;
        asked = server.Clock.GetTimestamp();
        server.Ask(new ActivityReadCommand(), problem =>
        {
            isAsking = false;
            if (problem is not null) { Shelf.Failed(problem); return; }
            AgainSoon();
        });
    }

    /// <summary>Not at once on a weak link: the answer holds the picture of each one, and must leave room for the rest.</summary>
    private void AgainSoon()
    {
        if (isComing) return;
        isComing = true;
        var wait = server.Clock.GetElapsedTime(asked) * 5;
        server.Thread.PostAfter(wait > Pause ? wait : Pause, () =>
        {
            isComing = false;
            if (server is { IsOnline: true, IsWatchingActivity: true }) Ask();
            // Asked for again the next time it is on screen.
            else Shelf.Expire();
        });
    }

    internal void Apply(ActivityEvent e)
    {
        foreach (var gone in all.Keys.Except(e.People.Select(one => one.Person.Id)).ToList()) all.Remove(gone);
        foreach (var one in e.People) if (all.TryGetValue(one.Person.Id, out var known)) known.Update(one); else all[one.Person.Id] = new(server, one);
        Show();
        Shelf.Loaded(all.Count > 0);
    }

    /// <summary>In the order they came, as in the chats: nobody moves while one reads.</summary>
    private void Show()
    {
        ActivityModel[] wanted = [.. all.Values.Where(one => one.Fits(search, onlyTransfers)).OrderBy(one => one.Id)];
        var kept = wanted.ToHashSet();
        for (var at = Shown.Count - 1; at >= 0; at--) if (!kept.Contains(Shown[at])) Shown.RemoveAt(at);
        for (var at = 0; at < wanted.Length; at++)
        {
            if (at < Shown.Count && Shown[at] == wanted[at]) continue;
            var from = Shown.IndexOf(wanted[at]);
            if (from >= 0) Shown.Move(from, at); else Shown.Insert(at, wanted[at]);
        }
        Changed(nameof(Summary));
        Shelf.Refresh();
        Moved?.Invoke();
    }

    internal void ConnectionLost()
    {
        isAsking = false;
        Shelf.Expire(forgetsContent: true);
        all.Clear();
        Show();
    }
}

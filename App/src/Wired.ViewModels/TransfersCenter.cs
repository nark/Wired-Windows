using System.Collections.ObjectModel;

namespace Wired.ViewModels;

/// <summary>The transfers of all the servers, for the button of the window and for the window of the transfers.</summary>
public sealed class TransfersCenter : Observable
{
    private readonly AppModel app;

    internal TransfersCenter(AppModel app)
    {
        this.app = app;
        ClearFinished = new(() => { foreach (var server in app.Servers) server.Transfers.ClearFinished.Execute(null); }, () => All.Any(transfer => transfer.IsOver && !transfer.IsPaused));
        PauseAll = new(() => { foreach (var transfer in All.Where(transfer => !transfer.IsOver).ToList()) transfer.Pause.Execute(null); }, () => All.Any(transfer => !transfer.IsOver));
        ResumeAll = new(() => { foreach (var transfer in All.Where(transfer => transfer is { IsPaused: true, CanRetry: true }).Reverse().ToList()) transfer.Retry.Execute(null); }, () => All.Any(transfer => transfer is { IsPaused: true, CanRetry: true }));
    }

    /// <summary>The last asked for first, whatever the server.</summary>
    public ObservableCollection<TransferModel> All { get; } = [];
    public bool HasAny => All.Count > 0;
    public bool HasNone => All.Count == 0;
    public int Running => All.Count(transfer => !transfer.IsOver);
    public bool HasRunning => Running > 0;
    public int Failed => All.Count(transfer => transfer.HasFailed);
    public Command ClearFinished { get; }
    public Command PauseAll { get; }
    public Command ResumeAll { get; }

    /// <summary>Of those whose size is known.</summary>
    public double Percent
    {
        get
        {
            var (done, total) = All.Where(transfer => !transfer.IsOver).Aggregate((Done: 0.0, Total: 0.0), (sum, transfer) => (sum.Done + transfer.Done, sum.Total + transfer.Total));
            return total <= 0 ? 0 : Math.Min(100, 100 * done / total);
        }
    }

    public string Summary
    {
        get
        {
            string Speed(bool isUpload) => ServerModel.SizeText((ulong)All.Where(transfer => transfer.IsRunning && transfer.IsUpload == isUpload).Sum(transfer => transfer.Speed));
            return HasRunning ? app.Texts.Format("Transfers_Summary", Running, Speed(false), Speed(true)) : HasAny ? app.Texts["Transfers_Quiet"] : app.Texts["Transfers_None"];
        }
    }

    /// <summary>What a screen reader says of the button.</summary>
    public string AccessibleName => $"{app.Texts["Transfers_Word"]}, {Summary}";

    internal void Added(TransferModel transfer) => All.Insert(0, transfer);
    internal void Removed(TransferModel transfer) => All.Remove(transfer);

    internal void Tell()
    {
        foreach (var name in new[] { nameof(HasAny), nameof(HasNone), nameof(Running), nameof(HasRunning), nameof(Failed), nameof(Percent), nameof(Summary), nameof(AccessibleName) }) Changed(name);
        foreach (var command in new[] { ClearFinished, PauseAll, ResumeAll }) command.Refresh();
    }
}

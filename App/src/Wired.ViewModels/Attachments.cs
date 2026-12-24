using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>
/// A picture or a file that came with a message. A picture shows by itself when that costs little; a
/// file is only fetched when asked for, and is never opened by this program.
/// </summary>
public sealed class AttachmentModel(ServerModel server, Attachment attachment) : Observable
{
    /// <summary>The server makes no preview of a large photo: it is then fetched whole, up to here.</summary>
    private const ulong LargestShown = 8 * 1024 * 1024;

    private bool isAsked, isBusy, hasFailed, isGone;
    private string? savedPath, problem;

    public Attachment Source => attachment;
    public string Name => attachment.Name.Length > 0 ? attachment.Name : server.Texts["Attachment_NoName"];
    public string SizeText => ServerModel.SizeText(attachment.Size);
    public bool IsImage => attachment.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
    /// <summary>Its place is kept while it comes: the messages do not jump.</summary>
    public double Ratio => attachment is { Width: > 0 and var width, Height: > 0 and var height } ? Math.Clamp((double)width / height, 0.4, 3) : 4.0 / 3;

    public byte[]? Preview => server.Previews.Find(attachment.Id);
    public bool ShowsPicture => IsImage && !hasFailed && (Preview is not null || CanShow);
    public bool ShowsFile => !ShowsPicture;
    private bool CanShow => attachment.Preview || attachment.Size <= LargestShown && !server.IsMetered;

    public bool IsBusy { get => isBusy; private set => Set(ref isBusy, value); }
    public string? SavedPath { get => savedPath; private set { if (Set(ref savedPath, value)) { Changed(nameof(IsSaved)); Changed(nameof(Detail)); } } }
    public bool IsSaved => savedPath is not null;
    public string Detail => problem ?? (savedPath is not null ? server.Texts.Format("Attachment_Saved", Path.GetFileName(savedPath)) : SizeText);
    public string AccessibleName => $"{Name}, {Detail}";
    public override string ToString() => Name;

    /// <summary>It is on screen.</summary>
    public void Show()
    {
        if (!IsImage || isAsked || Preview is not null || !CanShow || !server.IsOnline) return;
        isAsked = true;
        var store = server.App.Attachments;
        // Seen already, or sent from here: what is on this computer is not asked for again.
        var (hasReduced, hasWhole) = (store.HasPreview(attachment.Id), attachment.Size <= LargestShown && store.Has(attachment.Sha256));
        if (hasReduced || hasWhole)
        {
            byte[]? found = null;
            server.Thread.Aside(() => found = (hasReduced ? store.Preview(attachment.Id) : null) ?? (hasWhole ? store.Find(attachment.Sha256) : null), () =>
            {
                if (found is null) { Fetch(); return; }
                server.Previews.Keep(attachment.Id, found);
                Shown();
            });
            return;
        }
        Fetch();
    }

    private void Fetch()
    {
        if (!server.IsOnline) { isAsked = false; return; }
        var isWhole = !attachment.Preview;
        server.Ask(new AttachmentShowCommand(attachment.Id, isWhole), wrong =>
        {
            // Refused for want of a connection, it is asked for again the next time it shows.
            if (wrong is not null && !server.IsOnline) { isAsked = false; return; }
            hasFailed = wrong is not null || Preview is null;
            if (hasFailed) Ended(wrong ?? server.Reason("invalid_answer"));
            else if (Preview is { } data) Keep(data, isWhole);
            Changed(string.Empty);
        });
    }

    private void Keep(byte[] data, bool isWhole)
    {
        var store = server.App.Attachments;
        server.Thread.Aside(() => { if (isWhole) store.Keep(data, attachment.Sha256); else store.KeepPreview(data, attachment.Id); }, () => { });
    }

    /// <summary>The server keeps the files of a chat for a while only.</summary>
    public bool IsGone => isGone;
    /// <summary>A picture that did not come, and that may still.</summary>
    public bool CanTryAgain => IsImage && hasFailed && !isGone && !isBusy && server.IsOnline;
    public void TryAgain()
    {
        if (!CanTryAgain) return;
        (hasFailed, isAsked, problem) = (false, false, null);
        Changed(string.Empty);
        Show();
    }

    /// <summary>The file itself, from this computer or from the server. Null when it does not come.</summary>
    public void ShowWhole(Action<byte[]?> then)
    {
        if (server.Previews.Find(attachment.Id + "+") is { } known) { then(known); return; }
        if (!attachment.Preview && Preview is { } whole) { then(whole); return; }
        if (IsBusy) return;
        (IsBusy, problem) = (true, null);
        var store = server.App.Attachments;
        if (store.Has(attachment.Sha256))
        {
            byte[]? found = null;
            server.Thread.Aside(() => found = store.Find(attachment.Sha256), () => { IsBusy = false; if (found is null) ShowWhole(then); else then(found); });
            return;
        }
        server.WholeAsked.Add(attachment.Id);
        server.Ask(new AttachmentShowCommand(attachment.Id, true), wrong =>
        {
            server.WholeAsked.Remove(attachment.Id);
            Ended(wrong);
            var data = server.Previews.Find(attachment.Id + "+");
            if (data is not null) Keep(data, isWhole: true);
            then(data);
        });
    }

    public void Save(string folder)
    {
        if (IsBusy) return;
        (IsBusy, problem) = (true, null);
        var store = server.App.Attachments;
        if (store.Has(attachment.Sha256))
        {
            string? path = null;
            server.Thread.Aside(() => path = store.Find(attachment.Sha256) is { } data ? AttachmentStore.Save(folder, attachment.Name, data) : null, () =>
            {
                Ended(path is null ? server.Reason("cannot_write") : null);
                if (path is not null) SavedPath = path;
            });
            return;
        }
        server.Ask(new AttachmentSaveCommand(attachment.Id, attachment.Name.Length > 0 ? attachment.Name : "file", folder, attachment.Sha256), Ended);
    }

    private void Ended(string? wrong)
    {
        isGone = wrong is not null && wrong == server.Reason("file_not_found");
        (IsBusy, problem) = (false, isGone ? server.Texts["Attachment_Gone"] : wrong is null ? null : $"{wrong} {server.Texts["Attachment_Again"]}");
        Changed(nameof(Detail));
        Changed(nameof(AccessibleName));
    }

    /// <summary>Under another name, or elsewhere: where the user said.</summary>
    public void SaveAs(string path) => ShowWhole(data =>
    {
        if (data is null) return;
        var isWritten = false;
        server.Thread.Aside(() => isWritten = AttachmentStore.SaveAs(path, data), () => { Ended(isWritten ? null : server.Reason("cannot_write")); if (isWritten) SavedPath = path; });
    });

    internal void Shown() { hasFailed = false; Changed(string.Empty); }
    internal void Saved(string path) => SavedPath = path;
}

/// <summary>The pictures shown lately, up to a weight: a chat full of photos does not fill the memory.</summary>
internal sealed class PreviewCache(int limit = 40 * 1024 * 1024)
{
    private readonly LinkedList<(string Id, byte[] Data)> order = [];
    private readonly Dictionary<string, LinkedListNode<(string Id, byte[] Data)>> known = [];
    private long weight;

    public byte[]? Find(string id)
    {
        if (!known.TryGetValue(id, out var node)) return null;
        order.Remove(node);
        order.AddLast(node);
        return node.Value.Data;
    }

    public void Keep(string id, byte[] data)
    {
        Remove(id);
        known[id] = order.AddLast((id, data));
        weight += data.Length;
        while (weight > limit && order.Count > 1) Remove(order.First!.Value.Id);
    }

    public void Forget(string id) => Remove(id);

    private void Remove(string id)
    {
        if (!known.Remove(id, out var node)) return;
        order.Remove(node);
        weight -= node.Value.Data.Length;
    }
}

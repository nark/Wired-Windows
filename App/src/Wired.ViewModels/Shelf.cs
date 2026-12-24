namespace Wired.ViewModels;

/// <summary>Something is there and does not show, because of what was asked for: said in words, with a way to show it.</summary>
public sealed record Hiding(string Text, string? Way = null, Action? Take = null);

/// <summary>
/// Something that is asked to a server to be shown. Never an empty view without a word: it is coming,
/// there is nothing, or it did not come and here is why.
/// </summary>
public sealed class Shelf(ServerModel server, string emptyKey, Action load) : Observable
{
    private string? problem;

    public bool IsLoading { get; private set; }
    public bool IsLoaded { get; private set; }
    public bool HasContent { get; private set; }
    /// <summary>What a filter hides. An empty list never lets one believe that there is nothing.</summary>
    internal Func<Hiding?>? Hides { get; init; }
    private Hiding? Hidden => HasContent || IsLoaded && !IsLoading && problem is null ? Hides?.Invoke() : null;
    public string? WayText => Hidden?.Way;
    public bool HasWay => WayText is not null;
    public void TakeWay() => Hidden?.Take?.Invoke();

    /// <summary>What stands in the place of the content. Null when there is some.</summary>
    public string? Text => Hidden is { } hidden ? hidden.Text : HasContent ? null
        : problem ?? (IsLoading ? server.Texts["Shelf_Loading"] : IsLoaded ? server.Texts[emptyKey] : server.IsOnline ? server.Texts["Shelf_Loading"] : server.Texts["Talk_NotConnected"]);
    public bool HasText => Text is not null;
    public bool CanRetry => problem is not null && server.IsOnline;
    /// <summary>A failure while the former content is still there.</summary>
    public string? Problem => HasContent ? problem : null;

    /// <summary>The view is on screen: what it shows is asked for, unless it is there or on its way.</summary>
    public void Shown()
    {
        if (!IsLoaded && !IsLoading) Load();
    }

    public void Load()
    {
        if (!server.IsOnline) { Tell(); return; }
        (IsLoading, problem) = (true, null);
        Tell();
        load();
    }

    internal void Loaded(bool hasContent, bool isOver = true)
    {
        (HasContent, IsLoading, IsLoaded, problem) = (hasContent, !isOver, isOver || IsLoaded, null);
        Tell();
    }

    internal void Failed(string why)
    {
        // What is there may be old: the next time it is on screen, it is asked for again.
        (IsLoading, IsLoaded, problem) = (false, false, why);
        Tell();
    }

    /// <summary>To be asked for again. The former content stays until the new one is there.</summary>
    internal void Expire(bool forgetsContent = false)
    {
        (IsLoading, IsLoaded, problem) = (false, false, null);
        if (forgetsContent) HasContent = false;
        Tell();
    }

    /// <summary>What is looked for changed, or how much of it there is.</summary>
    internal void Refresh() => Tell();

    private void Tell()
    {
        foreach (var name in new[] { nameof(IsLoading), nameof(HasContent), nameof(Text), nameof(HasText), nameof(CanRetry), nameof(Problem), nameof(WayText), nameof(HasWay) }) Changed(name);
    }
}

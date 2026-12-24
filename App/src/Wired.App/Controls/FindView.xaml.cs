using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>What was found in the chats, or in the private messages.</summary>
public sealed partial class FindView : UserControl
{
    private TalkSearch? source;

    public FindView() => InitializeComponent();

    public TalkSearch? Source { get => source; set { if (source == value) return; source = value; Bindings.Update(); } }

    internal event Action? Opened;

    private void HitClicked(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not TalkHit hit || source is null) return;
        source.Open(hit);
        Opened?.Invoke();
    }
}

/// <summary>A field in which one looks while typing: asked for once the hand rests, or at once with Enter.</summary>
internal sealed class Finder
{
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer resting;

    internal Finder(AutoSuggestBox field, Action<string> find)
    {
        resting = field.DispatcherQueue.CreateTimer();
        (resting.Interval, resting.IsRepeating) = (TimeSpan.FromSeconds(0.4), false);
        resting.Tick += (_, _) => Trouble.Guard(() => find(field.Text), "a search being typed");
        field.QuerySubmitted += (_, e) => { resting.Stop(); find(e.QueryText); };
        field.TextChanged += (_, e) =>
        {
            resting.Stop();
            if (field.Text.Trim().Length == 0) find("");
            else if (e.Reason == AutoSuggestionBoxTextChangeReason.UserInput && field.Text.Trim().Length > 1) resting.Start();
        };
    }
}

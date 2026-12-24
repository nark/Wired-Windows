using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Wired.Desktop.Controls;

/// <summary>
/// One among many: the weeks of a server, or everyone who came to it. A menu would make a line for each before it opens;
/// here the lines are made as they are reached, and typing finds one.
/// </summary>
public sealed partial class PickList : UserControl
{
    private const int Many = 12;
    private sealed record Row(string? Value, string Text) { public override string ToString() => Text; }

    private readonly TextBlock shown = new() { TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 200 };
    private readonly DropDownButton button = new();
    private readonly TextBox search = new() { Margin = new(0, 0, 0, 8) };
    private readonly ListView list = new() { SelectionMode = ListViewSelectionMode.Single, IsItemClickEnabled = true, MaxHeight = 360, MinWidth = 260, MaxWidth = 420 };
    private readonly Flyout flyout = new() { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
    private IReadOnlyList<Row> rows = [];

    public PickList()
    {
        button.Content = shown;
        button.Flyout = flyout;
        flyout.Content = new StackPanel { Children = { search, list } };
        flyout.Opening += (_, _) => Fill();
        list.ItemClick += (_, clicked) => { flyout.Hide(); if (clicked.ClickedItem is Row row && row.Value != Value) Picked?.Invoke(row.Value); };
        search.TextChanged += (_, _) => Sift();
        Content = button;
    }

    /// <summary>What is chosen here: "Nickname".</summary>
    public string Title { get; set { field = value; Show(); } } = "";
    /// <summary>The words for "all". Without them, one is always chosen.</summary>
    public string? AllText { get; set { field = value; Show(); } }
    /// <summary>Asked for when it opens.</summary>
    internal Func<IReadOnlyList<KeyValuePair<string, string>>>? Values { get; set; }
    internal string? Value { get; private set; }
    /// <summary>Null: all.</summary>
    internal event Action<string?>? Picked;

    internal void Choose(string? value, string? text)
    {
        Value = value;
        shown.Text = text ?? AllText ?? "";
        Show();
    }

    private void Show()
    {
        if (Value is null) shown.Text = AllText ?? shown.Text;
        AutomationProperties.SetName(button, $"{Title}, {shown.Text}");
        ToolTipService.SetToolTip(button, Title);
        AutomationProperties.SetName(list, Title);
    }

    private void Fill()
    {
        rows = [.. AllText is { } all ? [new Row(null, all)] : Array.Empty<Row>(), .. (Values?.Invoke() ?? []).Select(value => new Row(value.Key, value.Value))];
        search.Text = "";
        search.PlaceholderText = Desk.Texts["Pick_Search"];
        AutomationProperties.SetName(search, Desk.Texts["Pick_Search"]);
        search.Visibility = Paint.ShownIf(rows.Count > Many);
        Sift();
    }

    private void Sift()
    {
        var wanted = search.Text.Trim();
        list.ItemsSource = wanted.Length == 0 ? rows : [.. rows.Where(row => row.Text.Contains(wanted, StringComparison.CurrentCultureIgnoreCase))];
        list.SelectedItem = rows.FirstOrDefault(row => row.Value == Value);
        if (list.SelectedItem is not null && wanted.Length == 0) list.ScrollIntoView(list.SelectedItem);
    }
}

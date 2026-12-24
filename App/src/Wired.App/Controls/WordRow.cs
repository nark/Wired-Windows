using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>A watched word, its colour by name, and what a message that holds it looks like.</summary>
public sealed partial class WordRow : UserControl
{
    private readonly TextBox word = new() { MaxLength = 100, VerticalAlignment = VerticalAlignment.Center };
    private readonly Choice color = new() { VerticalAlignment = VerticalAlignment.Center, Header = "" };
    private readonly Border shown = new() { CornerRadius = new(12), Padding = new(12, 6, 12, 7), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock sample = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button remove = new() { Content = new FontIcon { Glyph = "", FontSize = 14 }, Style = (Style)Application.Current.Resources["QuietButton"], VerticalAlignment = VerticalAlignment.Center };
    private WatchedRow? row;

    public WordRow()
    {
        foreach (var name in Enum.GetValues<WatchColor>()) color.Items.Add(Desk.Texts[$"Watch_{name}"]);
        shown.Child = sample;
        AutomationProperties.SetAccessibilityView(shown, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        AutomationProperties.SetName(word, Desk.Texts["Watch_Word"]);
        word.PlaceholderText = Desk.Texts["Watch_Word"];
        ToolTipService.SetToolTip(remove, Desk.Texts["Watch_Remove"]);
        // Written once the word is whole: one would be told of each of its beginnings.
        word.LostFocus += (_, _) => Commit();
        word.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) Commit(); };
        word.TextChanged += (_, _) => Show();
        color.Changed += () => { if (row is not null && color.SelectedIndex >= 0) row.Color = (WatchColor)color.SelectedIndex; Show(); };
        remove.Click += (_, _) => { if (row is not null) Removed?.Invoke(row); };
        var grid = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new() { Width = new(3, GridUnitType.Star) }, new() { Width = new(130) }, new() { Width = new(3, GridUnitType.Star) }, new() { Width = GridLength.Auto } } };
        foreach (var (part, column) in new (FrameworkElement, int)[] { (word, 0), (color, 1), (shown, 2), (remove, 3) }) { Grid.SetColumn(part, column); grid.Children.Add(part); }
        Content = grid;
    }

    public event Action<WatchedRow>? Removed;
    internal void Begin() => word.Focus(FocusState.Programmatic);
    internal void Commit() { if (row is not null) row.Word = word.Text; Show(); }

    public WatchedRow? Row
    {
        get => row;
        set
        {
            row = null;
            if (value is not null) (word.Text, color.SelectedIndex) = (value.Word, (int)value.Color);
            row = value;
            Show();
        }
    }

    private void Show()
    {
        sample.Text = word.Text.Trim() is { Length: > 0 } text ? text : Desk.Texts["Watch_Sample"];
        Marking.SetOf(shown, Math.Max(0, color.SelectedIndex) + 1);
        AutomationProperties.SetName(remove, $"{Desk.Texts["Watch_Remove"]} {word.Text}");
    }
}

/// <summary>A sign, and the emoji sent instead.</summary>
public sealed partial class SignRow : UserControl
{
    private readonly TextBox sign = new() { MaxLength = 20, IsSpellCheckEnabled = false }, emoji = new() { MaxLength = 20, IsSpellCheckEnabled = false };
    private readonly TextBlock problem = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCriticalBrush"] };
    private readonly Button remove = new() { Content = new FontIcon { Glyph = "", FontSize = 14 }, Style = (Style)Application.Current.Resources["QuietButton"] };
    private SmileyRow? row;

    public SignRow()
    {
        foreach (var (field, key) in new[] { (sign, "Smiley_Sign"), (emoji, "Smiley_Emoji") }) { AutomationProperties.SetName(field, Desk.Texts[key]); field.PlaceholderText = Desk.Texts[key]; }
        AutomationProperties.SetLiveSetting(problem, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        ToolTipService.SetToolTip(remove, Desk.Texts["Smiley_Remove"]);
        sign.TextChanged += (_, _) => { if (row is not null) row.Sign = sign.Text; Show(); };
        emoji.TextChanged += (_, _) => { if (row is not null) row.Emoji = emoji.Text; };
        remove.Click += (_, _) => { if (row is not null) Removed?.Invoke(row); };
        var arrow = new FontIcon { Glyph = "", FontSize = 14 };
        AutomationProperties.SetAccessibilityView(arrow, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        var grid = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new() { Width = new(140) }, new() { Width = GridLength.Auto }, new() { Width = new(110) }, new() { Width = GridLength.Auto }, new() } };
        foreach (var (part, column) in new (FrameworkElement, int)[] { (sign, 0), (arrow, 1), (emoji, 2), (remove, 3) }) { Grid.SetColumn(part, column); grid.Children.Add(part); }
        Content = new StackPanel { Spacing = 4, Children = { grid, problem } };
    }

    public event Action<SmileyRow>? Removed;
    /// <summary>Says what is wrong with it, among the others.</summary>
    internal Func<SmileyRow, string?>? Problem { get; set; }
    internal void Begin() => sign.Focus(FocusState.Programmatic);

    public SmileyRow? Row
    {
        get => row;
        set
        {
            row = null;
            if (value is not null) (sign.Text, emoji.Text) = (value.Sign, value.Emoji);
            row = value;
            Show();
        }
    }

    private void Show()
    {
        Views.Dialogs.Say(problem, row is not null && Problem?.Invoke(row) is { } key ? Desk.Texts[key] : null);
        AutomationProperties.SetName(remove, $"{Desk.Texts["Smiley_Remove"]} {sign.Text}");
    }
}

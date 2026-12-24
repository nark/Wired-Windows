using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>The usual emojis first, then all of them by kind, and a field to look for one. Typed or pasted in the field, one is taken too.</summary>
public sealed partial class EmojiPicker : UserControl
{
    private static readonly (string Kind, string Sign)[] Signs = [("usual", "👍"), ("smileys", "😀"), ("people", "👋"), ("animals", "🐻"), ("food", "🍔"), ("travel", "✈️"), ("activities", "⚽"), ("objects", "💡"), ("symbols", "❤️"), ("flags", "🏁")];

    public EmojiPicker()
    {
        InitializeComponent();
        foreach (var (kind, sign) in Signs)
        {
            var item = new SelectorBarItem { Text = sign, Tag = kind, MinWidth = 0, Padding = new(6, 4, 6, 6) };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, Desk.Texts[$"Emoji_Kind_{kind}"]);
            ToolTipService.SetToolTip(item, Desk.Texts[$"Emoji_Kind_{kind}"]);
            Kinds.Items.Add(item);
        }
        Kinds.SelectedItem = Kinds.Items[0];
        Loaded += (_, _) => Search.Focus(FocusState.Programmatic);
    }

    internal event Action<string>? Chosen;

    /// <summary>Under a button, for as long as one chooses.</summary>
    /// <param name="stays">Several may be wanted, in a text.</param>
    internal static void Ask(FrameworkElement at, Action<string> then, bool stays = false)
    {
        var picker = new EmojiPicker();
        var flyout = new Flyout { Content = picker };
        picker.Chosen += emoji => { if (!stays) flyout.Hide(); then(emoji); };
        flyout.ShowAt(at);
    }

    private void Show()
    {
        var looked = Search.Text.Trim();
        var kind = Kinds.SelectedItem?.Tag as string;
        IReadOnlyList<Emoji> found = looked.Length > 0 ? Emojis.Find(looked) : kind is null or "usual" ? [.. ReactionsModel.Usual.Select(emoji => Emojis.Of(emoji))] : Emojis.Kinds.First(known => known.Name == kind).All;
        All.ItemsSource = found;
        None.Visibility = Paint.ShownIf(found.Count == 0);
    }

    private void KindChosen(SelectorBar sender, SelectorBarSelectionChangedEventArgs e) { if (Search.Text.Length > 0) Search.Text = ""; else Show(); }

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        // Chosen in the panel of Windows, it goes at once.
        if (ReactionsModel.EmojiIn(Search.Text) is { } emoji) { Search.Text = ""; Chosen?.Invoke(emoji); return; }
        Show();
    }

    private void SearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        if (Search.Text.Trim().Length > 0 && All.Items is [Emoji first, ..]) Chosen?.Invoke(first.Text);
    }

    private void EmojiClicked(object sender, ItemClickEventArgs e) { if (e.ClickedItem is Emoji emoji) Chosen?.Invoke(emoji.Text); }
}

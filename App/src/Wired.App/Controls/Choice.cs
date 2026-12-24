using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Wired.Desktop.Controls;

/// <summary>
/// One among several, in a menu. A ComboBox of Windows changes when the wheel turns over it: in a page one scrolls,
/// that is how a right or a group is changed without being seen. This one changes by a click or by the keyboard only.
/// </summary>
public sealed partial class Choice : UserControl
{
    private readonly TextBlock header = new() { Margin = new(0, 0, 0, 8), Visibility = Visibility.Collapsed };
    private readonly TextBlock shown = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly DropDownButton button = new() { HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
    private int selected = -1;

    public Choice()
    {
        button.Content = shown;
        var menu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        menu.Opening += (_, _) => Fill(menu);
        button.Flyout = menu;
        Content = new StackPanel { Children = { header, button } };
        Items.CollectionChanged += (_, _) => Show();
        IsEnabledChanged += (_, _) => button.IsEnabled = IsEnabled;
    }

    /// <summary>Set by the texts of the language.</summary>
    public string Header { get => header.Text; set { header.Text = value; header.Visibility = Paint.Shown(value); Show(); } }
    public ObservableCollection<string> Items { get; } = [];
    public event Action? Changed;

    public int SelectedIndex { get => selected; set { if (selected == value) return; selected = value; Show(); Changed?.Invoke(); } }
    public string? SelectedItem { get => selected >= 0 && selected < Items.Count ? Items[selected] : null; set => SelectedIndex = value is null ? -1 : Items.IndexOf(value); }

    private void Show()
    {
        shown.Text = SelectedItem ?? "";
        AutomationProperties.SetName(button, $"{header.Text}, {shown.Text}");
    }

    private void Fill(MenuFlyout menu)
    {
        menu.Items.Clear();
        for (var index = 0; index < Items.Count; index++)
        {
            var place = index;
            var item = new RadioMenuFlyoutItem { Text = Items[index], IsChecked = index == selected, GroupName = "choice" };
            item.Click += (_, _) => SelectedIndex = place;
            menu.Items.Add(item);
        }
    }
}

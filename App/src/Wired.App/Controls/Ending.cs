using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>When a ban ends: some lengths made in advance, or a day and an hour.</summary>
public sealed partial class Ending : UserControl
{
    private readonly Choice length = new();
    private readonly CalendarDatePicker day = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TimePicker hour = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel moment = new() { Spacing = 8, Visibility = Visibility.Collapsed };

    public Ending()
    {
        foreach (var value in Enum.GetValues<BanLength>()) length.Items.Add(Desk.Texts[$"Moderation_{value}"]);
        length.SelectedIndex = (int)BanLength.Day;
        (day.Header, hour.Header) = (Desk.Texts["Moderation_EndDay"], Desk.Texts["Moderation_EndHour"]);
        AutomationProperties.SetName(day, Desk.Texts["Moderation_EndDay"]);
        AutomationProperties.SetName(hour, Desk.Texts["Moderation_EndHour"]);
        var tomorrow = DateTimeOffset.Now.AddDays(1);
        (day.MinDate, day.Date, hour.Time) = (DateTimeOffset.Now.Date, tomorrow, new(tomorrow.Hour, 0, 0));
        length.Changed += () => moment.Visibility = Paint.ShownIf(Length == BanLength.Until);
        moment.Children.Add(day);
        moment.Children.Add(hour);
        Content = new StackPanel { Spacing = 12, Children = { length, moment } };
    }

    /// <summary>Set by the texts of the language.</summary>
    public string Header { get => length.Header; set => length.Header = value; }
    private BanLength Length => (BanLength)Math.Max(0, length.SelectedIndex);
    internal BanEnd End => new(Length, Length == BanLength.Until && day.Date is { } chosen ? chosen.Date + hour.Time : null);
}

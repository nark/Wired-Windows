using Microsoft.UI.Xaml;
using Wired.ViewModels;

namespace Wired.Desktop.Controls;

/// <summary>What the lines of the dashboard show, from the XAML.</summary>
public static class Dashboarding
{
    public static Visibility CanBan(string? address) => Paint.Shown(address);
    public static Visibility CanOpen(AdministrationPart? part) => part is null ? Visibility.Collapsed : Visibility.Visible;
    public static string OpenText(AdministrationPart? part) => part is { } shown ? Desk.Texts[$"Dashboard_Open_{shown}"] : "";
}

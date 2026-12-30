using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

/// <summary>The other servers this one is linked to: what they share, and the invitations that wait.</summary>
public sealed partial class LinkedServersView : UserControl
{
    private ServerModel? server;

    public LinkedServersView() => InitializeComponent();

    /// <summary>What needs a dialog: "invite", "accept" or "unlink".</summary>
    internal event Action<LinkedServersModel, LinkedServerModel?, string>? Asked;
    internal LinkedServersModel? Model => server?.Administration.Links;
    internal ServerModel? Server { get => server; set { if (server == value) return; server = value; Bindings.Update(); } }

    private void Ask(string act, LinkedServerModel? one = null) { if (Model is { } model) Asked?.Invoke(model, one, act); }
    private void Refused(string? problem) { if (problem is not null) server?.Say(problem); }

    private void InviteClicked(object sender, RoutedEventArgs e) => Ask("invite");
    private void AcceptClicked(object sender, RoutedEventArgs e) => Ask("accept");
    private void UnlinkClicked(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).Tag is LinkedServerModel one) Ask("unlink", one); }
    private void ShowClicked(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).Tag is LinkedServerModel one) Model?.Show(one, Refused); }
    private void CancelClicked(object sender, RoutedEventArgs e) { if (((FrameworkElement)sender).Tag is InvitationModel one) Model?.Cancel(one, Refused); }
}

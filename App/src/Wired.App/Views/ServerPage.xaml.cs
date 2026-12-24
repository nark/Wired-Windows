using Microsoft.UI.Xaml.Controls;
using Wired.ViewModels;

namespace Wired.Desktop.Views;

/// <summary>What the window of one server holds.</summary>
public sealed partial class ServerPage : UserControl
{
    internal Hands Hands { get; }
    internal TitleBar Head => Bar;
    internal ServerView View => Shown;

    /// <param name="owner">Its window.</param>
    internal ServerPage(AppModel model, object owner, Action comeForward, Action close)
    {
        InitializeComponent();
        Hands = new(model, owner, comeForward, Root, Problem, Shown, () => Hands!.ShowTransfers());
        Hands.Key(Windows.System.VirtualKey.W, close);
    }

    private void PaneToggleRequested(TitleBar sender, object e) => Shown.TogglePane();
}

using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Wired.Desktop.Views;
using Wired.ViewModels;

namespace Wired.Desktop;

/// <summary>A server alone in its window. Closed, the server goes back to the main window: it stays connected, and what was being written is there.</summary>
internal sealed partial class ServerWindow : Window
{
    private readonly AppModel model;
    private readonly ServerPage page;
    private bool isOver;
    internal ServerModel Server { get; }
    internal Hands Hands => page.Hands;

    internal ServerWindow(AppModel model, ServerModel server)
    {
        (this.model, Server) = (model, server);
        SystemBackdrop = new MicaBackdrop();
        ExtendsContentIntoTitleBar = true;
        Content = page = new(model, this, () => Hands.ComeForward(this), () => { KeepPlace(); Close(); });
        SetTitleBar(page.Head);
        page.Head.IconSource = Desk.TitleIcon;
        Desk.Mark(AppWindow);
        if (AppWindow.Presenter is OverlappedPresenter presenter) (presenter.PreferredMinimumWidth, presenter.PreferredMinimumHeight) = (420, 420);
        Name();
        server.PropertyChanged += ServerChanged;
        page.View.Server = server;
        var taskbar = new Taskbar(model, WinRT.Interop.WindowNative.GetWindowHandle(this), server);
        var menus = new Menus(model, page.Hands, page.View, this, page.Whole, page.Strip, page.Close, move: null);
        Activated += (_, change) =>
        {
            var isActive = change.WindowActivationState != WindowActivationState.Deactivated;
            if (isActive) (Desk.Window, Desk.Near) = (AppWindow.Id, AppWindow);
            model.Front(server, isActive);
        };
        AppWindow.Closing += (_, _) => KeepPlace();
        Closed += (_, _) =>
        {
            isOver = true;
            server.PropertyChanged -= ServerChanged;
            // Out of this page before it is in another.
            Trouble.Guard(() => page.View.Server = null, "the end of a window");
            taskbar.Dispose();
            menus.Gone();
            OneDialog.Gone(this);
            if (Desk.Near == AppWindow && Desk.Main is { } main) (Desk.Window, Desk.Near) = (main.Id, main);
            Gone?.Invoke();
        };
        Place();
    }

    internal event Action? Gone;

    private void Name() => Title = page.Head.Title = Desk.Texts.Format("ServerWindow_Title", Server.Name);
    private void ServerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName is nameof(ServerModel.Name) or "") Name(); }

    /// <summary>Where it was; the first time, beside the one it comes from.</summary>
    private void Place()
    {
        if (model.PlaceOf(Server) is { } former) { Places.Put(AppWindow, former); return; }
        if (Desk.Near is not { } near) return;
        Places.Put(AppWindow, new(near.Position.X + 40, near.Position.Y + 40, near.Size.Width, near.Size.Height, false));
    }

    internal void KeepPlace() { if (!isOver) model.KeepPlace(Server, Places.Of(AppWindow, model.PlaceOf(Server))); }
}

/// <summary>The windows that show servers: the main one, and one for each server that was taken out of it. What is said about a server is said where it is shown.</summary>
internal sealed class Openings
{
    private readonly AppModel model;
    private readonly Hands main;
    private readonly FrameworkElement mainRoot;
    private readonly Dictionary<ServerModel, ServerWindow> apart = [];
    private readonly LinkOffer? offer;
    private bool isClosing, isAsking, wasOffered;

    internal Openings(AppModel model, Hands main, FrameworkElement mainRoot, LinkOffer? offer)
    {
        (this.model, this.main, this.mainRoot, this.offer) = (model, main, mainRoot, offer);
        model.ApartChanged += server => { if (server.IsApart) Open(server); else Close(server); };
        model.ForwardAsked += server => Of(server).ComeForward();
        // About no server: where the user is.
        model.Told += (text, server) => Of(server ?? model.Current).TellError(text);
        model.Announced += (text, server) => Of(server ?? model.Current).TellNews(text);
        model.QuestionAsked += server => { if (server.IsApart || server == model.Selected) Of(server).Show(server); };
        model.LinkAsked += _ => Next();
        model.InvitationAsked += _ => Next();
        OneDialog.Ended += () => mainRoot.DispatcherQueue.Later(Next, "a question that waited");
        mainRoot.Loaded += (_, _) => Next();
    }

    internal int Count => apart.Count;
    internal IEnumerable<ServerModel> Servers => apart.Keys;
    internal IEnumerable<ServerWindow> Shown => apart.Values;
    internal Hands Of(ServerModel? server) => server is not null && apart.TryGetValue(server, out var window) ? window.Hands : main;

    private void Open(ServerModel server)
    {
        if (apart.ContainsKey(server)) return;
        var window = apart[server] = new(model, server);
        // Closed by the user. By the model, it is not there any more.
        window.Gone += () => { if (apart.Remove(server) && !isClosing) model.BringBack(server); };
        window.Activate();
    }

    private void Close(ServerModel server)
    {
        if (!apart.Remove(server, out var window)) return;
        window.KeepPlace();
        window.Close();
    }

    internal void KeepPlaces() { foreach (var window in apart.Values) window.KeepPlace(); }

    /// <summary>The program ends: each server keeps its window for the next time.</summary>
    internal void CloseAll()
    {
        isClosing = true;
        foreach (var window in apart.Values.ToList()) window.Close();
    }

    /// <summary>What waits for an answer, one question after the other: an address, then, once, whether Wired opens the addresses of Windows.</summary>
    private async void Next()
    {
        // Started for an address: the window is not drawn yet.
        if (isAsking || OneDialog.IsOpen || !mainRoot.IsLoaded || isClosing) return;
        if (model.Link is { } request)
        {
            // The dialog ends a moment before its answer is taken: the same question must not come twice.
            isAsking = true;
            try { await Of(request.Server).Show(request); } finally { isAsking = false; }
            mainRoot.DispatcherQueue.Later(Next, "a question that waited");
            return;
        }
        if (model.Invitation is { } invitation)
        {
            isAsking = true;
            try { await Of(invitation.Server).Show(invitation); } finally { isAsking = false; invitation.Closed(); }
            mainRoot.DispatcherQueue.Later(Next, "a question that waited");
            return;
        }
        if (wasOffered || offer is null || !model.CanConnect || !offer.IsDue) return;
        wasOffered = true;
        var texts = Desk.Texts;
        List<string> parts = [texts["Links_AskText"], texts["Links_AskWhere"]];
        if (offer.Other is { } other) parts.Insert(1, texts.Format("Links_AskOther", other));
        var question = new ConfirmDialog(texts["Links_AskTitle"], string.Join("\n\n", parts), texts["Links_AskYes"], texts["Links_AskNo"]);
        // Wired closed under the question is no answer. Escape is one.
        var isRefused = false;
        question.CloseButtonClick += (_, _) => isRefused = true;
        var isAccepted = await main.Ask(question) == ContentDialogResult.Primary;
        if (isAccepted || isRefused) offer.Answer(isAccepted);
    }
}

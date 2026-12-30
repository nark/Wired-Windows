#if PICTURES
#pragma warning disable CA1416 // Only run on Windows 11, by Scripts\captures.ps1.
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Desktop;

/// <summary>
/// "--demo --captures folder --language fr": the windows as Windows shows them, title bar included, for the website and to
/// be looked at. One window at a time, never the screen. Needs a desktop. The theme is that of Windows: Scripts\captures.ps1
/// changes it, on a machine made for that. Never in the program for users.
/// </summary>
internal static class Captures
{
    private const int Width = 1280, Height = 800;
    private static string? After(string word) => Environment.GetCommandLineArgs().SkipWhile(argument => argument != word).Skip(1).FirstOrDefault();
    private static string? Folder => After("--captures");
    public static bool AreAsked => Folder is not null;

    /// <summary>Before the first text is read.</summary>
    public static void Prepare()
    {
        if (!AreAsked || After("--language") is not { } language) return;
        Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = language == "fr" ? "fr-FR" : "en-US";
        var culture = System.Globalization.CultureInfo.GetCultureInfo(language == "fr" ? "fr-FR" : "en-GB");
        (System.Globalization.CultureInfo.CurrentCulture, System.Globalization.CultureInfo.CurrentUICulture) = (culture, culture);
        (System.Globalization.CultureInfo.DefaultThreadCurrentCulture, System.Globalization.CultureInfo.DefaultThreadCurrentUICulture) = (culture, culture);
    }

    private static void Note(string text) => File.AppendAllText(Path.Combine(Folder!, "captures.txt"), text + "\n");

    public static async void Start(MainWindow window, AppModel model)
    {
        if (Folder is not { } folder) return;
#pragma warning disable CA1031 // Whatever it is, the script must see that it did not go to its end.
        try
        {
            Directory.CreateDirectory(folder);
            // The pointer over a button would colour it, and show what it does.
            SetCursorPos(0, 0);
            // Not the folder of whoever makes the pictures.
            if (Environment.GetEnvironmentVariable("PUBLIC") is { } common && Path.Combine(common, "Downloads") is var shared && Directory.Exists(shared))
                model.Preferences = model.Preferences with { DownloadFolder = Desk.ChosenDownloads = shared };
            model.Preferences = model.Preferences with { Nick = "Rose", Status = After("--language") == "fr" ? "Au jardin" : "In the garden" };
            window.AppWindow.Move(new(0, 0));
            window.ShowTitleAlone();
            Size(window, Width, Height);
            await Task.Delay(3_000);
            await Take(window, model);
            Note("end");
            // As a program that is closed, or the next one would say that this one was not.
            Trouble.End();
            Environment.Exit(0);
        }
        catch (Exception error) { Note($"FAULT {error}"); Environment.Exit(3); }
#pragma warning restore CA1031
    }

    /// <summary>The names are those of the pictures of the Mac client on the website, for those that have one there.</summary>
    private static async Task Take(MainWindow window, AppModel model)
    {
        var garden = model.Servers[0];
        model.Selected = garden;
        // Said once, at a first visit.
        foreach (var server in model.Servers) server.IsIdentityNew = false;
        // "--administration": its parts alone, to be looked at.
        if (Environment.GetCommandLineArgs().Contains("--administration"))
        {
            garden.Section = Section.Administration;
            foreach (var part in garden.Administration.Parts)
            {
                garden.Administration.Part = part;
                await Shoot(window, $"admin-{part.ToString().ToLowerInvariant()}", part == AdministrationPart.Dashboard ? 2_500 : 1_200);
            }
            AccountDraft? draft = null;
            garden.Administration.Edit(garden.Administration.Accounts.First(one => one.Name == "camille"), (found, _) => draft = found);
            await Task.Delay(700);
            if (draft is not null)
            {
                await Apart("admin-account-permissions", 820, 680, () => new Views.AccountEditor(draft), prepare: view => view.ShowRightsForPicture());
                await Apart("admin-account-limits", 820, 680, () => new Views.AccountEditor(draft), prepare: view => view.ShowLimitsForPicture());
            }
            return;
        }
        if (Environment.GetCommandLineArgs().Contains("--linked")) { await Linked(window, garden); return; }
        await Shoot(window, "public-chat", 1_500);
        // A thread of the boards shared in the chat, as a card: the server was asked what it is.
        await Shoot(window, "chat-card", 600);
        await Menu(window, garden.Chats[0].People.First(person => person.Nick == "Oskar"));

        garden.Section = Section.Messages;
        garden.Messages.Selected = garden.Messages.All.First(talk => talk.Nick == "Camille");
        await Shoot(window, "private-messages");

        garden.Section = Section.Boards;
        await Task.Delay(600);
        garden.Boards.SelectedBoard = garden.Boards.Boards[1];
        await Task.Delay(400);
        garden.Boards.SelectedThread = garden.Boards.Threads.First(thread => thread.HasReplies);
        await Shoot(window, "boards", 1_500);
        if (garden.Boards.SelectedThread is { } shared)
        {
            var words = After("--language") == "fr" ? "À lire avant samedi." : "Worth a read before Saturday.";
            await Ask(window, new Views.ChatAboutDialog(new ChatAbout(garden, SharedItem.Of(shared))), "chat-about", isAlone: false, prepare: dialog =>
            {
                static bool IsComment(DependencyObject element) => element is TextBox { Name: "Comment" };
                var comment = Within(dialog, IsComment) ?? Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(dialog.XamlRoot).Select(popup => popup.Child is { } child ? Within(child, IsComment) : null).FirstOrDefault(found => found is not null);
                if (comment is TextBox field) (field.Text, field.SelectionStart) = (words, words.Length);
                else Note("no comment field for chat-about");
            });
        }
        await Ask(window, new Views.BoardDialog(garden.Boards, null, garden.Boards.NewRights), "new-board", isAlone: false);

        garden.Section = Section.Files;
        await Task.Delay(800);
        garden.Files.Go("/Photos");
        await Task.Delay(500);
        garden.Files.Choose(garden.Files.Folder, [garden.Files.Folder.Entries[2]]);
        await Shoot(window, "files", 1_500);

        garden.Files.Find("a");
        await Shoot(window, "files-search", 1_500);
        garden.Files.Find("");

        // One that is over, others under way.
        garden.Files.Go("/");
        await Task.Delay(300);
        var there = garden.Files.Entries;
        FileCard? card = null;
        garden.Files.Look(there.First(file => file.Name.EndsWith(".pdf", StringComparison.Ordinal)), found => card = found);
        await Task.Delay(500);
        if (card is not null) await Apart("file-info", 520, 640, () => new Views.FileSheet(card));
        garden.Files.Download([there.First(file => file.Name.EndsWith(".pdf", StringComparison.Ordinal))], Desk.Downloads);
        await Task.Delay(9_500);
        garden.Files.Download([there.First(file => file.Name.EndsWith(".mp4", StringComparison.Ordinal)), there.First(file => file.Name == "Photos")], Desk.Downloads);
        await Apart("transfers", 620, 420, () => new Views.TransfersView(model.Transfers, isApart: true), 1_800);
        await Shoot(window, "files-transfers", 100);
        await Task.Delay(8_000);

        garden.Section = Section.Administration;
        garden.Administration.Part = AdministrationPart.Accounts;
        await Shoot(window, "accounts", 1_200);
        AccountDraft? account = null;
        garden.Administration.Edit(garden.Administration.Accounts.First(one => one.Name == "camille"), (found, _) => account = found);
        await Task.Delay(700);
        if (account is not null)
        {
            await Apart("account", 820, 680, () => new Views.AccountEditor(account));
            await Apart("accounts-permissions", 820, 680, () => new Views.AccountEditor(account), prepare: view => view.ShowRightsForPicture());
            await Apart("account-limits", 820, 680, () => new Views.AccountEditor(account), prepare: view => view.ShowLimitsForPicture());
        }
        garden.Administration.Part = AdministrationPart.Settings;
        await Shoot(window, "administration", 1_200);

        garden.Section = Section.About;
        await Shoot(window, "server-info");

        await Apart("preferences", 780, 620, () => new Views.PreferencesView(model));
        await Apart("settings-events", 780, 620, () => new Views.PreferencesView(model), prepare: view => view.ShowPage("Notices"));
        await Apart("about", 780, 620, () => new Views.PreferencesView(model), prepare: view => view.ShowPage("About"));
        model.Preferences = model.Preferences with { Directories = [new(Guid.NewGuid(), "Green Tracker", "tracker.example", ServerDraft.DefaultPort, "guest")] };
        await Apart("trackers", 560, 640, () =>
        {
            var browser = new TrackerBrowser(model);
            browser.Look();
            return new Views.TrackerView(browser, _ => { });
        });
        await Apart("favorite-edit", 560, 700, () => new Views.ServerEditor(model.DraftOf(garden), _ => true));
        await Apart("new-connection", 560, 700, () =>
        {
            var draft = model.NewDraft();
            (draft.Address, draft.Name, draft.Login, draft.Password) = ("library.example", "Old Library", "rose", "not a real one");
            return new Views.ServerEditor(draft, _ => true);
        }, prepare: view => { if (Within(view, element => element is PasswordBox) is PasswordBox secret) secret.Password = "not a real one"; });

        Pictures.NameTheUser(model);
        garden.Section = Section.Boards;
        await Shoot(window, "mention-elsewhere");
        garden.Section = Section.Chat;
        garden.Chats[0].Draft = "@";
        await Task.Delay(400);
        garden.Chats[0].Completion?.Update("@", 1);
        await Shoot(window, "mention");
        garden.Chats[0].Completion?.Close();
        garden.Chats[0].Draft = "";

        model.TakeApart(garden);
        await Task.Delay(1_200);
        if (window.Openings.Shown.FirstOrDefault() is { } alone)
        {
            alone.AppWindow.Move(new(0, 0));
            Size(alone, 900, 700);
            await Shoot(alone, "chat-apart", 1_000);
        }
        model.BringBack(garden);
        await Task.Delay(500);
        model.Selected = garden;
        var (address, old, other) = ("workshop.example:4871", string.Concat(Enumerable.Repeat("3f9a51c7e2084bd6", 4)), string.Concat(Enumerable.Repeat("b07c94e15d3f28a6", 4)));
        await Ask(window, new Views.TrustDialog(new(garden, new("picture", address, true, "identity_changed", old, other, old, other))), "identity-changed", isAlone: true);
        await Ask(window, new Views.TrustDialog(new(garden, new("picture", address, false, "identity_strict", old, other, old, other))), "identity-refused", isAlone: true);
        model.Selected = model.Servers[2];
        if (model.Servers[2].State == ServerState.Offline) model.Servers[2].Connect.Execute(null);
        await Shoot(window, "identity-question", 1_200);
    }

    /// <summary>"--linked": the linked servers and the boards they share alone, light then dark, to be looked at.</summary>
    private static async Task Linked(MainWindow window, ServerModel garden)
    {
        var root = (FrameworkElement)window.Content;
        var (links, boards) = (garden.Administration.Links, garden.Boards);
        foreach (var theme in new[] { ElementTheme.Light, ElementTheme.Dark })
        {
            root.RequestedTheme = theme;
            Task Dialog(ContentDialog dialog, string name, Action<ContentDialog>? prepare = null) { dialog.RequestedTheme = theme; return Ask(window, dialog, $"{theme}-{name}", isAlone: false, prepare); }
            garden.Section = Section.Administration;
            garden.Administration.Part = AdministrationPart.Links;
            await Shoot(window, $"{theme}-1-servers", 1_500);
            var invitation = links.NewInvitation();
            invitation.Address = "192.168.1.20";
            await Dialog(new Views.InviteDialog(invitation, _ => { }), "2-invite");
            invitation.Address = "garden.example";
            await Dialog(new Views.InviteDialog(invitation, _ => { }), "3-code", _ => invitation.Make());
            invitation.Cancel(_ => { });
            var acceptance = links.NewAcceptance();
            await Dialog(new Views.AcceptDialog(acceptance), "4-accept-blank");
            await Dialog(new Views.AcceptDialog(acceptance), "5-accept", dialog => { if (Field(dialog, "Code") is TextBox code) code.Text = DemoBridge.DemoCode; else acceptance.Text = DemoBridge.DemoCode; });
            garden.Section = Section.Boards;
            await Task.Delay(600);
            boards.SelectedBoard = boards.Boards.First(board => !board.IsShared && board.HasInside);
            ShareDraft? draft = null;
            boards.Share(boards.SelectedBoard, (found, _) => draft = found);
            await Task.Delay(400);
            if (draft is not null) await Dialog(new Views.ShareDialog(draft), "6-share");
            boards.SelectedBoard = boards.Boards.First(board => board is { IsShared: true, Name: "Tools" });
            await Task.Delay(400);
            boards.SelectedThread = boards.Threads.First(thread => thread.HasReplies);
            await Shoot(window, $"{theme}-7-reading", 1_500);
            boards.Fold(boards.Boards.First(board => board.IsShareRoot), true);
            boards.SelectedBoard = boards.Boards.First(board => !board.IsShared && board.HasInside);
            await Task.Delay(400);
            boards.SelectedThread = boards.Threads.FirstOrDefault(thread => thread.HasReplies);
            await Shoot(window, $"{theme}-8-also-read", 1_500);
            boards.Fold(boards.Boards.First(board => board.IsShareRoot), false);
        }
    }

    private static DependencyObject? Field(ContentDialog dialog, string name)
    {
        bool IsIt(DependencyObject element) => element is FrameworkElement one && one.Name == name;
        return Within(dialog, IsIt) ?? Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(dialog.XamlRoot).Select(popup => popup.Child is { } child ? Within(child, IsIt) : null).FirstOrDefault(found => found is not null);
    }

    /// <summary>The menu of a person. Kept in the window: beside it, it would be another one.</summary>
    private static async Task Menu(MainWindow window, PersonModel person)
    {
        if (Within(window.Content, element => element is ListView list && list.Items.Contains(person)) is not ListView people || people.ContainerFromItem(person) is not ListViewItem { ContentTemplateRoot: FrameworkElement { ContextFlyout: { } menu } row })
        {
            Note("no list of people for user-menu");
            return;
        }
        menu.ShouldConstrainToRootBounds = true;
        // Windows blurs what is behind a menu of its own; one that stays in the window would show it as it is.
        if (menu is MenuFlyout items)
        {
            items.MenuFlyoutPresenterStyle = new Style(typeof(MenuFlyoutPresenter));
            items.MenuFlyoutPresenterStyle.Setters.Add(new Setter(Control.BackgroundProperty, Application.Current.Resources["SolidBackgroundFillColorQuarternaryBrush"]));
        }
        menu.ShowAt(row);
        await Shoot(window, "user-menu");
        menu.Hide();
        await Task.Delay(300);
    }

    private static async Task Ask(MainWindow window, ContentDialog dialog, string name, bool isAlone, Action<ContentDialog>? prepare = null)
    {
        var root = (FrameworkElement)window.Content;
        dialog.XamlRoot = root.XamlRoot;
        var shown = dialog.ShowAsync();
        await Task.Delay(900);
        if (prepare is not null) { prepare(dialog); await Task.Delay(500); }
        Windows.Foundation.Rect? place = null;
        if (isAlone)
        {
            foreach (var popup in Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot))
            {
                if (popup.Child is { } child && Within(child, element => element is FrameworkElement { Name: "BackgroundElement" }) is FrameworkElement card)
                    place = card.TransformToVisual(null).TransformBounds(new(0, 0, card.ActualWidth, card.ActualHeight));
            }
            if (place is null) Note($"no place for {name}");
        }
        await Shoot(window, name, 200, place);
        dialog.Hide();
        await shown;
        await Task.Delay(300);
    }

    private static DependencyObject? Within(DependencyObject parent, Func<DependencyObject, bool> isWanted)
    {
        if (isWanted(parent)) return parent;
        for (var index = 0; index < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent); index++)
            if (Within(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, index), isWanted) is { } found) return found;
        return null;
    }

    /// <summary>A window beside the main one, as it opens for a user.</summary>
    private static async Task Apart<T>(string name, int width, int height, Func<T> make, int wait = 1_200, Action<T>? prepare = null) where T : UserControl, ISheet
    {
        T? made = null;
        Sheet.Show(name, width, height, () => made = make());
        if (Sheet.WindowOf(name) is { } sheet)
        {
            sheet.AppWindow.Move(new(0, 0));
            Size(sheet, width, height);
            if (prepare is not null && made is not null) { await Task.Delay(700); prepare(made); }
            await Shoot(sheet, name, wait);
        }
        Sheet.CloseAll();
        await Task.Delay(300);
    }

    private delegate nint Procedure(nint window, uint message, nint first, nint second, nuint number, nuint data);
    private static readonly Procedure Unlimited = (window, message, first, second, _, _) =>
    {
        var answer = DefSubclassProc(window, message, first, second);
        // WM_GETMINMAXINFO: the largest size, two numbers after eight others.
        if (message == 0x24) { Marshal.WriteInt32(second, 32, 10_000); Marshal.WriteInt32(second, 36, 10_000); }
        return answer;
    };

    private static nint Handle(Window window) => WinRT.Interop.WindowNative.GetWindowHandle(window);

    /// <summary>In points, as it is seen: Windows counts an invisible border around a window.</summary>
    private static void Size(Window window, int width, int height)
    {
        // Larger than the screen if need be: what Windows composes for a window is whole all the same.
        SetWindowSubclass(Handle(window), Unlimited, 1, 0);
        var scale = GetDpiForWindow(Handle(window)) / 96.0;
        var (wide, high) = ((int)(width * scale), (int)(height * scale));
        window.AppWindow.Resize(new(wide, high));
        if (DwmGetWindowAttribute(Handle(window), 9, out var seen, Marshal.SizeOf<Rect>()) != 0) return;
        window.AppWindow.Resize(new(2 * wide - (seen.Right - seen.Left), 2 * high - (seen.Bottom - seen.Top)));
    }

    private static async Task Shoot(Window window, string name, int wait = 900, Windows.Foundation.Rect? part = null)
    {
        window.Activate();
        SetForegroundWindow(Handle(window));
        await Task.Delay(wait);
        var path = Path.Combine(Folder!, $"{name}.png");
        var how = "window capture";
        SoftwareBitmap? picture = null;
#pragma warning disable CA1031 // The other way is tried, and which one served is written.
        try { picture = await Grab(window); } catch (Exception error) { how = $"PrintWindow, since {error.GetType().Name}: {error.Message}"; }
#pragma warning restore CA1031
        picture ??= Print(window);
        using (picture)
        using (var file = File.Create(path))
        {
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, file.AsRandomAccessStream());
            encoder.SetSoftwareBitmap(picture);
            if (part is { } wanted)
            {
                var scale = GetDpiForWindow(Handle(window)) / 96.0;
                // The picture begins at the frame, the places at what is inside of it.
                var inside = new Spot();
                ClientToScreen(Handle(window), ref inside);
                // The same above as beside: Windows counts the line at the top as a part of the inside, WinUI draws below it. One
                // point less on each side, or what is behind would show at the edge.
                var edge = DwmGetWindowAttribute(Handle(window), 9, out var frame, Marshal.SizeOf<Rect>()) == 0 ? inside.X - frame.Left : 0;
                encoder.BitmapTransform.Bounds = new BitmapBounds
                {
                    X = (uint)(Math.Round(wanted.X * scale) + edge + 2), Y = (uint)(Math.Round(wanted.Y * scale) + edge + 1),
                    Width = (uint)(Math.Round(wanted.Width * scale) - 3 - edge), Height = (uint)(Math.Round(wanted.Height * scale) - 2 - edge),
                };
            }
            await encoder.FlushAsync();
            Note($"ok {Path.GetFileName(path)}: {picture.PixelWidth} x {picture.PixelHeight}, scale {GetDpiForWindow(Handle(window)) / 96.0:0.00}, {how}");
        }
    }

    /// <summary>What Windows composes for this window alone, whatever is over it.</summary>
    private static async Task<SoftwareBitmap> Grab(Window window)
    {
        if (!GraphicsCaptureSession.IsSupported()) throw new NotSupportedException("no capture of windows here");
        await GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Programmatic);
        var item = GraphicsCaptureItem.TryCreateFromWindowId(new(window.AppWindow.Id.Value)) ?? throw new NotSupportedException("this window cannot be captured");
        using var device = Device();
        using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, item.Size);
        using var session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;
        await GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless);
        session.IsBorderRequired = false;
        var came = new TaskCompletionSource<SoftwareBitmap>(TaskCreationOptions.RunContinuationsAsynchronously);
        pool.FrameArrived += async (from, _) =>
        {
            using var frame = from.TryGetNextFrame();
            if (frame is null || came.Task.IsCompleted) return;
#pragma warning disable CA1031 // Given to who waits.
            try { came.TrySetResult(await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Premultiplied)); } catch (Exception error) { came.TrySetException(error); }
#pragma warning restore CA1031
        };
        session.StartCapture();
        return await came.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>The graphics card, or what Windows does without one.</summary>
    private static IDirect3DDevice Device()
    {
        nint made = 0;
        foreach (var kind in new[] { 1, 5 }) if (D3D11CreateDevice(0, kind, 0, 0x20, 0, 0, 7, out made, out _, out var context) == 0) { Marshal.Release(context); break; }
        if (made == 0) throw new NotSupportedException("no graphics device");
        try
        {
            var wanted = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(made, in wanted, out var shared));
            try
            {
                Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(shared, out var device));
                try { return WinRT.MarshalInspectable<IDirect3DDevice>.FromAbi(device); } finally { Marshal.Release(device); }
            }
            finally { Marshal.Release(shared); }
        }
        finally { Marshal.Release(made); }
    }

    /// <summary>The older way: the window draws itself again.</summary>
    private static SoftwareBitmap Print(Window window)
    {
        Marshal.ThrowExceptionForHR(DwmGetWindowAttribute(Handle(window), 9, out var seen, Marshal.SizeOf<Rect>()));
        GetWindowRect(Handle(window), out var whole);
        var (width, height) = (whole.Right - whole.Left, whole.Bottom - whole.Top);
        var screen = GetDC(0);
        var paper = CreateCompatibleDC(screen);
        var head = new Head { Size = Marshal.SizeOf<Head>(), Width = width, Height = -height, Planes = 1, Bits = 32 };
        var bitmap = CreateDIBSection(paper, in head, 0, out var bits, 0, 0);
        var former = SelectObject(paper, bitmap);
        try
        {
            if (!PrintWindow(Handle(window), paper, 2)) throw new InvalidOperationException("PrintWindow refused");
            var (wide, high) = (seen.Right - seen.Left, seen.Bottom - seen.Top);
            var pixels = new byte[wide * high * 4];
            for (var row = 0; row < high; row++) Marshal.Copy(bits + ((row + seen.Top - whole.Top) * width + seen.Left - whole.Left) * 4, pixels, row * wide * 4, wide * 4);
            for (var at = 3; at < pixels.Length; at += 4) pixels[at] = 255;
            return SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8, wide, high, BitmapAlphaMode.Premultiplied);
        }
        finally { SelectObject(paper, former); DeleteObject(bitmap); DeleteDC(paper); _ = ReleaseDC(0, screen); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Spot { public int X, Y; }
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ClientToScreen(nint window, ref Spot spot);
    [StructLayout(LayoutKind.Sequential)] private struct Head { public int Size, Width, Height; public short Planes, Bits; public int Compression, Image, X, Y, Used, Important, Colors; }
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PrintWindow(nint window, nint paper, uint how);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint paper);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint paper);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint paper, in Head head, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint paper, nint what);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(nint what);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteDC(nint paper);
    // By number, which every version of this library has.
    [DllImport("comctl32.dll", EntryPoint = "#410")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetWindowSubclass(nint window, Procedure procedure, nuint number, nuint data);
    [DllImport("comctl32.dll", EntryPoint = "#413")] private static extern nint DefSubclassProc(nint window, uint message, nint first, nint second);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int what, out Rect rect, int size);
    [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(nint adapter, int kind, nint software, uint flags, nint levels, uint count, uint version, out nint device, out int level, out nint context);
    [DllImport("d3d11.dll")] private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint shared, out nint device);
}
#endif

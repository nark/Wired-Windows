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
    private static int number;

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
            window.AppWindow.Move(new(0, 0));
            Size(window, Width, Height);
            await Task.Delay(3_000);
            await Take(window, model);
            Note("end");
            Environment.Exit(0);
        }
        catch (Exception error) { Note($"FAULT {error}"); Environment.Exit(3); }
#pragma warning restore CA1031
    }

    private static async Task Take(MainWindow window, AppModel model)
    {
        var garden = model.Servers[0];
        model.Selected = garden;
        await Shoot(window, "chat", 1_500);

        garden.Section = Section.Messages;
        garden.Messages.Selected = garden.Messages.All.First(talk => talk.Nick == "Camille");
        await Shoot(window, "messages");

        garden.Section = Section.Boards;
        await Task.Delay(600);
        garden.Boards.SelectedBoard = garden.Boards.Boards[1];
        await Task.Delay(400);
        garden.Boards.SelectedThread = garden.Boards.Threads.First(thread => thread.HasReplies);
        await Shoot(window, "boards", 1_500);

        garden.Section = Section.Files;
        await Task.Delay(800);
        garden.Files.Go("/Photos");
        await Task.Delay(500);
        garden.Files.Choose(garden.Files.Folder, [garden.Files.Folder.Entries[2]]);
        await Shoot(window, "files", 1_500);

        // One that is over, others under way.
        garden.Files.Go("/");
        await Task.Delay(300);
        var there = garden.Files.Entries;
        garden.Files.Download([there.First(file => file.Name.EndsWith(".pdf", StringComparison.Ordinal))], Desk.Downloads);
        await Task.Delay(9_500);
        garden.Files.Download([there.First(file => file.Name.EndsWith(".mp4", StringComparison.Ordinal)), there.First(file => file.Name == "Photos")], Desk.Downloads);
        await Apart("transfers", 620, 520, () => new Views.TransfersView(model.Transfers, isApart: true), 1_800);
        await Shoot(window, "files-transfers", 100);

        garden.Section = Section.Administration;
        garden.Administration.Part = AdministrationPart.Accounts;
        await Shoot(window, "accounts", 1_200);
        AccountDraft? account = null;
        garden.Administration.Edit(garden.Administration.Accounts.First(one => one.Name == "camille"), (found, _) => account = found);
        await Task.Delay(700);
        if (account is not null) await Apart("account", 820, 680, () => new Views.AccountEditor(account));
        garden.Administration.Part = AdministrationPart.Settings;
        await Shoot(window, "server-settings", 1_200);

        garden.Section = Section.About;
        await Shoot(window, "server-about");

        await Apart("preferences", 780, 620, () => new Views.PreferencesView(model));
        model.Preferences = model.Preferences with { Directories = [new(Guid.NewGuid(), "", "tracker.example", ServerDraft.DefaultPort, "guest")] };
        await Apart("trackers", 560, 640, () =>
        {
            var browser = new TrackerBrowser(model);
            browser.Look();
            if (browser.Rows.FirstOrDefault() is { } first) browser.Fold(first, true);
            return new Views.TrackerView(browser, _ => { });
        });
        await Apart("add-server", 560, 700, () => new Views.ServerEditor(model.NewDraft(), _ => true));

        garden.Section = Section.Chat;
        model.TakeApart(garden);
        await Task.Delay(1_200);
        if (window.Openings.Shown.FirstOrDefault() is { } alone)
        {
            Size(alone, 900, 700);
            await Shoot(alone, "chat-apart", 1_000);
        }
        model.BringBack(garden);
        await Task.Delay(500);
        model.Selected = model.Servers[2];
        if (model.Servers[2].State == ServerState.Offline) model.Servers[2].Connect.Execute(null);
        await Shoot(window, "identity-changed", 1_200);
    }

    /// <summary>A window beside the main one, as it opens for a user.</summary>
    private static async Task Apart<T>(string name, int width, int height, Func<T> make, int wait = 1_200) where T : UserControl, ISheet
    {
        Sheet.Show(name, width, height, make);
        if (Sheet.WindowOf(name) is { } sheet) await Shoot(sheet, name, wait);
        Sheet.CloseAll();
        await Task.Delay(300);
    }

    private static nint Handle(Window window) => WinRT.Interop.WindowNative.GetWindowHandle(window);

    /// <summary>In points, as it is seen: Windows counts an invisible border around a window.</summary>
    private static void Size(Window window, int width, int height)
    {
        var scale = GetDpiForWindow(Handle(window)) / 96.0;
        var (wide, high) = ((int)(width * scale), (int)(height * scale));
        window.AppWindow.Resize(new(wide, high));
        if (DwmGetWindowAttribute(Handle(window), 9, out var seen, Marshal.SizeOf<Rect>()) != 0) return;
        window.AppWindow.Resize(new(2 * wide - (seen.Right - seen.Left), 2 * high - (seen.Bottom - seen.Top)));
    }

    private static async Task Shoot(Window window, string name, int wait = 900)
    {
        window.Activate();
        SetForegroundWindow(Handle(window));
        await Task.Delay(wait);
        var path = Path.Combine(Folder!, $"{++number:00}-{name}.png");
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
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint window, int what, out Rect rect, int size);
    [DllImport("d3d11.dll")] private static extern int D3D11CreateDevice(nint adapter, int kind, nint software, uint flags, nint levels, uint count, uint version, out nint device, out int level, out nint context);
    [DllImport("d3d11.dll")] private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint shared, out nint device);
}
#endif

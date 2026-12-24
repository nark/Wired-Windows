using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Wired.ViewModels;

namespace Wired.Desktop;

/// <summary>What is not read, as a number on the button of the taskbar; and the button that calls, for those who wish it.</summary>
internal sealed unsafe partial class Taskbar : IDisposable
{
    private const int Side = 32;
    private static readonly Guid Class = new("56FDF344-FD6D-11d0-958A-006097C9A090"), Interface = new("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF");
    private readonly nint window;
    private readonly AppModel model;
    private readonly ServerModel? server;
    private readonly DispatcherQueueTimer soon;
    private nint list;
    private int shown;

    /// <param name="server">For the window of one server. Null: the main one, which tells of all of them, as the numbers beside them do.</param>
    public Taskbar(AppModel model, nint window, ServerModel? server = null)
    {
        (this.model, this.window, this.server) = (model, window, server);
        soon = DispatcherQueue.GetForCurrentThread().CreateTimer();
        (soon.Interval, soon.IsRepeating) = (TimeSpan.FromSeconds(0.3), false);
        soon.Tick += (_, _) => Trouble.Guard(Show, "the number on the taskbar");
        // A hundred messages at once are one drawing.
        model.UnreadChanged += soon.Start;
        model.Notices.Called += Call;
        soon.Start();
    }

    /// <summary>The window that shows the server calls, not all of them.</summary>
    private void Call(ServerModel? about)
    {
        if (server is null ? about is { IsApart: true } : about != server) return;
        // Until the window comes forward.
        var how = new Flashing { Size = (uint)sizeof(Flashing), Window = window, Flags = 0x2 | 0xC, Count = 3 };
        _ = FlashWindowEx(&how);
    }

    private void Show()
    {
        var count = Math.Max(0, server?.Unread ?? model.Unread);
        // The explorer forgets it when it starts again, but tells every window: too rare to be worth listening to.
        if (count == shown) return;
        if (list == 0)
        {
            var (kind, face) = (Class, Interface);
            nint made;
            if (CoCreateInstance(&kind, 0, 1, &face, &made) < 0) return;
            list = made;
            _ = ((delegate* unmanaged<nint, int>)(*(void***)list)[3])(list);
        }
        var icon = count == 0 ? 0 : Draw(count > 99 ? "99+" : $"{count}");
        var words = count == 0 ? "" : Desk.Texts.Format("Taskbar_Unread", count);
        // The eighteenth of ITaskbarList3: SetOverlayIcon.
        fixed (char* text = words) _ = ((delegate* unmanaged<nint, nint, nint, char*, int>)(*(void***)list)[18])(list, window, icon, text);
        if (icon != 0) _ = DestroyIcon(icon);
        shown = count;
    }

    /// <summary>A white number on a red disc. GDI draws the letters, in white on black: how white each point is says how much of it is letter.</summary>
    internal static nint Draw(string text)
    {
        var about = new Bitmap { Size = 40, Width = Side, Height = -Side, Planes = 1, Bits = 32 };
        uint* points;
        var screen = CreateCompatibleDC(0);
        var picture = CreateDIBSection(screen, &about, 0, &points, 0, 0);
        if (screen == 0 || picture == 0 || points is null) { _ = DeleteDC(screen); return 0; }
        var former = SelectObject(screen, picture);
        var font = CreateFont(text.Length switch { 1 => -24, 2 => -20, _ => -15 }, 0, 0, 0, 700, 0, 0, 0, 1, 0, 0, 4, 0, "Segoe UI");
        var formerFont = SelectObject(screen, font);
        _ = SetBkMode(screen, 1);
        _ = SetTextColor(screen, 0xFFFFFF);
        var place = new Area { Right = Side, Bottom = Side };
        _ = DrawText(screen, text, text.Length, &place, 0x1 | 0x4 | 0x20);
        _ = GdiFlush();
        for (var y = 0; y < Side; y++)
            for (var x = 0; x < Side; x++)
            {
                var ink = (points[y * Side + x] & 0xFF) / 255.0;
                var distance = Math.Sqrt(Math.Pow(x + 0.5 - Side / 2.0, 2) + Math.Pow(y + 0.5 - Side / 2.0, 2));
                var disc = Math.Clamp(Side / 2.0 - distance, 0, 1);
                uint Mixed(double colour) => (uint)Math.Round((colour + (255 - colour) * ink) * disc);
                points[y * Side + x] = (uint)Math.Round(255 * disc) << 24 | Mixed(196) << 16 | Mixed(43) << 8 | Mixed(28);
            }
        var mask = CreateBitmap(Side, Side, 1, 1, 0);
        var parts = new IconParts { IsIcon = 1, Mask = mask, Colour = picture };
        _ = SelectObject(screen, formerFont);
        _ = SelectObject(screen, former);
        var icon = CreateIconIndirect(&parts);
        foreach (var thing in new[] { font, picture, mask }) _ = DeleteObject(thing);
        _ = DeleteDC(screen);
        return icon;
    }

    public void Dispose()
    {
        soon.Stop();
        model.UnreadChanged -= soon.Start;
        model.Notices.Called -= Call;
        if (list != 0) _ = Marshal.Release(list);
        list = 0;
    }

    private struct Flashing { public uint Size; public nint Window; public uint Flags, Count, Pause; }
    private struct Area { public int Left, Top, Right, Bottom; }
    private struct Bitmap { public int Size, Width, Height; public short Planes, Bits; public int Compression, Weight, Across, Down, Used, Important; }
    private struct IconParts { public int IsIcon, X, Y; public nint Mask, Colour; }

    [LibraryImport("user32.dll")] private static partial int FlashWindowEx(Flashing* how);
    [LibraryImport("ole32.dll")] private static partial int CoCreateInstance(Guid* kind, nint outer, uint context, Guid* face, nint* made);
    [LibraryImport("user32.dll")] private static partial int DestroyIcon(nint icon);
    [LibraryImport("user32.dll")] private static partial nint CreateIconIndirect(IconParts* parts);
    [LibraryImport("user32.dll", EntryPoint = "DrawTextW", StringMarshalling = StringMarshalling.Utf16)] private static partial int DrawText(nint screen, string text, int length, Area* place, uint how);
    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleDC(nint like);
    [LibraryImport("gdi32.dll")] private static partial int DeleteDC(nint screen);
    [LibraryImport("gdi32.dll")] private static partial nint CreateDIBSection(nint screen, Bitmap* about, uint use, uint** points, nint section, uint offset);
    [LibraryImport("gdi32.dll")] private static partial nint CreateBitmap(int width, int height, uint planes, uint bits, nint points);
    [LibraryImport("gdi32.dll")] private static partial nint SelectObject(nint screen, nint thing);
    [LibraryImport("gdi32.dll")] private static partial int DeleteObject(nint thing);
    [LibraryImport("gdi32.dll")] private static partial int SetBkMode(nint screen, int mode);
    [LibraryImport("gdi32.dll")] private static partial uint SetTextColor(nint screen, uint colour);
    [LibraryImport("gdi32.dll")] private static partial int GdiFlush();
    [LibraryImport("gdi32.dll", EntryPoint = "CreateFontW", StringMarshalling = StringMarshalling.Utf16)] private static partial nint CreateFont(int height, int width, int slope, int turn, int weight, uint italic, uint underline, uint strike, uint letters, uint precision, uint clip, uint quality, uint family, string name);
}

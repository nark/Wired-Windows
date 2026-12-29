using System.Runtime.InteropServices;
using Wired.ViewModels;

namespace Wired.Desktop;

/// <summary>
/// The shortcut of Search Everywhere heard by Windows even when another program is in front, when the user asks for it in
/// Settings › Keyboard. It is the same as in the menus; Windows gives it to one program at a time, and says so when another
/// one has it.
/// </summary>
internal static unsafe partial class SystemShortcut
{
    public const string Action = "edit.search_everywhere";
    private const int Id = 0x5751, HotKey = 0x0312, Taken = 1409;
    private static nint window;
    private static AppModel? model;
    private static bool isRegistered;
    private static Action? pressed;

    /// <summary>Why it could not be given, in words; null when all is well.</summary>
    public static string? Refusal { get; private set; }
    /// <summary>It was given, or taken back, or refused.</summary>
    public static event Action? Changed;

    /// <summary>Once, with the main window, which hears it.</summary>
    public static void Start(AppModel app, nint main, Action whenPressed)
    {
        var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        // After the message of Windows, not inside it: a window is made there.
        (model, window, pressed) = (app, main, () => queue.Later(whenPressed, "the system-wide shortcut"));
        _ = SetWindowSubclass(main, &Heard, Id, 0);
        app.Shortcuts.Changed += () => Refresh(isAsked: false);
        Refresh(isAsked: false);
    }

    /// <summary>
    /// As the settings and the shortcut are now. Asked for by the user and refused by Windows, the choice is taken back and
    /// said; at the start, it is only said.
    /// </summary>
    public static void Refresh(bool isAsked)
    {
        if (model is null || window == 0) return;
        if (isRegistered) { _ = UnregisterHotKey(window, Id); isRegistered = false; }
        Refusal = null;
        var texts = Desk.Texts;
        if (model.Preferences.SearchesFromAnywhere)
        {
            if (model.Shortcuts.Of(Action) is not { Code: { } code } shortcut) Refusal = texts["Search_AnywhereNone"];
            else
            {
                var modifiers = (shortcut.Has(KeyModifiers.Alt) ? 1u : 0) | (shortcut.Has(KeyModifiers.Ctrl) ? 2u : 0) | (shortcut.Has(KeyModifiers.Shift) ? 4u : 0) | (shortcut.Has(KeyModifiers.Cmd) ? 8u : 0);
                // Held down, it is heard once.
                isRegistered = RegisterHotKey(window, Id, modifiers | 0x4000, (uint)code);
                if (!isRegistered)
                {
                    var error = Marshal.GetLastPInvokeError();
                    Refusal = texts.Format(error == Taken ? "Search_AnywhereTaken" : "Search_AnywhereRefused", shortcut.Display(texts));
                    Trouble.Step($"system-wide shortcut refused: {error}");
                    if (isAsked) model.Preferences = model.Preferences with { SearchesFromAnywhere = false };
                }
            }
        }
        Changed?.Invoke();
    }

    /// <summary>What it says in the settings, under the choice.</summary>
    public static string Note()
    {
        if (Refusal is { } refused) return refused;
        if (model?.Shortcuts.Of(Action) is not { } shortcut) return Desk.Texts["Search_AnywhereNone"];
        return Desk.Texts.Format("Search_AnywhereNote", shortcut.Display(Desk.Texts));
    }

    public static void Stop()
    {
        if (window == 0) return;
        if (isRegistered) _ = UnregisterHotKey(window, Id);
        _ = RemoveWindowSubclass(window, &Heard, Id);
        (isRegistered, window) = (false, 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static nint Heard(nint handle, uint message, nuint first, nint second, nuint id, nuint data)
    {
        if (message == HotKey && first == Id && pressed is { } act)
        {
            Trouble.Guard(act, "the system-wide shortcut");
            return 0;
        }
        return DefSubclassProc(handle, message, first, second);
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(nint window, int id);
    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowSubclass(nint window, delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> procedure, nuint id, nuint data);
    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RemoveWindowSubclass(nint window, delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nuint, nuint, nint> procedure, nuint id);
    [LibraryImport("comctl32.dll")]
    private static partial nint DefSubclassProc(nint window, uint message, nuint first, nint second);
}

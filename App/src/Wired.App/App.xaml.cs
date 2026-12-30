using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Wired.Bridge;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Desktop;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "The model ends with the window.")]
public sealed partial class App : Application
{
    private MainWindow? window;
    private AppModel? model;

    public App()
    {
#if PICTURES
        Captures.Prepare();
#endif
        // Before anything else: the Wired that is there takes the address, and this one leaves without having touched its files nor its log.
        if (IsForLink && Door.Give(LinkProgram.AddressIn(Arguments) ?? "", LetComeForward)) Environment.Exit(0);
        if (!IsDemonstration) Installed.TakeName();
        if (Arguments is [Installed.Leaving]) { Installed.Leave(DataFolder, Links); Environment.Exit(0); }
        // Two at once would write over each other's servers and messages. One that does not answer is not waited for.
        if (!IsDemonstration) presence = new($"{Installed.Folder}.running.{Session}");
        // Under a name the installer knows, for as long as something may be written.
        if (!IsDemonstration) sign = new($"{Installed.Id}.running");
#if PICTURES
        if (!IsDemonstration) UpdateTrial.RunIfAsked(sign);
#endif
        if (presence is { IsFirst: false } && Doorbell.Give("front", LetComeForward)) Environment.Exit(0);
        // At once: a first start takes seconds, during which one starts it again.
        if (!IsDemonstration)
        {
            var queue = DispatcherQueue.GetForCurrentThread();
            Doorbell.Listen(_ => queue.Later(Desk.ComeForward, "another Wired was started"), isAddress: false);
        }
        Trouble.Start(Path.Combine(DataFolder, "Logs"), $"Wired {Edition.Version}, .NET {Environment.Version} {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}, {Environment.OSVersion.Version}{(IsDemonstration ? ", demonstration" : "")}");
        UnhandledException += (_, error) =>
        {
            Trouble.Fault(error.Exception, "a screen", error.Message);
            // The page may be incomplete. The conversations, the transfers and what is being written are still there.
            error.Handled = true;
        };
#if PICTURES
        AppDomain.CurrentDomain.FirstChanceException += (_, error) => Pictures.Note(error.Exception);
#endif
#if PICTURES
        Pictures.Mark("program");
#endif
        InitializeComponent();
    }

    private static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Installed.Folder);
    /// <summary>Started by Windows for an address: whatever else the line holds is left out, since it comes from elsewhere.</summary>
    private static string[] Arguments { get; } = Environment.GetCommandLineArgs()[1..];
    private static bool IsForLink { get; } = LinkProgram.IsAsked(Arguments);
    private static bool IsDemonstration { get; } = !IsForLink && Arguments.Contains("--demo", StringComparer.OrdinalIgnoreCase);
    /// <summary>Null in the demonstration, which changes nothing on the computer, and in the trial of the updates.</summary>
    internal static LinkProgram? Links { get; } = IsDemonstration || Installed.IsTrial || Environment.ProcessPath is not { } path ? null : new(new LinkRegistry(), path, new LinkRegistry("wired3"));
    /// <summary>One for each session of each user.</summary>
    private static LinkDoor Door { get; } = new($"{Installed.Folder}.links.{Session}");
    /// <summary>Rung by a Wired that is started while this one is there: it only asks to come in front.</summary>
    private static LinkDoor Doorbell { get; } = new($"{Installed.Folder}.front.{Session}");
    /// <summary>None for the demonstration, which writes nothing.</summary>
    private readonly SinglePresence? presence, sign;
    /// <summary>Null in a program made without a key, and in the demonstration.</summary>
    internal static Updates? Updates { get; private set; }
    private static string Session => $"{Environment.UserDomainName}.{Environment.UserName}.{System.Diagnostics.Process.GetCurrentProcess().SessionId}";

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (SynchronizationContext.Current is { } usual) SynchronizationContext.SetSynchronizationContext(new GuardedContext(usual));
#pragma warning disable CA1031 // Without a window there would be nothing to see, and nothing to close.
        try { Launch(); }
        catch (Exception error)
        {
            Trouble.Fault(error, "the start");
            _ = MessageBox(0, $"{Desk.Texts["Trouble_Start"]}\n\n{Trouble.Folder}", "Wired", 0x10);
            Environment.Exit(1);
        }
#pragma warning restore CA1031
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int MessageBox(nint owner, string text, string title, uint kind);

    /// <summary>Only the program the user acts in may put a window in front: it hands that right over.</summary>
    private static void LetComeForward(System.IO.Pipes.NamedPipeClientStream pipe) { if (GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var other)) _ = AllowSetForegroundWindow(other); }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint process);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint process);

    private void Launch()
    {
        var thread = new QueueThread(DispatcherQueue.GetForCurrentThread());
        var texts = new Texts();
        var isDemonstration = IsDemonstration;
        var address = LinkProgram.AddressIn(Arguments);
        Desk.Texts = texts;
        if (isDemonstration)
        {
            DemoBridge.IsInEnglish = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "fr";
            var store = new DemoStore().WithMessages();
            model = new(new DemoBridge
            {
                Later = thread.PostAfter,
                HasLinks = true,
#if PICTURES
                IsQuiet = Captures.AreAsked,
#endif
            }, store, store, store, store, texts, thread);
        }
        else
        {
            var folder = DataFolder;
            var sealer = new Dpapi();
            var secrets = new UserSecrets(Path.Combine(folder, "secrets.json"), sealer);
            var bridge = new LateBridge();
            model = new(bridge, new ServerFile(Path.Combine(folder, "servers.json")), secrets, new HistoryFiles(Path.Combine(folder, "History"), sealer), new PreferenceFile(Path.Combine(folder, "preferences.json")), texts, thread);
            // The window first: the library is large, and Windows examines it at length the first time.
            model.Errors.Keep(Path.Combine(folder, "errors.dat"), sealer);
            Load(bridge, () => OpenBridge(folder, secrets), model, thread);
            Links?.Refresh();
        }
        (Desk.WidthOf, Desk.KeepWidth) = (model.WidthOf, model.KeepWidth);
        model.Faulted += (error, where) => Trouble.Fault(error, where);
        model.Steps += Trouble.Step;
#if PICTURES
        Pictures.Mark("launched");
        if (Pictures.Check(model, () => new MainWindow(model, texts, isDemonstration))) return;
#endif
        window = new(model, texts, isDemonstration);
#if PICTURES
        Pictures.Mark("window made");
#endif
        if (!isDemonstration && UpdateSource.Of(typeof(App).Assembly) is { } source && int.TryParse(Edition.Name.Build, out var build))
        {
            var shown = window;
            Updates = new(model, source, new UpdateWeb(), new UpdateHost(shown.MayClose, shown.Close), Path.Combine(DataFolder, "Updates"), build, System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64", Edition.Name.Version.Contains("-beta.", StringComparison.Ordinal));
            shown.Follow(Updates);
        }
        if (Arguments.Contains(Installed.NotUpdated)) window.TellNotUpdated();
        var toasts = new Toasts(model, isDemonstration);
        var queue = DispatcherQueue.GetForCurrentThread();
        if (!isDemonstration) Door.Listen(heard => queue.Later(() => { if (!model.FollowFromOutside(heard)) Desk.ComeForward(); }, "an address from another program"));
        var taskbar = new Taskbar(model, WinRT.Interop.WindowNative.GetWindowHandle(window));
        window.Closed += (_, _) => { Door.Dispose(); Doorbell.Dispose(); presence?.Dispose(); toasts.Dispose(); taskbar.Dispose(); Updates?.Dispose(); model.Dispose(); Trouble.End(); sign?.Dispose(); };
        window.Activate();
        model.OpenFormerWindows();
        // Once the window is there: the servers can take their time.
        if (!isDemonstration) TrackerBrowser.Offer(model);
        Updates?.Start();
        if (model.CanConnect) thread.Post(model.Start);
        if (address is not null) thread.Post(() => model.FollowFromOutside(address));
#if PICTURES
        Pictures.Start(window, model);
        Captures.Start(window, model);
#endif
    }

    private void Load(LateBridge bridge, Func<NativeBridge> open, AppModel model, QueueThread thread) => Task.Run(() =>
    {
        try { bridge.Give(open()); }
#pragma warning disable CA1031 // Whatever it is, the window must say that it cannot connect.
        catch (Exception error)
#pragma warning restore CA1031
        {
            if (error is not (DllNotFoundException or BadImageFormatException or EntryPointNotFoundException or BridgeException)) Trouble.Fault(error, "loading the library");
            thread.Post(() =>
            {
                // Said in plain words, in the window that is there already.
                window?.Explain(error.Message);
                model.Obstacle = error is DllNotFoundException ? Obstacle.Missing : Obstacle.OtherVersion;
            });
        }
    });

    private static NativeBridge OpenBridge(string folder, UserSecrets secrets)
    {
        var key = secrets.StorageKey() ?? [];
        try
        {
            return new(new(folder, Path.Combine(AppContext.BaseDirectory, "wired.xml"), "Wired for Windows", Edition.Name.Version, Edition.Name.Build), key);
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);
        }
    }
}

/// <summary>After what the user does and what is drawn: the events of a busy server never hold the window.</summary>
internal sealed class QueueThread(DispatcherQueue queue) : IInterfaceThread
{
    public void Post(Action action) => queue.Later(action, "the queue", DispatcherQueuePriority.Low);

    public async void Aside(Action work, Action then)
    {
        await Task.Run(work);
        // Back on the thread that asked: that of the window.
        then();
    }

    /// <summary>Held until they ring: Windows does not hold them for us, and one that is swept away never rings.</summary>
    private readonly HashSet<DispatcherQueueTimer> waiting = [];

    public void PostAfter(TimeSpan delay, Action action)
    {
        var timer = queue.CreateTimer();
        (timer.Interval, timer.IsRepeating) = (delay, false);
        timer.Tick += (_, _) => { timer.Stop(); waiting.Remove(timer); Trouble.Guard(action, "a timer"); };
        waiting.Add(timer);
        timer.Start();
    }
}

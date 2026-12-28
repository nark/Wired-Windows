using Microsoft.UI.Dispatching;
using Wired.ViewModels;

namespace Wired.Desktop;

/// <summary>
/// No error of a page ends the program. What Windows calls us for passes through here: the queue of the window,
/// its timers, what follows an "await", and what the screens do not catch themselves. Each error is written
/// in the log, told in plain words, and the rest goes on.
/// </summary>
internal static class Trouble
{
    private static FaultLog? log;
    private const int MostWaiting = 20;
    [ThreadStatic] private static bool isTelling;
    [ThreadStatic] private static Queue<(Exception Error, string Where, string? More)>? waiting;

    /// <summary>One more, not told before. On the thread it happened on.</summary>
    public static event Action? Told;
    public static string Folder { get; private set; } = "";
    public static bool WasCut => log?.WasCut == true;

    public static void Start(string folder, string about)
    {
        Folder = folder;
        log = new(folder, about);
        AppDomain.CurrentDomain.FirstChanceException += (_, error) =>
        {
            // Those that are part of the life of a network and of a disk.
            if (isTelling || error.Exception is OperationCanceledException or IOException or UnauthorizedAccessException) return;
            isTelling = true;
            try { log?.Seen(error.Exception, Environment.StackTrace); } finally { isTelling = false; }
            TellWhatWaits();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, error) => { if (error.ExceptionObject is Exception found) Fault(found, "outside of the window"); };
        TaskScheduler.UnobservedTaskException += (_, error) => { Fault(error.Exception, "a task nobody waits for"); error.SetObserved(); };
    }

    public static void End() => log?.Dispose();
    public static void Step(string what) => log?.Step(what);

    public static void Fault(Exception error, string where, string? more = null)
    {
        // The thread of a window goes on with its queue each time it waits for something: an error can come in the middle of
        // another one. It is told after it.
        if (isTelling) { if ((waiting ??= new()).Count < MostWaiting) waiting.Enqueue((error, where, more)); return; }
        Tell(error, where, more);
        TellWhatWaits();
    }

    private static void TellWhatWaits()
    {
        // Bounded: telling of an error could itself make one each time.
        for (var count = 0; count < MostWaiting && waiting is { } rest && rest.TryDequeue(out var next); count++) Tell(next.Error, next.Where, next.More);
    }

    private static void Tell(Exception error, string where, string? more)
    {
        isTelling = true;
        try { if (log?.Fault(error, where, more) != false) Told?.Invoke(); }
#pragma warning disable CA1031 // Telling of an error must not be another one.
        catch (Exception) { }
#pragma warning restore CA1031
        finally { isTelling = false; }
    }

    public static void Guard(Action action, string where)
    {
#pragma warning disable CA1031 // Everything, precisely.
        try { action(); } catch (Exception error) { Fault(error, where); }
#pragma warning restore CA1031
    }

    /// <summary>False when it went wrong.</summary>
    public static bool Guard(Func<bool> question, string where)
    {
        var answer = false;
        Guard(() => { answer = question(); }, where);
        return answer;
    }

    /// <summary>An error in the queue of a window ends the program, and no event of the application tells of it.</summary>
    public static void Later(this DispatcherQueue queue, Action action, string where, DispatcherQueuePriority priority = DispatcherQueuePriority.Normal) => queue.TryEnqueue(priority, () => Guard(action, where));
}

/// <summary>What follows an "await", and the errors of the methods nobody waits for: they come back by here.</summary>
internal sealed class GuardedContext(SynchronizationContext inner) : SynchronizationContext
{
    public override void Post(SendOrPostCallback call, object? state) => inner.Post(_ => Trouble.Guard(() => call(state), "after a wait"), null);
    public override void Send(SendOrPostCallback call, object? state) => inner.Send(call, state);
    public override SynchronizationContext CreateCopy() => new GuardedContext(inner);
}

/// <summary>Known before anything else is made: the log begins with it.</summary>
internal static class Edition
{
    public static ReleaseName Name { get; } = ReleaseName.Of(typeof(Edition).Assembly);
    /// <summary>The number, and which build it is.</summary>
    public static string Version => Name.Whole;
}

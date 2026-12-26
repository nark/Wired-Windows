#if PICTURES
using System.Runtime.InteropServices;
using Wired.ViewModels;
using Wired.ViewModels.Demo;

namespace Wired.Desktop;

/// <summary>
/// "--update-trial report folder": looks for a new version, installs it as after a click, and closes, with the real list, installer
/// and start of the new version, but without a window, which a remote shell cannot show. The new version, started by the
/// installer, finds WIRED_UPDATE_TRIAL and only writes that it is there.
/// Never in the program for users.
/// </summary>
internal static class UpdateTrial
{
    private sealed class Pump : IInterfaceThread
    {
        private readonly System.Collections.Concurrent.BlockingCollection<Action> waiting = [];
        public void Post(Action action) => waiting.Add(action);
        public void PostAfter(TimeSpan delay, Action action) => _ = Task.Delay(delay).ContinueWith(_ => Post(action), TaskScheduler.Default);
        public void Aside(Action work, Action then) => _ = Task.Run(() => { work(); Post(then); });
        public bool RunOne(int milliseconds) { if (!waiting.TryTake(out var action, milliseconds)) return false; action(); return true; }
    }

    public static void RunIfAsked(IDisposable? sign)
    {
        var words = Environment.GetCommandLineArgs();
        var report = Environment.GetEnvironmentVariable("WIRED_UPDATE_TRIAL");
        void Say(string line) => File.AppendAllText(report!, $"{DateTime.Now:HH:mm:ss.f} {line}\n");
        if (words is not [_, "--update-trial", var path, var data, ..])
        {
            if (report is null) return;
            Say($"started {Edition.Name.Version}+{Edition.Name.Build} {string.Join(' ', words[1..])}, {(Installed.IsHere ? "installed" : "portable")}");
            sign?.Dispose();
            Environment.Exit(0);
            return;
        }
        report = path;
        Environment.SetEnvironmentVariable("WIRED_UPDATE_TRIAL", path);
        var isCancelled = words.Contains("cancel");
        var keepsOpen = words.Contains("busy");
        // That of the windows would wait for this very thread.
        SynchronizationContext.SetSynchronizationContext(null);
        var (pump, store) = (new Pump(), new DemoStore());
        var model = new AppModel(new DemoBridge { Later = pump.PostAfter, IsQuiet = true }, store, store, store, store, Desk.Texts, pump);
        var isOver = false;
        if (UpdateSource.Of(typeof(App).Assembly) is not { } source) { Say("made without a key: no updates"); Environment.Exit(0); return; }
        using var web = new UpdateWeb();
        using var updates = new Updates(model, source, web, new UpdateHost(() => Task.FromResult(!keepsOpen), () => isOver = true), data, int.Parse(Edition.Name.Build, null), RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64", isBeta: true);
        Say($"this is {Edition.Name.Version}+{Edition.Name.Build}, {(Installed.IsHere ? "installed" : "portable")}");
        updates.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Updates.State)) Say($"{updates.State} {updates.Problem}"); };
        updates.Check.Execute(null);
        for (var start = Environment.TickCount64; !isOver && Environment.TickCount64 - start < 300_000;)
        {
            pump.RunOne(100);
            if (updates.State == UpdateState.Available && !isCancelled)
            {
                Say($"found {updates.Found!.Build} {updates.Found.Name}, {updates.Found.Notes.Count} notes");
                if (keepsOpen && updates.Percent > 0) break;
                if (updates.IsPortable) { Say("portable: the page of the downloads would open"); break; }
                updates.Install.Execute(null);
            }
            if (isCancelled && updates.State == UpdateState.Available) { if (updates.Percent > 0) break; Say("found, to be given up"); updates.Install.Execute(null); }
            if (isCancelled && updates is { IsDownloading: true, Percent: > 0 }) { updates.Cancel.Execute(null); isCancelled = false; keepsOpen = true; while (updates.State != UpdateState.Available) pump.RunOne(100); Say("given up"); break; }
            if (updates.State is UpdateState.UpToDate or UpdateState.Failed) break;
        }
        Say($"closes, {(Directory.Exists(data) ? Directory.GetFileSystemEntries(data).Length : 0)} left in the folder of the updates");
        model.Dispose();
        sign?.Dispose();
        Environment.Exit(0);
    }
}
#endif

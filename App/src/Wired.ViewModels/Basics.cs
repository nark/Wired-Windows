using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace Wired.ViewModels;

/// <summary>Something the interface watches. Everything here is used on the thread of the interface alone.</summary>
public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Changed(name);
        return true;
    }
}

/// <summary>A list that can change as a whole: told once, not once for each of its ten thousand lines.</summary>
public sealed class LongList<T> : System.Collections.ObjectModel.ObservableCollection<T>
{
    public void Replace(IEnumerable<T> all)
    {
        Items.Clear();
        foreach (var item in all) Items.Add(item);
        OnPropertyChanged(new(nameof(Count)));
        OnPropertyChanged(new("Item[]"));
        OnCollectionChanged(new(System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
    }

    /// <summary>
    /// The same list, brought up to date in place: neither what is chosen in it nor the place where one is moves.
    /// When nearly all of it changes, it is told once as a whole.
    /// </summary>
    public void Become(IReadOnlyList<T> wanted)
    {
        var (kept, there) = (wanted.ToHashSet(), this.ToHashSet());
        var (gone, come) = (this.Count(item => !kept.Contains(item)), wanted.Count(item => !there.Contains(item)));
        if (Count == 0 || gone + come > 200) { if (Count > 0 || wanted.Count > 0) Replace(wanted); return; }
        for (var at = Count - 1; at >= 0 && gone > 0; at--) if (!kept.Contains(this[at])) { RemoveAt(at); gone--; }
        var moves = 0;
        for (var at = 0; at < wanted.Count; at++)
        {
            if (at < Count && EqualityComparer<T>.Default.Equals(this[at], wanted[at])) continue;
            if (!there.Contains(wanted[at])) { Insert(at, wanted[at]); continue; }
            // Another order altogether.
            if (++moves > 50) { Replace(wanted); return; }
            Move(IndexOf(wanted[at]), at);
        }
    }
}

public sealed class Command(Action run, Func<bool>? canRun = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => canRun?.Invoke() ?? true;
    public void Execute(object? parameter) { if (CanExecute(parameter)) run(); }
    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>The thread of the interface.</summary>
public interface IInterfaceThread
{
    void Post(Action action);
    /// <summary>Once, a little later.</summary>
    void PostAfter(TimeSpan delay, Action action);
    /// <summary>Slow work away from it, then what follows on it.</summary>
    void Aside(Action work, Action then);
}

/// <summary>The texts of the user's language. A key without a text gives the key.</summary>
public interface ITexts
{
    bool Has(string key);
    string this[string key] { get; }
    string Format(string key, params object[] values);
}

/// <summary>
/// Brings the events of the bridge to the thread of the interface, a few at a time so that the window
/// keeps answering. Full, it makes the bridge wait, and the servers with it: nothing piles up.
/// </summary>
public sealed class EventPump(IInterfaceThread thread, Action<Wired.Bridge.BridgeEvent> handle, int capacity = 512) : IDisposable
{
    private const int AtOnce = 64;
    private readonly Queue<Wired.Bridge.BridgeEvent> waiting = new();
    private readonly object gate = new();
    private bool isPosted;
    private bool isClosed;

    /// <summary>On the thread of the bridge.</summary>
    public void Add(Wired.Bridge.BridgeEvent received)
    {
        lock (gate)
        {
            while (waiting.Count >= capacity && !isClosed) Monitor.Wait(gate);
            if (isClosed) return;
            waiting.Enqueue(received);
            if (isPosted) return;
            isPosted = true;
        }
        thread.Post(Drain);
    }

    private void Drain()
    {
        for (var count = 0; count < AtOnce; count++)
        {
            Wired.Bridge.BridgeEvent next;
            lock (gate)
            {
                if (isClosed || !waiting.TryDequeue(out next!))
                {
                    isPosted = false;
                    return;
                }
                Monitor.PulseAll(gate);
            }
            handle(next);
        }
        // The rest after what the user does meanwhile.
        thread.Post(Drain);
    }

    /// <summary>To be called before the bridge is closed: closing waits for the event under way, which may be waiting here.</summary>
    public void Dispose()
    {
        lock (gate)
        {
            isClosed = true;
            waiting.Clear();
            Monitor.PulseAll(gate);
        }
    }
}

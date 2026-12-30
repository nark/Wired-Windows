using Wired.Bridge;

namespace Wired.ViewModels;

/// <summary>
/// The library, while it is still being loaded: tens of megabytes, which Windows examines the first
/// time. The window is there meanwhile; what is asked waits its turn. Used on the thread of the interface.
/// </summary>
public sealed class LateBridge : IWiredBridge
{
    // Far from those of the library, so that a mistake would show.
    private const ulong First = 1UL << 62;

    private readonly Lock gate = new();
    private readonly List<Action<IWiredBridge>> waiting = [];
    private readonly Dictionary<ulong, ulong> real = [], given = [], requests = [];
    private readonly Action<BridgeEvent> hear;
    private IWiredBridge? bridge;
    private ulong last = First;
    private bool isOver;

    public LateBridge() => hear = Hear;
    /// <summary>The library is loaded.</summary>
    internal bool IsThere { get { lock (gate) return bridge is not null; } }
    public event Action<BridgeEvent>? Received;

    /// <summary>It is there: what was asked meanwhile is asked now, in the same order.</summary>
    public void Give(IWiredBridge loaded)
    {
        loaded.Received += hear;
        lock (gate)
        {
            if (!isOver)
            {
                bridge = loaded;
                held = [];
                foreach (var asked in waiting) asked(loaded);
                waiting.Clear();
            }
        }
        if (bridge != loaded) { loaded.Dispose(); return; }
        // Told while it was being asked, before its numbers were known here.
        for (var index = 0; ; index++)
        {
            BridgeEvent next;
            lock (gate)
            {
                if (index >= held!.Count) { held = null; return; }
                next = held[index];
            }
            Hear(next, isHeld: true);
        }
    }

    private List<BridgeEvent>? held;
    private void Hear(BridgeEvent told) => Hear(told, isHeld: false);

    private void Hear(BridgeEvent told, bool isHeld)
    {
        lock (gate)
        {
            if (!isHeld && held is not null) { held.Add(told); return; }
            if (given.TryGetValue(told.Session, out var session)) told = told with { Session = session };
            told = told switch
            {
                RequestDoneEvent done when requests.Remove(done.Request, out var request) => done with { Request = request },
                RequestFailedEvent failed when requests.Remove(failed.Request, out var request) => failed with { Request = request },
                _ => told,
            };
        }
        // Outside of the lock: it may wait for room.
        Received?.Invoke(told);
    }

    public ulong OpenSession(SessionConfiguration configuration, ReadOnlySpan<byte> password)
    {
        lock (gate)
        {
            if (bridge is not null) return bridge.OpenSession(configuration, password);
            var (session, secret) = (++last, password.ToArray());
            waiting.Add(loaded =>
            {
                try
                {
                    var number = loaded.OpenSession(configuration, secret);
                    (real[session], given[number]) = (number, session);
                }
                // Too many, or an address it does not take: told as the library tells of a connection that fails.
                catch (BridgeException) { ThreadPool.QueueUserWorkItem(_ => Received?.Invoke(new ConnectionEvent("stopped", configuration.Host, 0, 0, "failed") { Session = session })); }
                finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(secret); }
            });
            return session;
        }
    }

    public void CloseSession(ulong session)
    {
        lock (gate)
        {
            if (bridge is null) { waiting.Add(loaded => { if (real.TryGetValue(session, out var number)) loaded.CloseSession(number); }); return; }
            bridge.CloseSession(real.GetValueOrDefault(session, session));
        }
    }

    public ulong Send(ulong session, BridgeCommand command)
    {
        lock (gate)
        {
            if (bridge is not null) return bridge.Send(real.GetValueOrDefault(session, session), command);
            var request = ++last;
            waiting.Add(loaded =>
            {
                var number = real.TryGetValue(session, out var known) ? loaded.Send(known, command) : 0;
                if (number != 0) requests[number] = request;
                else ThreadPool.QueueUserWorkItem(_ => Received?.Invoke(new RequestFailedEvent(request, "not_connected", "") { Session = session }));
            });
            return request;
        }
    }

    // While it is being loaded nobody has said anything yet, and nobody is there to be named.
    public IReadOnlyList<TextPlace> Find(MentionsQuestion question) { lock (gate) return bridge?.Find(question) ?? []; }
    public CompletionAnswer Complete(CompletionQuestion question) { lock (gate) return bridge?.Complete(question) ?? new([], 0, 0); }
    public InvitationAnswer Read(InvitationQuestion question) { lock (gate) return bridge?.Read(question) ?? new(); }

    public void Dispose()
    {
        IWiredBridge? loaded;
        lock (gate) { (isOver, loaded) = (true, bridge); waiting.Clear(); }
        // Not under the lock: it waits for the event under way, which may want it.
        loaded?.Dispose();
    }
}

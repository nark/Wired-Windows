using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Wired.Bridge;

/// <summary>What the view models need of the bridge: the library, or a stand-in in the tests.</summary>
public interface IWiredBridge : IDisposable
{
    /// <summary>Called on a thread of the bridge, one event at a time. Must not wait for a thread that calls the bridge.</summary>
    event Action<BridgeEvent>? Received;

    ulong OpenSession(SessionConfiguration configuration, ReadOnlySpan<byte> password);

    /// <summary>Does nothing for a session that is closed already.</summary>
    void CloseSession(ulong session);

    /// <summary>The number that <see cref="RequestDoneEvent"/> or <see cref="RequestFailedEvent"/> will carry; 0 when it could not be asked.</summary>
    ulong Send(ulong session, BridgeCommand command);

    /// <summary>Where a text names someone, the "@" included. The rule is that of every Wired client, in the library. Answered at once.</summary>
    IReadOnlyList<TextPlace> Find(MentionsQuestion question);
    /// <summary>The nicknames that complete what is being typed; none when there is nothing to complete. Answered at once.</summary>
    CompletionAnswer Complete(CompletionQuestion question);
    /// <summary>What an invitation to link two servers says, from its code or its link; without anything when the text is neither. Answered at once.</summary>
    InvitationAnswer Read(InvitationQuestion question);
}

public sealed class BridgeException(BridgeStatus status) : Exception($"The bridge answered {status}.")
{
    public BridgeStatus Status { get; } = status;
}

public sealed record BridgeOptions(string DataFolder, string Specification, string ApplicationName, string ApplicationVersion, string ApplicationBuild);

/// <summary>The Wired library, WiredBridge.dll, beside the program.</summary>
public sealed unsafe class NativeBridge : IWiredBridge
{
    private readonly GCHandle self;
    private readonly ulong engine;
    private int isDisposed;

    public event Action<BridgeEvent>? Received;

    /// <summary>Called for an event that is not the one of the contract, or whose handling failed. Nothing goes back to the library.</summary>
    public event Action<string, Exception>? Failed;

    /// <param name="storageKey">32 bytes kept secret by the program, the same at each start; empty to do without offline messages.</param>
    /// <exception cref="BridgeException">The library refused.</exception>
    /// <exception cref="DllNotFoundException">The library is not there, or something it needs.</exception>
    public NativeBridge(BridgeOptions options, ReadOnlySpan<byte> storageKey)
    {
        if (NativeMethods.wired_bridge_version() >> 16 != NativeMethods.VersionMajor) throw new BridgeException(BridgeStatus.IncompatibleVersion);
        self = GCHandle.Alloc(this);
        ulong opened = 0;
        int status;
        fixed (byte* folder = Text(options.DataFolder), specification = Text(options.Specification), name = Text(options.ApplicationName),
               version = Text(options.ApplicationVersion), build = Text(options.ApplicationBuild), key = storageKey)
        {
            var native = new EngineOptions
            {
                size = (uint)sizeof(EngineOptions), version_major = NativeMethods.VersionMajor, data_folder = folder, specification = specification,
                application_name = name, application_version = version, application_build = build, storage_key = key, storage_key_length = (nuint)storageKey.Length,
            };
            status = NativeMethods.wired_engine_open(&native, &OnEvent, (void*)GCHandle.ToIntPtr(self), &opened);
        }
        if (status != 0)
        {
            self.Free();
            throw new BridgeException((BridgeStatus)status);
        }
        engine = opened;
    }

    /// <summary>UTF-8, ended by a zero.</summary>
    private static byte[] Text(string text)
    {
        if (text.Contains('\0')) throw new ArgumentException("A text for the library holds a zero.", nameof(text));
        return Encoding.UTF8.GetBytes(text + "\0");
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnEvent(void* context, ulong session, byte* name, byte* json, nuint length)
    {
        // An exception that reached the library would end the program.
        NativeBridge? bridge = null;
        var text = "";
        try
        {
            bridge = GCHandle.FromIntPtr((nint)context).Target as NativeBridge;
            text = Marshal.PtrToStringUTF8((nint)name) ?? "";
            // What the library gives is only valid until this returns: it is read here.
            var received = Contract.Decode(text, new ReadOnlySpan<byte>(json, checked((int)length)));
            if (received is not null) bridge?.Received?.Invoke(received with { Session = session });
        }
#pragma warning disable CA1031 // Everything, precisely.
        catch (Exception error)
        {
            try { bridge?.Failed?.Invoke(text, error); } catch { }
        }
#pragma warning restore CA1031
    }

    public ulong OpenSession(SessionConfiguration configuration, ReadOnlySpan<byte> password)
    {
        ObjectDisposedException.ThrowIf(isDisposed != 0, this);
        var json = Contract.Encode(configuration);
        ulong session = 0;
        fixed (byte* content = json, secret = password)
        {
            var status = NativeMethods.wired_session_open(engine, content, (nuint)json.Length, secret, (nuint)password.Length, &session);
            if (status != 0) throw new BridgeException((BridgeStatus)status);
        }
        return session;
    }

    public void CloseSession(ulong session) => _ = NativeMethods.wired_session_close(session);

    public ulong Send(ulong session, BridgeCommand command)
    {
        var json = Contract.Encode(command);
        ulong request = 0;
        fixed (byte* name = Text(command.CommandName), content = json)
        {
            var status = (BridgeStatus)NativeMethods.wired_session_send(session, name, content, (nuint)json.Length, &request);
            // The program and the contract disagree: a mistake to be seen at once, not one of the user.
            if (status is BridgeStatus.InvalidJson or BridgeStatus.UnknownCommand) throw new BridgeException(status);
        }
        return request;
    }

    public IReadOnlyList<TextPlace> Find(MentionsQuestion question) => Contract.DecodeMentionsAnswer(Ask(Contract.MentionsFind, Contract.Encode(question)))?.Places ?? [];
    public CompletionAnswer Complete(CompletionQuestion question) => Contract.DecodeCompletionAnswer(Ask(Contract.MentionsComplete, Contract.Encode(question))) ?? new([], 0, 0);
    public InvitationAnswer Read(InvitationQuestion question) => Contract.DecodeInvitationAnswer(Ask(Contract.InvitationRead, Contract.Encode(question))) ?? new();

    [ThreadStatic] private static byte[]? answer;

    /// <summary>What needs neither an engine nor a server: the library answers before it returns, on this thread.</summary>
    private static byte[] Ask(string question, byte[] json)
    {
        answer = null;
        BridgeStatus status;
        fixed (byte* name = Text(question), content = json) status = (BridgeStatus)NativeMethods.wired_ask(name, content, (nuint)json.Length, &OnAnswer, null);
        // As for a command: a mistake to be seen at once.
        return status == BridgeStatus.Ok && answer is { } given ? given : throw new BridgeException(status);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnAnswer(void* context, byte* json, nuint length) => answer = new ReadOnlySpan<byte>(json, checked((int)length)).ToArray();

    /// <summary>Waits for the event under way, if any; none follows. Must not be called from <see cref="Received"/>.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref isDisposed, 1) != 0) return;
        // Freed only once the library promises not to call again.
        if ((BridgeStatus)NativeMethods.wired_engine_close(engine) == BridgeStatus.Ok) self.Free();
    }
}

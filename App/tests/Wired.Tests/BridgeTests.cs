using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Wired.Bridge;

namespace Wired.Tests;

/// <summary>NativeMethods.cs says the same as wired_bridge.h.</summary>
internal sealed partial class HeaderTests
{
    private static readonly string Header = CommentPattern().Replace(Repository.Read("Bridge", "Sources", "CWiredBridge", "include", "wired_bridge.h"), " ");

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)] private static partial Regex CommentPattern();
    [GeneratedRegex(@"^(\w+) WIRED_CALL (wired_\w+)\(([^;]*)\);", RegexOptions.Multiline)] private static partial Regex FunctionPattern();
    [GeneratedRegex(@"#define WIRED_([A-Z_]+) (\d+)")] private static partial Regex NumberPattern();
    [GeneratedRegex(@"typedef struct wired_engine_options \{(.*?)\}", RegexOptions.Singleline)] private static partial Regex StructurePattern();
    [GeneratedRegex(@"typedef void \(WIRED_CALL \*wired_event_callback\)\((.*?)\);", RegexOptions.Singleline)] private static partial Regex CallbackPattern();

    /// <summary>"const uint8_t *password" gives ("byte*", "password").</summary>
    private static (string Kind, string Name) Parameter(string text)
    {
        var words = text.Replace("*", " * ", StringComparison.Ordinal).Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries).Where(word => word != "const").ToArray();
        var kind = words[0] switch
        {
            "uint64_t" => "UInt64", "uint32_t" => "UInt32", "int32_t" => "Int32", "size_t" => "UIntPtr", "uint8_t" or "char" => "Byte", "void" => "Void",
            "wired_engine_options" => "EngineOptions", "wired_event_callback" or "wired_answer_callback" => "callback", var other => throw new InvalidOperationException($"unknown kind {other}"),
        };
        return (kind + (words.Contains("*") ? "*" : ""), words[^1]);
    }

    public void TheFunctionsAreThoseOfTheHeader()
    {
        var declared = FunctionPattern().Matches(Header).ToDictionary(match => match.Groups[2].Value, match => match);
        var known = typeof(NativeMethods).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly).ToDictionary(method => method.Name);
        Check.Same(8, declared.Count);
        Check.Same(string.Join(' ', declared.Keys.Order()), string.Join(' ', known.Keys.Order()));
        foreach (var (name, function) in declared)
        {
            var method = known[name];
            Check.Same(Parameter(function.Groups[1].Value + " result").Kind, method.ReturnType.Name);
            var wanted = function.Groups[3].Value.Trim() == "void" ? [] : function.Groups[3].Value.Split(',').Select(Parameter).ToArray();
            var found = method.GetParameters().Select(parameter => (parameter.ParameterType.IsFunctionPointer ? "callback" : parameter.ParameterType.Name, parameter.Name!)).ToArray();
            Check.Same(string.Join(", ", wanted), string.Join(", ", found));
        }
    }

    public void TheCallbackIsThatOfTheHeader()
    {
        var wanted = CallbackPattern().Match(Header).Groups[1].Value.Split(',').Select(text => Parameter(text).Kind);
        var pointer = typeof(NativeMethods).GetMethod(nameof(NativeMethods.wired_engine_open))!.GetParameters()[1].ParameterType;
        Check.Same(string.Join(", ", wanted), string.Join(", ", pointer.GetFunctionPointerParameterTypes().Select(type => type.Name)));
        var handler = typeof(NativeBridge).GetMethod("OnEvent", BindingFlags.Static | BindingFlags.NonPublic)!;
        Check.Same(string.Join(", ", pointer.GetFunctionPointerParameterTypes().Select(type => type.Name)), string.Join(", ", handler.GetParameters().Select(parameter => parameter.ParameterType.Name)));
    }

    public void TheStructureIsThatOfTheHeader()
    {
        var wanted = StructurePattern().Match(Header).Groups[1].Value.Split(';').Where(line => line.Trim().Length > 0).Select(Parameter);
        var found = typeof(EngineOptions).GetFields().Select(field => (field.FieldType.Name, field.Name));
        Check.Same(string.Join(", ", wanted), string.Join(", ", found));
        Check.Same(2 * 4 + 7 * IntPtr.Size, Marshal.SizeOf<EngineOptions>());
    }

    public void TheNumbersAreThoseOfTheHeader()
    {
        var numbers = NumberPattern().Matches(Header).ToDictionary(match => match.Groups[1].Value, match => uint.Parse(match.Groups[2].Value, null));
        Check.Same(NativeMethods.VersionMajor, numbers["BRIDGE_VERSION_MAJOR"]);
        Check.Same(NativeMethods.VersionMinor, numbers["BRIDGE_VERSION_MINOR"]);
        foreach (var status in Enum.GetValues<BridgeStatus>())
            Check.Same((uint)status, numbers[Regex.Replace(status.ToString(), "(?<=[a-z])(?=[A-Z])", "_").ToUpperInvariant()]);
        Check.Same(Enum.GetValues<BridgeStatus>().Length, numbers.Count - 2);
    }
}

internal sealed class ContractTests
{
    public void EventsAreRead()
    {
        var chat = (ChatMessageEvent)Contract.Decode("chat.message", """{"chat":1,"action":false,"person":{"id":4294967295,"nick":"é🍵","status":"","idle":true,"color":2,"later":[1]},"text":"a\u0000b","own":true,"time":-1,"attachments":[{"id":"i","name":"x","mediaType":"","size":18446744073709551615,"sha256":"","preview":false}],"added":{}}"""u8)!;
        Check.Same(uint.MaxValue, chat.Person.Id);
        Check.Same("é🍵", chat.Person.Nick);
        Check.Same(null, chat.Message);
        Check.Same("x", chat.Attachments.Single().Name);
        Check.Same(3, ((IconEvent)Contract.Decode("icon", """{"id":"a","data":"AQID"}"""u8)!).Data.Length);
        Check.Same(null, Contract.Decode("from.the.future", "{}"u8));
        Check.Same(ulong.MaxValue, ((RequestDoneEvent)Contract.Decode("request.done", """{"request":18446744073709551615}"""u8)!).Request);
    }

    public void WhatIsNotOfTheContractIsRefused()
    {
        foreach (var json in new[] { "", "{", "null", "[]", "{}", """{"request":-1}""", """{"request":"1"}""", """{"request":null}""" })
        {
            try { Check.That(Contract.Decode("request.done", Encoding.UTF8.GetBytes(json)) is null && json == "null", $"accepted: {json}"); }
            catch (System.Text.Json.JsonException) { }
        }
    }

    public void CommandsAreWritten()
    {
        Check.Same("""{"chat":1,"text":"h\u00E9"}""", Encoding.UTF8.GetString(Contract.Encode(new ChatSayCommand(1, "hé"))));
        Check.Same("chat.say", new ChatSayCommand(1, "").CommandName);
        Check.Same("{}", Encoding.UTF8.GetString(Contract.Encode(new BoardsOpenCommand())));
        Check.Same("""{"path":"/a","folder":"C:\\b"}""", Encoding.UTF8.GetString(Contract.Encode(new TransferDownloadCommand("/a", "C:\\b"))));
        Check.Same("""{"host":"h","port":1,"login":"","nick":"","status":"","reconnect":true}""", Encoding.UTF8.GetString(Contract.Encode(new SessionConfiguration("h", 1, "", "", "", true))));
    }
}

/// <summary>
/// Through a DLL. With the one of tests/StandIn beside the program, what crosses is repeated and
/// compared; these tests say nothing of the real one.
/// </summary>
internal sealed class NativeTests
{
    private static readonly byte[] Key = [.. Enumerable.Range(0, 32).Select(value => (byte)(value * 8))];

    private static NativeBridge Open(string specification = "C:\\spécification.xml")
    {
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "WiredBridge.dll"))) throw new SkippedException("no WiredBridge.dll beside the tests");
        return new(new("C:\\Données 🍵", specification, "Wired é", "1.2.3", "45"), Key);
    }

    private static string Text(string hex) => Encoding.UTF8.GetString(Convert.FromHexString(hex));

    private static T Next<T>(System.Collections.Concurrent.BlockingCollection<BridgeEvent> events) where T : BridgeEvent =>
        events.TryTake(out var received, 5_000) ? received as T ?? throw new InvalidOperationException($"{received}") : throw new TimeoutException(typeof(T).Name);

    public void WhatIsGivenArrivesWhole()
    {
        using var events = new System.Collections.Concurrent.BlockingCollection<BridgeEvent>();
        var failures = new System.Collections.Concurrent.ConcurrentQueue<(string Name, Exception Error)>();
        using var bridge = Open();
        bridge.Received += events.Add;
        bridge.Failed += (name, error) => failures.Enqueue((name, error));

        var session = bridge.OpenSession(new("example.org", 4871, "alice", "Alice é", "", true), "p@ss é"u8);
        var opened = Next<PersonDetailsEvent>(events);
        Check.Same(session, opened.Session);
        Check.Same("C:\\Données 🍵", Text(opened.Nick));
        Check.Same("C:\\spécification.xml", Text(opened.Status));
        Check.Same("Wired é", Text(opened.Login));
        Check.Same("1.2.3", Text(opened.Address));
        Check.Same("45", Text(opened.Host));
        Check.Same(Convert.ToHexString(Key), opened.Application.ToUpperInvariant());
        Check.Same("p@ss é", Text(opened.System));
        Check.That(Text(opened.Cipher).Contains("\"port\":4871", StringComparison.Ordinal));

        var request = bridge.Send(session, new ChatSayCommand(1, "ligne 1\nligne 2"));
        var repeated = Next<ConversationMessageEvent>(events);
        Check.Same("chat.say", repeated.Conversation);
        Check.Same("""{"chat":1,"text":"ligne 1\nligne 2"}""", Text(repeated.Message));
        // The unknown one is left out, the two wrong ones are told apart, and the next one arrives.
        Check.Same(request, Next<RequestDoneEvent>(events).Request);
        Check.Same("chat.topicChanged chat.topicChanged", string.Join(' ', failures.Select(failure => failure.Name)));
    }

    public void QuestionsAreAnsweredAtOnce()
    {
        using var bridge = Open();
        Check.Same(new TextPlace((uint)Contract.Encode(new MentionsQuestion("é🍵", "x")).Length, '{'), bridge.Find(new("é🍵", "x")).Single());
        // From several threads: each has its own answer.
        Parallel.For(0, 200, number => Check.Same((uint)Contract.Encode(new CompletionQuestion(new('a', number), 0, [], false)).Length, bridge.Complete(new(new('a', number), 0, [], false)).Start));
        Check.Same("mentions.complete", bridge.Complete(new("", 0, [], false)).Nicks.Single());
    }

    public void AnExceptionOfTheProgramStaysThere()
    {
        using var bridge = Open();
        using var done = new CountdownEvent(2);
        bridge.Failed += (_, error) => { if (error is NotSupportedException) done.Signal(); throw new InvalidOperationException("again"); };
        bridge.Received += _ => throw new NotSupportedException();
        bridge.OpenSession(new("h", 1, "", "", "", true), default);
        bridge.OpenSession(new("h", 1, "", "", "", true), default);
        Check.That(done.Wait(5_000));
    }

    public void RefusalsAndClosedSessions()
    {
        try { using var none = Open("missing"); Check.That(false, "opened"); }
        catch (BridgeException error) { Check.Same(BridgeStatus.NoSpecification, error.Status); }

        using var bridge = Open();
        try { bridge.OpenSession(new("h", 1, "", "", "", true), new byte[200]); Check.That(false, "opened"); }
        catch (BridgeException error) { Check.Same(BridgeStatus.InvalidArgument, error.Status); }
        var session = bridge.OpenSession(new("h", 1, "", "", "", true), default);
        bridge.CloseSession(session);
        bridge.CloseSession(session);
        Check.Same(0UL, bridge.Send(session, new BoardsOpenCommand()));
        bridge.Dispose();
        bridge.Dispose();
        try { bridge.OpenSession(new("h", 1, "", "", "", true), default); Check.That(false, "opened"); } catch (ObjectDisposedException) { }
    }

    public void OpenedAndClosedManyTimes()
    {
        for (var turn = 0; turn < 200; turn++)
        {
            var bridge = Open();
            var isClosed = false;
            var late = 0;
            bridge.Received += _ => { if (isClosed) late++; };
            var session = bridge.OpenSession(new("h", 1, "", "", "", true), default);
            for (var message = 0; message < 20; message++) bridge.Send(session, new ChatSayCommand(1, "x"));
            bridge.Dispose();
            isClosed = true;
            if (turn % 50 == 0) GC.Collect();
            Check.Same(0, late);
        }
    }
}

internal sealed class SecretsTests
{
    public void SecretsAreSealedForThisAccount()
    {
        if (!OperatingSystem.IsWindows()) throw new SkippedException("Windows alone seals them");
        var folder = Directory.CreateTempSubdirectory("wired-tests-");
        try
        {
            var path = Path.Combine(folder.FullName, "inside", "secrets.json");
            var store = new UserSecrets(path, new Dpapi());
            Check.Same(null, store.Read("a"));
            if (!store.Write("a", "mot de passe é"u8))
            {
                Check.Same("mot de passe é", Encoding.UTF8.GetString(store.Read("a")!));
                Check.Same(null, store.StorageKey());
                Check.Same(null, new UserSecrets(path, new Dpapi()).Read("a"));
                throw new SkippedException("Windows seals nothing in a remote session opened with a key: run it in one opened with a password");
            }
            store.Write("empty", default);
            Check.Same("mot de passe é", Encoding.UTF8.GetString(new UserSecrets(path, new Dpapi()).Read("a")!));
            Check.Same(0, store.Read("empty")!.Length);
            Check.That(!File.ReadAllText(path).Contains(Convert.ToBase64String("mot de passe é"u8), StringComparison.Ordinal));

            // The secret of one server does not open under the name of another.
            var json = File.ReadAllText(path);
            File.WriteAllText(path, json.Replace("\"a\"", "\"b\"", StringComparison.Ordinal));
            Check.Same(null, store.Read("b"));

            var key = store.StorageKey();
            Check.Same(32, key!.Length);
            Check.That(key.AsSpan().SequenceEqual(new UserSecrets(path, new Dpapi()).StorageKey()));
            // Damaged, it is not replaced: older messages would be lost for good.
            var sealedKey = File.ReadAllText(path);
            var at = sealedKey.IndexOf("storage-key", StringComparison.Ordinal) + 200;
            File.WriteAllText(path, string.Concat(sealedKey.AsSpan(0, at), sealedKey[at] == 'A' ? "B" : "A", sealedKey.AsSpan(at + 1)));
            Check.Same(null, store.StorageKey());
            store.Remove("empty");
            Check.Same(null, store.Read("empty"));
        }
        finally { folder.Delete(recursive: true); }
    }
}

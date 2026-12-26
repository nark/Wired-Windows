using System.Net;
using System.Reflection;
using System.Text;
using System.Windows.Input;
using System.Xml.Linq;
using NetSparkleUpdater.AppCastHandlers;
using NetSparkleUpdater.Enums;
using NetSparkleUpdater.SignatureVerifiers;

namespace Wired.ViewModels;

/// <summary>Where the list of versions is, and the only key whose signatures count. Both are written in the program when it is made.</summary>
/// <param name="IsTrial">For the trials of the updates alone: a list on this computer. A program for users is never made so.</param>
public sealed record UpdateSource(Uri Feed, string PublicKey, bool IsTrial = false)
{
    /// <summary>Null when the program was made without a key: it then never looks for a new version, and does not speak of it.</summary>
    public static UpdateSource? Of(Assembly assembly)
    {
        string Read(string name) => assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(one => one.Key == name)?.Value ?? "";
        return From(Read("UpdateFeed"), Read("UpdateKey"), Read("UpdateTrial") == "true");
    }

    public static UpdateSource? From(string feed, string key, bool isTrial = false)
    {
        var bytes = new byte[33];
        if (!Convert.TryFromBase64String(key, bytes, out var count) || count != 32) return null;
        return Uri.TryCreate(feed, UriKind.Absolute, out var address) && Accepts(address, isTrial) ? new(address, key, isTrial) : null;
    }

    public bool Accepts(Uri address) => Accepts(address, IsTrial);
    private static bool Accepts(Uri address, bool isTrial) => address.Scheme == Uri.UriSchemeHttps && address.UserInfo.Length == 0 || isTrial && address is { Scheme: "http", Host: "127.0.0.1" };
}

/// <summary>A paragraph of what changed.</summary>
public sealed record UpdateNote(bool IsTitle, bool IsItem, IReadOnlyList<TextPiece> Pieces);

/// <summary>A version that can be installed: what its author signed.</summary>
public sealed record Update(int Build, string Name, bool IsBeta, Uri Address, string Signature, long Size, IReadOnlyList<UpdateNote> Notes);

/// <summary>Why nothing is installed.</summary>
public enum UpdateProblem { None, Unreachable, NotSigned, Unreadable, WrongSize, DiskFull, CannotWrite, CannotStart }

public sealed class UpdateException(UpdateProblem problem, string message = "", Exception? inner = null) : Exception(message, inner)
{
    public UpdateProblem Problem => problem;
}

/// <summary>
/// The list of versions: the format of Sparkle, signed as a whole, as for the Mac applications. Nothing of it is looked at
/// before its signature is found good.
/// </summary>
public static class UpdateFeed
{
    public const int Largest = 2_000_000;
    private const long LargestInstaller = 500_000_000;
    private static readonly byte[] Mark = "<!-- sparkle-signatures:\n"u8.ToArray();
    private static readonly XNamespace Sparkle = XMLAppCastGenerator.SparkleNamespace;

    public static bool IsSigned(string key, string signature, byte[] data)
    {
        // The signature is of a fixed length: another one is not worth trying.
        var bytes = new byte[66];
        if (!Convert.TryFromBase64String(signature, bytes, out var count) || count != 64) return false;
        // One for each: it keeps what it was given.
        return new Ed25519Checker(SecurityMode.Strict, key, publicKeyFile: null).VerifySignature(signature, data) == ValidationResult.Valid;
    }

    /// <summary>The part that is signed, once it is known to be.</summary>
    private static byte[] Checked(byte[] data, string key)
    {
        var at = data.AsSpan().LastIndexOf(Mark);
        if (at < 0) throw new UpdateException(UpdateProblem.NotSigned);
        var lines = Encoding.UTF8.GetString(data.AsSpan(at + Mark.Length)).Split('\n');
        string Line(string name) => lines.FirstOrDefault(line => line.StartsWith(name + ":", StringComparison.Ordinal))?[(name.Length + 1)..].Trim() ?? "";
        var content = data[..at];
        if (Line("length") != content.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) || !IsSigned(key, Line("edSignature"), content)) throw new UpdateException(UpdateProblem.NotSigned);
        return content;
    }

    /// <summary>The newest of those this computer can use and that are after the one that runs. Null: there is none.</summary>
    /// <param name="processor">"arm64" or "x64".</param>
    /// <param name="edition">What the list is of: the one of another application, signed with the same key, is refused.</param>
    public static Update? Newest(byte[] data, UpdateSource source, int build, string processor, bool wantsBetas, Version windows, string edition = "fr.read-write.Wired.Windows")
    {
        if (data.Length > Largest) throw new UpdateException(UpdateProblem.Unreadable, "too long");
        var content = Checked(data, source.PublicKey);
        try
        {
            var channel = XDocument.Parse(Encoding.UTF8.GetString(content)).Root?.Element("channel") ?? throw new UpdateException(UpdateProblem.Unreadable, "no channel");
            if (channel.Element(Sparkle + "bundleIdentifier")?.Value.Trim() != edition) throw new UpdateException(UpdateProblem.NotSigned, "another list");
            var reader = new XMLAppCastGenerator();
            Update? best = null;
            foreach (var entry in channel.Elements("item"))
            {
                var item = reader.ReadAppCastItem(entry);
                if (item.OperatingSystem != $"windows-{processor}" || !int.TryParse(item.Version, out var number) || number <= build || best is not null && number <= best.Build) continue;
                if (item.Channel is { Length: > 0 } and not "beta" || item.Channel == "beta" && !wantsBetas) continue;
                if (Version.TryParse(entry.Element(Sparkle + "minimumSystemVersion")?.Value, out var least) && windows < least) continue;
                if (!Uri.TryCreate(item.DownloadLink, UriKind.Absolute, out var address) || !source.Accepts(address) || item.UpdateSize is <= 0 or > LargestInstaller || string.IsNullOrEmpty(item.DownloadSignature)) throw new UpdateException(UpdateProblem.Unreadable, $"build {number}");
                best = new(number, item.ShortVersion ?? item.Version!, item.Channel == "beta", address, item.DownloadSignature, item.UpdateSize, NotesOf(item.Description ?? ""));
            }
            return best;
        }
        catch (Exception error) when (error is System.Xml.XmlException or FormatException or InvalidOperationException or ArgumentException) { throw new UpdateException(UpdateProblem.Unreadable, error.Message, error); }
    }

    /// <summary>The few marks our own notes hold become pieces of text. Whatever else there is stays words: nothing is ever run, nor fetched.</summary>
    public static IReadOnlyList<UpdateNote> NotesOf(string html)
    {
        XElement root;
        try { root = XElement.Parse($"<notes>{html}</notes>", LoadOptions.PreserveWhitespace); }
        catch (System.Xml.XmlException) { return [new(false, false, [new(html)])]; }
        var notes = new List<UpdateNote>();
        void Look(XElement element)
        {
            foreach (var part in element.Elements())
            {
                var name = part.Name.LocalName;
                if (name is "style" or "script") continue;
                if (name is "ul" or "ol" or "div") { Look(part); continue; }
                var pieces = new List<TextPiece>();
                Gather(part, TextStyle.Plain, null, pieces, 0);
                if (pieces.Count > 0) notes.Add(new(name is "h1" or "h2" or "h3" or "h4", name == "li", pieces));
            }
        }
        Look(root);
        return notes;
    }

    private static void Gather(XElement element, TextStyle style, Uri? link, List<TextPiece> pieces, int depth)
    {
        foreach (var node in element.Nodes())
        {
            if (node is XText text) { if (text.Value.Length > 0) pieces.Add(new(text.Value, style, link)); continue; }
            if (node is not XElement inner || depth > 8 || inner.Name.LocalName is "style" or "script") continue;
            var target = inner.Name.LocalName == "a" && Uri.TryCreate(inner.Attribute("href")?.Value, UriKind.Absolute, out var found) && found.Scheme == Uri.UriSchemeHttps && found.UserInfo.Length == 0 ? found : link;
            Gather(inner, style | inner.Name.LocalName switch { "strong" or "b" => TextStyle.Bold, "em" or "i" => TextStyle.Italic, "code" => TextStyle.Code, _ => TextStyle.Plain }, target, pieces, depth + 1);
        }
    }
}

/// <summary>What is asked of the network for the updates.</summary>
public interface IUpdateWeb
{
    Task<byte[]> Get(UpdateSource source, Uri address, int most, CancellationToken end);
    Task Download(UpdateSource source, Uri address, string path, long size, Action<long> progress, CancellationToken end);
}

/// <summary>Over HTTPS alone, followed wherever it leads as long as it stays so. Nothing is said of the user, nor of the computer.</summary>
public sealed class UpdateWeb : IUpdateWeb, IDisposable
{
    private const int LongestWay = 5;
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(60);
    private readonly HttpClient client;

    public UpdateWeb()
    {
        client = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(30), PooledConnectionLifetime = TimeSpan.FromMinutes(5), AutomaticDecompression = DecompressionMethods.None }) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Wired");
    }

    private async Task<HttpResponseMessage> Ask(UpdateSource source, Uri address, CancellationToken end)
    {
        for (var step = 0; step <= LongestWay; step++)
        {
            if (!source.Accepts(address)) throw new UpdateException(UpdateProblem.Unreachable, "not a safe address");
            var answer = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, end).ConfigureAwait(false);
            if (answer.StatusCode == HttpStatusCode.OK) return answer;
            var next = (int)answer.StatusCode is >= 301 and <= 308 ? answer.Headers.Location : null;
            var status = (int)answer.StatusCode;
            answer.Dispose();
            if (next is null) throw new UpdateException(UpdateProblem.Unreachable, $"the answer {status}");
            address = new Uri(address, next);
        }
        throw new UpdateException(UpdateProblem.Unreachable, "it leads nowhere");
    }

    /// <summary>All of it, or a fault: never more than was announced, and no longer than a minute without a byte.</summary>
    private async Task Read(UpdateSource source, Uri address, long most, Func<ReadOnlyMemory<byte>, Task> take, CancellationToken end)
    {
        using var watch = CancellationTokenSource.CreateLinkedTokenSource(end);
        watch.CancelAfter(Silence);
        try
        {
            using var answer = await Ask(source, address, watch.Token).ConfigureAwait(false);
            if (answer.Content.Headers.ContentLength > most) throw new UpdateException(UpdateProblem.WrongSize);
            var content = await answer.Content.ReadAsStreamAsync(watch.Token).ConfigureAwait(false);
            await using var _ = content.ConfigureAwait(false);
            var buffer = new byte[81_920];
            var total = 0L;
            while (await content.ReadAsync(buffer, watch.Token).ConfigureAwait(false) is > 0 and var count)
            {
                if ((total += count) > most) throw new UpdateException(UpdateProblem.WrongSize);
                await take(buffer.AsMemory(0, count)).ConfigureAwait(false);
                watch.CancelAfter(Silence);
            }
        }
        catch (OperationCanceledException error) when (!end.IsCancellationRequested) { throw new UpdateException(UpdateProblem.Unreachable, "silence", error); }
        catch (IOException error) { throw new UpdateException(UpdateProblem.Unreachable, "cut", error); }
        catch (HttpRequestException error) { throw new UpdateException(UpdateProblem.Unreachable, error.HttpRequestError.ToString(), error); }
    }

    public async Task<byte[]> Get(UpdateSource source, Uri address, int most, CancellationToken end)
    {
        using var held = new MemoryStream();
        await Read(source, address, most, part => { held.Write(part.Span); return Task.CompletedTask; }, end).ConfigureAwait(false);
        return held.ToArray();
    }

    public async Task Download(UpdateSource source, Uri address, string path, long size, Action<long> progress, CancellationToken end)
    {
        FileStream file;
        try { file = new(path, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, PreallocationSize = size, Options = FileOptions.Asynchronous }); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw Written(error); }
        var done = 0L;
        await using (file.ConfigureAwait(false))
        {
            await Read(source, address, size, async part =>
            {
                try { await file.WriteAsync(part, end).ConfigureAwait(false); }
                catch (IOException error) { throw Written(error); }
                progress(done += part.Length);
            }, end).ConfigureAwait(false);
            if (done != size) throw new UpdateException(UpdateProblem.WrongSize, $"{done} of {size}");
            try { file.Flush(flushToDisk: true); } catch (IOException error) { throw Written(error); }
        }
    }

    // ERROR_HANDLE_DISK_FULL and ERROR_DISK_FULL
    private static UpdateException Written(Exception error) => new((error.HResult & 0xFFFF) is 39 or 112 ? UpdateProblem.DiskFull : UpdateProblem.CannotWrite, error.GetType().Name, error);

    public void Dispose() => client.Dispose();
}

/// <summary>What the updates need of Windows.</summary>
public interface IUpdateHost
{
    /// <summary>Installed by the installer, and running from there. A folder that was extracted, or copied elsewhere, is not.</summary>
    bool IsInstalled { get; }
    /// <summary>Whether Wired may close now: what is being transferred or written is asked about first.</summary>
    Task<bool> MayClose();
    /// <summary>Starts the installer, which waits for Wired to be closed. False when Windows refused.</summary>
    bool Run(string installer);
    void Close();
    void OpenPage(Uri page);
}

public enum UpdateState { Idle, Checking, UpToDate, Available, Downloading, Verifying, Closing, Failed }

/// <summary>Looks once a day for a new version, shows it, and installs it after a click.</summary>
public sealed class Updates : Observable, IDisposable
{
    public static Uri Page { get; } = new("https://wired.read-write.fr/downloads/");
    private static readonly TimeSpan Between = TimeSpan.FromHours(24), First = TimeSpan.FromMinutes(1), Rest = TimeSpan.FromHours(1);
    private readonly AppModel app;
    private readonly UpdateSource source;
    private readonly IUpdateWeb web;
    private readonly IUpdateHost host;
    private readonly string folder, processor;
    private readonly int build;
    private readonly bool isBeta;
    private readonly TimeProvider clock;
    private CancellationTokenSource? under;
    private bool isOver;

    /// <summary>A new version was found without having been asked for: it is told, never installed.</summary>
    public event Action<Update>? Offered;

    /// <param name="folder">Of this user alone: what is downloaded waits there.</param>
    public Updates(AppModel app, UpdateSource source, IUpdateWeb web, IUpdateHost host, string folder, int build, string processor, bool isBeta, TimeProvider? clock = null)
    {
        (this.app, this.source, this.web, this.host, this.folder, this.build, this.processor, this.isBeta, this.clock) = (app, source, web, host, folder, build, processor, isBeta, clock ?? TimeProvider.System);
        Check = new Command(() => _ = Look(isAsked: true), () => State is not (UpdateState.Checking or UpdateState.Downloading or UpdateState.Verifying or UpdateState.Closing));
        Install = new Command(() => _ = Fetch(), () => Found is not null && State is (UpdateState.Available or UpdateState.Failed));
        Cancel = new Command(() => under?.Cancel(), () => State is UpdateState.Downloading);
    }

    public ICommand Check { get; }
    public ICommand Install { get; }
    public ICommand Cancel { get; }

    public UpdateState State
    {
        get;
        private set
        {
            if (!Set(ref field, value)) return;
            foreach (var command in new[] { Check, Install, Cancel }) ((Command)command).Refresh();
            foreach (var name in new[] { nameof(Text), nameof(IsDownloading) }) Changed(name);
        }
    }

    public UpdateProblem Problem { get; private set; }
    public Update? Found { get; private set => Set(ref field, value); }
    public double Percent { get; private set { if (Set(ref field, value)) Changed(nameof(Text)); } }
    public bool IsDownloading => State == UpdateState.Downloading;
    /// <summary>A folder that was extracted is replaced by the user: the page of the downloads is opened.</summary>
    public bool IsPortable => !host.IsInstalled;

    public bool IsAutomatic { get => app.Preferences.ChecksUpdates; set { app.Preferences = app.Preferences with { ChecksUpdates = value }; Changed(); } }
    /// <summary>As on the Mac: betas for who runs a beta, unless chosen otherwise.</summary>
    public bool WantsBetas { get => app.Preferences.WantsBetas ?? isBeta; set { app.Preferences = app.Preferences with { WantsBetas = value }; Changed(); } }

    public string Text => State switch
    {
        UpdateState.Checking => app.Texts["Update_Checking"],
        UpdateState.UpToDate => app.Texts["Update_UpToDate"],
        UpdateState.Available => app.Texts.Format("Update_Available", Found!.Name),
        UpdateState.Downloading => app.Texts.Format("Update_Downloading", Math.Floor(Percent)),
        UpdateState.Verifying => app.Texts["Update_Verifying"],
        UpdateState.Closing => app.Texts["Update_Closing"],
        UpdateState.Failed => app.Texts[$"Update_Problem_{Problem}"],
        _ => app.Preferences.LastUpdateCheck is { } last ? app.Texts.Format("Update_Last", last.ToLocalTime()) : "",
    };

    /// <summary>Not at once: the user has something else to do when Wired opens.</summary>
    public void Start() { Clean(); app.Thread.PostAfter(First, Turn); }

    private void Turn()
    {
        if (isOver) return;
        var now = clock.GetUtcNow();
        // A clock that was put back must not stop the updates for years.
        if (IsAutomatic && Check.CanExecute(null) && (app.Preferences.LastUpdateCheck is not { } last || now - last >= Between || last > now)) _ = Look(isAsked: false);
        app.Thread.PostAfter(Rest, Turn);
    }

    private async Task Look(bool isAsked)
    {
        if (isOver) return;
        var before = Found?.Build;
        (State, Problem) = (UpdateState.Checking, UpdateProblem.None);
        try
        {
            var data = await Task.Run(() => web.Get(source, source.Feed, UpdateFeed.Largest, CancellationToken.None));
            var wants = WantsBetas;
            var found = await Task.Run(() => UpdateFeed.Newest(data, source, build, processor, wants, Environment.OSVersion.Version));
            app.Thread.Post(() =>
            {
                if (isOver) return;
                app.Preferences = app.Preferences with { LastUpdateCheck = clock.GetUtcNow() };
                (Found, State) = (found, found is null ? UpdateState.UpToDate : UpdateState.Available);
                if (found is not null && !isAsked && found.Build != before) Offered?.Invoke(found);
            });
        }
        catch (UpdateException error) { Fail(error, isAsked); }
    }

    /// <summary>What went wrong without having been asked for is not worth a word: it is tried again in an hour.</summary>
    private void Fail(UpdateException error, bool isAsked) => app.Thread.Post(() =>
    {
        app.Step($"update: {error.Problem} {error.InnerException?.GetType().Name}");
        (Problem, Percent) = (error.Problem, 0);
        State = isAsked ? UpdateState.Failed : UpdateState.Idle;
        Changed(nameof(Text));
    });

    private async Task Fetch()
    {
        if (Found is not { } update) return;
        if (IsPortable) { host.OpenPage(Page); return; }
        (State, Problem, Percent) = (UpdateState.Downloading, UpdateProblem.None, 0);
        using var end = under = new();
        var place = Path.Combine(folder, Guid.NewGuid().ToString("N"));
        // Its own name: the installer is a program the user may be asked about.
        var installer = Path.Combine(place, $"Wired-{update.Build}-setup.exe");
        try
        {
            try { Directory.CreateDirectory(place); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new UpdateException(UpdateProblem.CannotWrite, "", error); }
            var shown = -1L;
            await Task.Run(() => web.Download(source, update.Address, installer, update.Size, done =>
            {
                if (done * 200 / update.Size is var step && step != shown) { shown = step; app.Thread.Post(() => { if (State == UpdateState.Downloading) Percent = step / 2.0; }); }
            }, end.Token), end.Token);
            app.Thread.Post(() => State = UpdateState.Verifying);
            // From here to its start nobody can write in this file, nor put another one in its place: what is run is what was checked.
            var held = await Task.Run(() => Hold(installer, update));
            app.Thread.Post(() => Finish(held, installer));
        }
        catch (OperationCanceledException) { Remove(place); app.Thread.Post(() => (Percent, State) = (0, UpdateState.Available)); }
        catch (UpdateException error) { Remove(place); Fail(error, isAsked: true); }
        finally { under = null; }
    }

    private FileStream Hold(string installer, Update update)
    {
        FileStream? file = null;
        try
        {
            file = new(installer, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length != update.Size) throw new UpdateException(UpdateProblem.WrongSize);
            var data = new byte[file.Length];
            file.ReadExactly(data);
            if (!UpdateFeed.IsSigned(source.PublicKey, update.Signature, data)) throw new UpdateException(UpdateProblem.NotSigned);
            return file;
        }
        catch (Exception error)
        {
            file?.Dispose();
            if (error is UpdateException) throw;
            if (error is IOException or UnauthorizedAccessException) throw new UpdateException(UpdateProblem.CannotStart, "taken away", error);
            throw;
        }
    }

    private async void Finish(FileStream held, string installer)
    {
        using (held)
        {
            if (isOver) return;
            State = UpdateState.Closing;
            if (!await host.MayClose()) { Remove(Path.GetDirectoryName(installer)!, held); State = UpdateState.Available; return; }
            if (!host.Run(installer)) { Remove(Path.GetDirectoryName(installer)!, held); Fail(new(UpdateProblem.CannotStart), isAsked: true); return; }
        }
        host.Close();
    }

    private static void Remove(string place, FileStream? held = null)
    {
        held?.Dispose();
        try { Directory.Delete(place, recursive: true); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The installer that brought this version, or one that was given up.</summary>
    private void Clean()
    {
        try { foreach (var place in Directory.Exists(folder) ? Directory.GetDirectories(folder) : []) Remove(place); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose() { isOver = true; under?.Cancel(); }
}

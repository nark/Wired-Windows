using System.Net;
using System.Net.Sockets;

namespace Wired.ViewModels;

/// <summary>Fetches a picture of the web. Null and why, when it does not come.</summary>
public interface IWebFetcher
{
    Task<(byte[]? Data, string? Problem)> Fetch(Uri address);
}

/// <summary>
/// A picture whose address someone wrote. To load it tells its site who looks, when, and from which address: until the user asks,
/// for this one or for all of them, nothing is asked to anyone, not even how large it is.
/// </summary>
public sealed class WebPicture : Observable
{
    /// <summary>In one message.</summary>
    public const int Most = 3;
    private static readonly HashSet<string> Endings = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".heic", ".heif", ".tif", ".tiff" };

    private readonly ServerModel server;
    private bool isLoading;
    private string? problem;

    internal WebPicture(ServerModel server, Uri address) => (this.server, Address) = (server, address);

    /// <summary>Those of a text, as they are written in it: an address that is quoted as code is none.</summary>
    internal static IReadOnlyList<WebPicture> In(ServerModel server, string text) => !text.Contains("://", StringComparison.Ordinal) ? []
        : [.. MessageText.Pieces(text).Select(piece => piece.Link).OfType<Uri>().Where(IsPicture).DistinctBy(link => link.AbsoluteUri).Take(Most).Select(link => new WebPicture(server, link))];

    private static bool IsPicture(Uri link) => link.Scheme is "http" or "https" && Endings.Contains(Path.GetExtension(link.AbsolutePath));

    public Uri Address { get; }
    /// <summary>As it is asked for: in letters that cannot be taken for others.</summary>
    public string Host => Address.IdnHost;
    private string Key => "web:" + Address.AbsoluteUri;
    public byte[]? Data => server.Previews.Find(Key);
    public bool IsShown => Data is not null;
    public bool IsLoading => isLoading;
    public bool CanShow => !isLoading && !IsShown;
    public string ButtonText => server.Texts.Format("Web_Show", Host);
    public string? Problem => problem;
    public string AccessibleName => server.Texts.Format("Web_Picture", Host);

    /// <summary>It is on screen: only the setting of the user loads it then, and not on a network that is paid for.</summary>
    public void Seen() { if (server.App.Preferences.ShowsWebPictures && !server.IsMetered && problem is null) Show(); }

    public async void Show()
    {
        if (!CanShow) return;
        (isLoading, problem) = (true, null);
        Changed(string.Empty);
        var (data, wrong) = await server.App.Web.Fetch(Address).ConfigureAwait(false);
        server.Thread.Post(() =>
        {
            isLoading = false;
            if (data is not null) server.Previews.Keep(Key, data); else problem = server.Texts[$"Web_{wrong}"];
            Changed(string.Empty);
        });
    }

    /// <summary>What came is no picture that Windows reads.</summary>
    public void Unreadable() { problem = server.Texts["Web_NotPicture"]; server.Previews.Forget(Key); Changed(string.Empty); }
}

/// <summary>
/// One request, that says as little as can be: no cookie, no page it would come from, no account, no version of this program.
/// Never to a machine of the network one is in: an address in a message must not reach a printer or a router.
/// </summary>
public sealed class WebFetcher : IWebFetcher, IDisposable
{
    public const int Largest = 10 * 1024 * 1024;
    private const int Redirections = 3;
    private readonly HttpClient client;

    /// <param name="mayBeNear">For the tests, whose site is on this computer.</param>
    public WebFetcher(bool mayBeNear = false)
    {
#pragma warning disable CA2000 // The client disposes of it.
        client = new(new SocketsHttpHandler
        {
            UseCookies = false, AllowAutoRedirect = false, Credentials = null, PreAuthenticate = false, ActivityHeadersPropagator = null, ConnectTimeout = TimeSpan.FromSeconds(10), MaxResponseHeadersLength = 32,
            PooledConnectionLifetime = TimeSpan.FromMinutes(1),
            ConnectCallback = async (context, stop) =>
            {
                var place = context.DnsEndPoint;
                var addresses = await Dns.GetHostAddressesAsync(place.Host, stop).ConfigureAwait(false);
                // A proxy that Windows was told to use may well be near. The address that is checked is the one that is called.
                var isProxy = context.InitialRequestMessage.RequestUri is { } asked && HttpClient.DefaultProxy.GetProxy(asked) is { } proxy && proxy.IdnHost.Equals(place.Host, StringComparison.OrdinalIgnoreCase) && proxy.Port == place.Port;
                if (!mayBeNear && !isProxy) addresses = [.. addresses.Where(IsPublic)];
                if (addresses.Length == 0) throw new HttpRequestException("no public address");
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try { await socket.ConnectAsync(addresses, place.Port, stop).ConfigureAwait(false); return new NetworkStream(socket, ownsSocket: true); }
                catch { socket.Dispose(); throw; }
            },
        });
#pragma warning restore CA2000
        client.Timeout = Timeout.InfiniteTimeSpan;
        // Many sites refuse who says nothing at all.
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Wired");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "image/*");
    }

    internal static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return false;
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            // Only those given to the public, and none that hides an address of the old kind.
            return (bytes[0] & 0xE0) == 0x20 && !(bytes[0] == 0x20 && bytes[1] == 0x02) && !(bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0 && bytes[3] == 0);
        return bytes switch
        {
            [0 or 10 or 127 or >= 224, ..] or [100, >= 64 and <= 127, ..] or [169, 254, ..] or [172, >= 16 and <= 31, ..] or [192, 168, ..] or [192, 0, 0, _] or [198, 18 or 19, ..] => false,
            _ => true,
        };
    }

    public async Task<(byte[]? Data, string? Problem)> Fetch(Uri address)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            for (var turn = 0; turn <= Redirections; turn++)
            {
                // What stands before the "@" is an account, and what follows "#" is for browsers: neither goes.
                using var request = new HttpRequestMessage(HttpMethod.Get, new UriBuilder(address) { UserName = "", Password = "", Fragment = "" }.Uri);
                using var answer = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
                if ((int)answer.StatusCode is >= 300 and < 400 && answer.Headers.Location is { } next)
                {
                    var target = new Uri(address, next);
                    // Never from a protected site to one that is not.
                    if (target.Scheme is not ("http" or "https") || address.Scheme == "https" && target.Scheme != "https") return (null, "Failed");
                    address = target;
                    continue;
                }
                if (!answer.IsSuccessStatusCode) return (null, "Failed");
                // A drawing made of code is not read here.
                if (answer.Content.Headers.ContentType?.MediaType is not { } kind || !kind.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || kind.Contains("svg", StringComparison.OrdinalIgnoreCase)) return (null, "NotPicture");
                if (answer.Content.Headers.ContentLength > Largest) return (null, "TooLarge");
                using var source = await answer.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
                using var kept = new MemoryStream();
                var block = new byte[32 * 1024];
                for (int count; (count = await source.ReadAsync(block, limit.Token).ConfigureAwait(false)) > 0;)
                {
                    // Whatever was announced.
                    if (kept.Length + count > Largest) return (null, "TooLarge");
                    kept.Write(block, 0, count);
                }
                return kept.Length > 0 ? (kept.ToArray(), null) : (null, "NotPicture");
            }
            return (null, "Failed");
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException or SocketException or UriFormatException or InvalidOperationException) { return (null, "Failed"); }
    }

    public void Dispose() => client.Dispose();
}

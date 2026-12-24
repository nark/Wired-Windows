using System.Net;
using System.Net.Sockets;
using System.Text;
using Wired.Bridge;
using Wired.ViewModels;

namespace Wired.Tests;

internal sealed class WebTests
{
    private sealed class Fetcher : IWebFetcher
    {
        public List<Uri> Asked { get; } = [];
        public (byte[]?, string?) Answer { get; set; } = ([1, 2, 3], null);
        public Task<(byte[]? Data, string? Problem)> Fetch(Uri address) { Asked.Add(address); return Task.FromResult(Answer); }
    }

    /// <summary>Nothing at all is asked before the click. That is the whole point.</summary>
    public void ALinkStaysALinkUntilOneAsks()
    {
        using var stage = new Stage();
        var web = new Fetcher();
        stage.Model.Web = web;
        var chat = stage.Online();
        stage.Tell(Stage.Said("Voici https://photos.example/a.JPG?x=1 et https://example.org/page puis `https://example.org/code.png` https://photos.example/a.JPG?x=1"));
        var line = chat.Transcript.Lines[^1];
        var picture = line.Web.Single();
        Check.That(line.HasWeb && picture is { Host: "photos.example", CanShow: true, IsShown: false, Data: null } && picture.ButtonText == "Web_Show(photos.example)");
        picture.Seen();
        stage.Thread.Run();
        Check.Same(0, web.Asked.Count);
        picture.Show();
        Check.That(picture is { IsLoading: false } or { IsLoading: true });
        stage.Thread.Run();
        Check.That(picture is { IsShown: true, CanShow: false, IsLoading: false } && web.Asked.Count == 1);
        // The same one in another message is there already.
        stage.Tell(Stage.Said("https://photos.example/a.JPG?x=1"));
        Check.That(chat.Transcript.Lines[^1].Web.Single().IsShown && web.Asked.Count == 1);
        stage.Tell(Stage.Said("https://a.example/1.png https://a.example/2.png https://a.example/3.gif https://a.example/4.webp wired://a.example/x.png"));
        Check.Same(WebPicture.Most, chat.Transcript.Lines[^1].Web.Count);
        web.Answer = (null, "TooLarge");
        var other = chat.Transcript.Lines[^1].Web[0];
        other.Show();
        stage.Thread.Run();
        Check.That(other is { Problem: "Web_TooLarge", CanShow: true, IsShown: false });
        Check.That(!new Preferences().ShowsWebPictures, "off, unless it is asked for");
    }

    public void WithTheSettingItComesWhenItIsOnScreen()
    {
        using var stage = new Stage();
        var web = new Fetcher { Answer = (null, "Failed") };
        stage.Model.Web = web;
        var chat = stage.Online();
        stage.Model.Preferences = stage.Model.Preferences with { ShowsWebPictures = true };
        stage.Tell(Stage.Said("https://a.example/1.png"));
        stage.Thread.Run();
        Check.Same(0, web.Asked.Count);
        var picture = chat.Transcript.Lines[^1].Web.Single();
        stage.Model.IsMetered = true;
        picture.Seen();
        Check.Same(0, web.Asked.Count);
        stage.Model.IsMetered = false;
        picture.Seen();
        stage.Thread.Run();
        // It failed: scrolling up and down does not ask again and again.
        picture.Seen();
        stage.Thread.Run();
        Check.Same(1, web.Asked.Count);
    }

    /// <summary>A site that answers what it is told, and keeps what it was asked.</summary>
    private sealed class Site : IDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        public List<string> Asked { get; } = [];
        public string Address { get; }

        public Site(Func<string, byte[]> answer)
        {
            listener.Start();
            Address = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
            _ = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        using var client = await listener.AcceptTcpClientAsync();
                        using var stream = client.GetStream();
                        var (read, block) = (new StringBuilder(), new byte[4096]);
                        while (!read.ToString().Contains("\r\n\r\n", StringComparison.Ordinal)) { var count = await stream.ReadAsync(block); if (count == 0) break; read.Append(Encoding.ASCII.GetString(block, 0, count)); }
                        lock (Asked) Asked.Add(read.ToString());
                        try { await stream.WriteAsync(answer(read.ToString().Split(' ')[1])); } catch (IOException) { }
                    }
                }
                catch (Exception error) when (error is SocketException or ObjectDisposedException or InvalidOperationException) { }
            });
        }

        public void Dispose() => listener.Dispose();
    }

    private static byte[] Answer(string head, byte[]? body = null) => [.. Encoding.ASCII.GetBytes($"HTTP/1.1 {head}\r\nConnection: close\r\n\r\n"), .. body ?? []];

    public void WhatASiteIsToldAndWhatItMayAnswer()
    {
        var picture = Enumerable.Range(0, 5_000).Select(number => (byte)number).ToArray();
        using var site = new Site(path => path switch
        {
            "/a.png?x=1" => Answer("200 OK\r\nContent-Type: image/png\r\nSet-Cookie: me=1", picture),
            "/away.png" => Answer("302 Found\r\nLocation: /a.png?x=1"),
            "/round.png" => Answer("302 Found\r\nLocation: /round.png"),
            "/file.png" => Answer("302 Found\r\nLocation: file:///C:/Windows/win.ini"),
            "/page.png" => Answer("200 OK\r\nContent-Type: text/html", picture),
            "/code.png" => Answer("200 OK\r\nContent-Type: image/svg+xml", picture),
            "/huge.png" => Answer("200 OK\r\nContent-Type: image/png\r\nContent-Length: 99000000", picture),
            "/lying.png" => Answer("200 OK\r\nContent-Type: image/png", new byte[WebFetcher.Largest + 10]),
            _ => Answer("404 Not Found"),
        });
        using var fetcher = new WebFetcher(mayBeNear: true);
        (byte[]? Data, string? Problem) Fetch(string path) => fetcher.Fetch(new(site.Address + path)).GetAwaiter().GetResult();
        Check.That(Fetch("/a.png?x=1#part") is { Data: { } data, Problem: null } && data.AsSpan().SequenceEqual(picture));
        var asked = site.Asked[0];
        Check.That(asked.Contains("User-Agent: Wired\r\n", StringComparison.Ordinal) && !asked.Contains("Referer", StringComparison.OrdinalIgnoreCase) && !asked.Contains("Cookie", StringComparison.OrdinalIgnoreCase) && !asked.Contains("part", StringComparison.Ordinal) && !asked.Contains("Accept-Language", StringComparison.OrdinalIgnoreCase) && !asked.Contains("traceparent", StringComparison.OrdinalIgnoreCase), asked);
        Check.That(Fetch("/away.png").Data is not null && !site.Asked[^1].Contains("Cookie", StringComparison.OrdinalIgnoreCase));
        var before = site.Asked.Count;
        Check.Same("Failed", Fetch("/round.png").Problem);
        Check.Same(4, site.Asked.Count - before);
        Check.Same("Failed", Fetch("/file.png").Problem);
        Check.Same("NotPicture", Fetch("/page.png").Problem);
        Check.Same("NotPicture", Fetch("/code.png").Problem);
        Check.Same("TooLarge", Fetch("/huge.png").Problem);
        Check.Same("TooLarge", Fetch("/lying.png").Problem);
        Check.Same("Failed", Fetch("/nothing.png").Problem);

        // An address in a message does not reach what is near.
        using var outside = new WebFetcher();
        before = site.Asked.Count;
        Check.That(outside.Fetch(new(site.Address + "/a.png?x=1")).GetAwaiter().GetResult().Problem == "Failed" && site.Asked.Count == before);
    }

    public void WhatIsNear()
    {
        foreach (var near in new[] { "127.0.0.1", "10.1.2.3", "192.168.1.1", "172.16.0.1", "172.31.9.9", "169.254.169.254", "100.64.0.1", "0.0.0.0", "224.0.0.1", "255.255.255.255", "::1", "fe80::1", "fc00::1", "fd12::1", "::ffff:192.168.1.1", "2002:c0a8:0101::1", "2001:0:1::1", "::" })
            Check.That(!WebFetcher.IsPublic(IPAddress.Parse(near)), near);
        foreach (var far in new[] { "1.1.1.1", "172.32.0.1", "193.168.1.1", "2606:4700::1111", "2001:4860:4860::8888" }) Check.That(WebFetcher.IsPublic(IPAddress.Parse(far)), far);
    }
}

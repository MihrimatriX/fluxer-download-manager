using Fluxer.Core.Downloads;
using Fluxer.Core.Http;
using Fluxer.Core.Media;
using Xunit;

namespace Fluxer.Integration.Tests;

public sealed class ProbeTests
{
    private const string Chrome = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/141.0.0.0 Safari/537.36";
    private const string Page = "<!DOCTYPE html><html><body>Just a moment...</body></html>";

    [Fact]
    public async Task Probe_TellsFilesPagesAndTorrentsApart()
    {
        await using var server = await FakeServer.StartAsync();
        server.Texts["/challenge"] = Page;
        server.Texts["/t"] = "d8:announce35:udp://tracker.example:1337/announce4:infod6:lengthi1ee";
        using var http = new HttpEngine();

        var file = await HttpProbe.RunAsync(http, server.Url(), null, CancellationToken.None);
        Assert.Equal(ProbeKind.File, file.Kind);
        Assert.Equal(server.Size, file.Size);
        Assert.True(file.Resumable);
        Assert.Equal("file.bin", file.FileName);

        Assert.Equal(ProbeKind.Html, (await HttpProbe.RunAsync(http, server.BaseUrl + "/challenge", null, CancellationToken.None)).Kind);
        Assert.Equal(ProbeKind.Torrent, (await HttpProbe.RunAsync(http, server.BaseUrl + "/t", null, CancellationToken.None)).Kind);
    }

    [Fact]
    public async Task Probe_FallsBackToOwnUserAgent_WhenTheBrowserOneIsRefused()
    {
        await using var server = await FakeServer.StartAsync();
        server.RejectUserAgentContaining = "Chrome";
        using var http = new HttpEngine();

        var (result, ctx) = await HttpProbe.RunWithFallbackAsync(http, server.Url(), new RequestContext("https://ref/", Chrome, "a=b"), CancellationToken.None);

        Assert.Equal(ProbeKind.File, result.Kind);
        Assert.NotNull(ctx);
        Assert.Null(ctx.UserAgent);            // ours is used from now on
        Assert.Equal("a=b", ctx.Cookies);      // the rest of the browser context is kept
    }

    [Fact]
    public async Task Download_ThatGetsAWebPage_FailsInsteadOfSavingHtml()
    {
        await using var server = await FakeServer.StartAsync();
        server.Texts["/setup.zip"] = Page;
        using var h = new Harness();
        var d = h.Create(server.BaseUrl + "/setup.zip");

        await Harness.RunAsync(d);

        Assert.Equal(DownloadState.Failed, d.Record.State);
        Assert.Equal("got-html", d.Record.Error);
        Assert.Empty(Directory.GetFiles(h.Dir, "*.html"));
    }

    [Fact]
    public async Task Rescue_AsksAgainWithTheSitesOwnAddressAsReferer()
    {
        await using var server = await FakeServer.StartAsync();
        server.RequireOwnReferer = true;
        using var http = new HttpEngine();

        var (result, ctx) = await HttpProbe.RunWithRescueAsync(http, server.Url(), null, null, CancellationToken.None);

        Assert.Equal(ProbeKind.File, result.Kind);
        Assert.Equal(server.BaseUrl + "/", ctx?.Referrer);
    }

    [Fact]
    public async Task Rescue_BorrowsTheBrowsersCookies_ForAPastedLink()
    {
        await using var server = await FakeServer.StartAsync();
        server.RequireCookie = "sid=1";
        using var http = new HttpEngine();
        string? asked = null;
        HttpProbe.BrowserContexts browsers = (url, _) =>
        {
            asked = url;
            // A browser without that site's cookies, and one that is signed in there.
            return Task.FromResult<IReadOnlyList<RequestContext>>([new(null, "Edge/1", null), new(null, "Firefox/1", "lang=tr; sid=1")]);
        };

        var (result, ctx) = await HttpProbe.RunWithRescueAsync(http, server.Url(), null, browsers, CancellationToken.None);

        Assert.Equal(server.Url(), asked);
        Assert.Equal(ProbeKind.File, result.Kind);
        Assert.Equal("lang=tr; sid=1", ctx?.Cookies);
        Assert.Equal("Firefox/1", ctx?.UserAgent);   // the cookies belong to that browser's session
    }

    [Fact]
    public async Task Rescue_CombinesCookiesAndReferer_WhenTheSiteWantsBoth()
    {
        await using var server = await FakeServer.StartAsync();
        server.RequireCookie = "sid=1";
        server.RequireOwnReferer = true;
        using var http = new HttpEngine();

        var (result, ctx) = await HttpProbe.RunWithRescueAsync(http, server.Url(), null,
            (_, _) => Task.FromResult<IReadOnlyList<RequestContext>>([new(null, null, "sid=1")]), CancellationToken.None);

        Assert.Equal(ProbeKind.File, result.Kind);
        Assert.Equal("sid=1", ctx?.Cookies);
        Assert.Equal(server.BaseUrl + "/", ctx?.Referrer);
    }

    [Fact]
    public async Task Rescue_KeepsThePage_WhenNothingHelps_AndLeavesBrowserCapturesAlone()
    {
        await using var server = await FakeServer.StartAsync();
        server.RequireCookie = "sid=1";
        using var http = new HttpEngine();
        var calls = 0;
        HttpProbe.BrowserContexts browsers = (_, _) => { calls++; return Task.FromResult<IReadOnlyList<RequestContext>>([]); };

        var (result, ctx) = await HttpProbe.RunWithRescueAsync(http, server.Url(), null, browsers, CancellationToken.None);
        Assert.Equal(ProbeKind.Html, result.Kind);
        Assert.Null(ctx);
        Assert.Equal(1, calls);

        // A capture already carries the browser's session: asking the browser again would not change anything.
        (result, _) = await HttpProbe.RunWithRescueAsync(http, server.Url(), new RequestContext("https://page/", "Chrome/1", "sid=0"), browsers, CancellationToken.None);
        Assert.Equal(ProbeKind.Html, result.Kind);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Rescue_SurvivesABrowserBridgeThatFails()
    {
        await using var server = await FakeServer.StartAsync();
        server.RequireCookie = "sid=1";
        using var http = new HttpEngine();

        var (result, _) = await HttpProbe.RunWithRescueAsync(http, server.Url(), null,
            (_, _) => throw new IOException("pipe broken"), CancellationToken.None);

        Assert.Equal(ProbeKind.Html, result.Kind);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(405)]
    [InlineData(416)]
    [InlineData(501)]
    public async Task Probe_FallsBackToPlainGet_WhenRangeIsRejected(int rejectCode)
    {
        await using var server = await FakeServer.StartAsync();
        server.Size = 64 * 1024;
        server.RejectRangeStatus = rejectCode;
        using var http = new HttpEngine();

        var result = await HttpProbe.RunAsync(http, server.Url(), null, CancellationToken.None);

        Assert.Equal(ProbeKind.File, result.Kind);
        Assert.Equal(server.Size, result.Size);
        Assert.False(result.Resumable);
    }

    [Fact]
    public async Task Probe_RecognizesZeroByteFile_FromEmpty416()
    {
        await using var server = await FakeServer.StartAsync();
        server.Size = 0;
        using var http = new HttpEngine();

        var result = await HttpProbe.RunAsync(http, server.Url(), null, CancellationToken.None);

        Assert.Equal(ProbeKind.File, result.Kind);
        Assert.Equal(0, result.Size);
        Assert.False(result.Resumable);
    }

    [Fact]
    public async Task Redirect_CarriesSetCookieToNextHop_AndUpdatesExistingCookie()
    {
        await using var server = await FakeServer.StartAsync();
        server.Size = 16 * 1024;
        server.Redirects["/go"] = ("/dl/file.bin", [
            "dl_tok=ok; Path=/; HttpOnly",
            "sid=fresh; Path=/; Expires=Wed, 21 Oct 2030 07:28:00 GMT",
        ]);
        string? seenCookie = null;
        server.Intercept = ctx =>
        {
            if (ctx.Request.Path == "/dl/file.bin") seenCookie = ctx.Request.Headers.Cookie.ToString();
            return Task.FromResult(false);
        };
        server.RequireCookie = "dl_tok=ok";
        using var http = new HttpEngine();

        var result = await HttpProbe.RunAsync(http, server.BaseUrl + "/go", new RequestContext(null, null, "sid=old; keep=yes"), CancellationToken.None);

        Assert.Equal(ProbeKind.File, result.Kind);
        Assert.Equal(server.Url(), result.FinalUrl);
        Assert.NotNull(seenCookie);
        var parts = seenCookie!.Split(';').Select(p => p.Trim()).ToHashSet();
        Assert.Contains("dl_tok=ok", parts);
        Assert.Contains("sid=fresh", parts);
        Assert.Contains("keep=yes", parts);
        Assert.DoesNotContain("sid=old", parts);

        // Synchronous Send (used by plugins) follows redirects with Set-Cookie too.
        using var syncReq = HttpEngine.NewRequest(HttpMethod.Get, server.BaseUrl + "/go", new RequestContext(null, null, "sid=old"));
        using var syncResp = http.Client.Send(syncReq, HttpCompletionOption.ResponseHeadersRead, CancellationToken.None);
        Assert.Equal(System.Net.HttpStatusCode.OK, syncResp.StatusCode);
    }

    [Fact]
    public async Task Redirect_DoesNotLeakOriginCookies_ToUnrelatedHost()
    {
        await using var origin = await FakeServer.StartAsync();
        await using var cdn = await FakeServer.StartAsync();
        cdn.Size = 8 * 1024;
        string? leaked = null;
        cdn.Intercept = ctx =>
        {
            leaked = ctx.Request.Headers.Cookie.ToString();
            return Task.FromResult(false);
        };
        var cdnUrl = cdn.Url().Replace("127.0.0.1", "localhost", StringComparison.Ordinal);
        origin.Redirects["/go"] = (cdnUrl, null);
        using var http = new HttpEngine();

        var result = await HttpProbe.RunAsync(http, origin.BaseUrl + "/go", new RequestContext(null, null, "session=secret"), CancellationToken.None);

        Assert.Equal(ProbeKind.File, result.Kind);
        Assert.Equal("", leaked);
    }

    [Fact]
    public async Task Rescue_AddsSiteReferer_EvenWhenCookiesAlreadyExist()
    {
        await using var server = await FakeServer.StartAsync();
        server.RequireCookie = "sid=1";
        server.RequireOwnReferer = true;
        using var http = new HttpEngine();
        var calls = 0;
        HttpProbe.BrowserContexts browsers = (_, _) => { calls++; return Task.FromResult<IReadOnlyList<RequestContext>>([]); };

        var (result, ctx) = await HttpProbe.RunWithRescueAsync(http, server.Url(), new RequestContext(null, "Chrome/1", "sid=1"), browsers, CancellationToken.None);

        Assert.Equal(ProbeKind.File, result.Kind);
        Assert.Equal(server.BaseUrl + "/", ctx?.Referrer);
        Assert.Equal("sid=1", ctx?.Cookies);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task Captured_UsesTabUrlFallback_AndSiteOriginForCrossSiteReferer()
    {
        await using var server = await FakeServer.StartAsync();
        server.RequireCookie = "sid=1";
        server.RequireOwnReferer = true;
        using var http = new HttpEngine();
        CookieEntry[] cookies = [new("sid", "1", "127.0.0.1", "/", false, true, null)];

        // Referrer stripped (no-referrer policy): tabUrl provides the missing Referer.
        var (url1, res1, ctx1) = await HttpProbe.RunCapturedAsync(
            http, server.Url(), null, referrer: null, tabUrl: server.BaseUrl + "/thread/1", userAgent: Chrome, cookies, null, CancellationToken.None);
        Assert.Equal(server.Url(), url1);
        Assert.Equal(ProbeKind.File, res1.Kind);
        Assert.Equal(server.BaseUrl + "/thread/1", ctx1.Referrer);

        // External referrer refused by hotlink check: falls back to target site origin.
        var (url2, res2, ctx2) = await HttpProbe.RunCapturedAsync(
            http, server.Url(), null, referrer: "https://external.example/post", tabUrl: null, userAgent: Chrome, cookies, null, CancellationToken.None);
        Assert.Equal(server.Url(), url2);
        Assert.Equal(ProbeKind.File, res2.Kind);
        Assert.Equal(server.BaseUrl + "/", ctx2.Referrer);
    }

    [Fact]
    public async Task Captured_FallsBackToFinalUrl_WithScopedCookies_WhenInitialUrlIsConsumed()
    {
        await using var portal = await FakeServer.StartAsync();
        await using var cdn = await FakeServer.StartAsync();
        cdn.Size = 32 * 1024;
        portal.Texts["/once"] = FakeServer.SignInPage;   // one-time redirect already consumed by the browser
        string? cdnCookie = null;
        cdn.Intercept = ctx =>
        {
            cdnCookie = ctx.Request.Headers.Cookie.ToString();
            return Task.FromResult(false);
        };
        cdn.RequireCookie = "cdn_tok=9";
        var finalUrl = cdn.Url().Replace("127.0.0.1", "localhost", StringComparison.Ordinal);
        CookieEntry[] cookies =
        [
            new("site_sid", "secret", "127.0.0.1", "/", false, true, null),
            new("cdn_tok", "9", "localhost", "/", false, true, null),
        ];
        using var http = new HttpEngine();

        var (effectiveUrl, result, ctx) = await HttpProbe.RunCapturedAsync(
            http, portal.BaseUrl + "/once", finalUrl, referrer: portal.BaseUrl + "/", tabUrl: portal.BaseUrl + "/",
            userAgent: Chrome, cookies, null, CancellationToken.None);

        Assert.Equal(finalUrl, effectiveUrl);
        Assert.Equal(ProbeKind.File, result.Kind);
        Assert.Equal("cdn_tok=9", ctx.Cookies);
        Assert.Equal("cdn_tok=9", cdnCookie);   // portal's cookie was never sent to cdn
    }

    [Fact]
    public async Task CheckNewLinkWithRescue_BorrowsFreshCookies_AndHandlesRejectedRange()
    {
        await using var server = await FakeServer.StartAsync();
        server.Size = 64 * 1024;
        server.RequireCookie = "sid=fresh";
        using var h = new Harness();
        var rec = new DownloadRecord
        {
            Kind = DownloadKind.Http,
            FileName = "file.bin",
            SaveDirectory = h.Dir,
            TotalBytes = server.Size,
            Http = new HttpInfo { Url = server.Url() },
        };
        h.Db.Insert(rec);
        rec.Http.Cookies = "sid=expired";   // set in memory so Linux test runs without DPAPI
        var d = h.Create(server.Url(), existing: rec);

        // Old cookie fails, then rescue fetches fresh cookies from the browser bridge.
        var (check, rescued) = await d.CheckNewLinkWithRescueAsync(
            server.Url(), null,
            (_, _) => Task.FromResult<IReadOnlyList<RequestContext>>([new(null, "Chrome/141", "sid=fresh")]),
            CancellationToken.None);

        Assert.True(check.Reachable);
        Assert.True(check.SizeMatches);
        Assert.True(check.SupportsRanges);
        Assert.Equal("sid=fresh", rescued?.Cookies);

        // Range-rejected server still checks cleanly via plain GET (with SupportsRanges = false).
        server.RejectRangeStatus = 416;
        var plain = await d.CheckNewLinkAsync(server.Url(), rescued, CancellationToken.None);
        Assert.True(plain.Reachable);
        Assert.True(plain.SizeMatches);
        Assert.False(plain.SupportsRanges);
    }
}

public sealed class QueueOrderTests
{
    [Fact]
    public void Reorder_MovesSelectionAsABlock_AndPersists()
    {
        using var h = new Harness();
        var queue = new DownloadQueue(h.Db, () => h.Settings, r => h.Create(r.Http!.Url, existing: r));
        var ids = Enumerable.Range(0, 5)
            .Select(i => queue.Add(new DownloadRecord { Kind = DownloadKind.Http, SaveDirectory = h.Dir, Http = new HttpInfo { Url = $"http://x/{i}" } }, start: false).Id)
            .ToList();
        string Order() => string.Join(",", h.Db.LoadAll().OrderBy(r => r.QueueOrder).Select(r => r.Http!.Url[^1]));

        var stateEvents = 0;
        var reorderEvents = 0;
        queue.StateChanged += _ => stateEvents++;
        queue.Reordered += () => reorderEvents++;

        queue.Reorder([ids[3], ids[4]], DownloadQueue.Move.Top);
        Assert.Equal("3,4,0,1,2", Order());
        // Reordering is not a state change: no "completed" toasts/cards for untouched downloads.
        Assert.Equal(0, stateEvents);
        Assert.Equal(1, reorderEvents);
        queue.Reorder([ids[0]], DownloadQueue.Move.Up);
        Assert.Equal("3,0,4,1,2", Order());
        queue.Reorder([ids[3]], DownloadQueue.Move.Bottom);
        Assert.Equal("0,4,1,2,3", Order());
        queue.Reorder([ids[4]], DownloadQueue.Move.Down);
        Assert.Equal("0,1,4,2,3", Order());
    }
}

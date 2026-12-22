using System.Net.Http.Headers;
using System.Text;
using Fluxer.Core.Downloads;

namespace Fluxer.Core.Http;

public enum ProbeKind { File, Html, Torrent, Error }

public sealed record ProbeResult(ProbeKind Kind, int Status, long? Size, string? FileName, string? MediaType, bool Resumable, string? FinalUrl = null);

/// Asks for the first 64 bytes to learn what a URL really serves before committing to it.
/// Sites behind Cloudflare, one-time links or session checks answer non-browser clients with an
/// HTML page; a captured download must not turn into "f3a87…0362.html".
public static class HttpProbe
{
    private const int Sniff = 64;
    public const int MaxTorrentBytes = 10 * 1024 * 1024;

    public static async Task<ProbeResult> RunAsync(HttpEngine engine, string url, RequestContext? ctx, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            var req = HttpEngine.NewRequest(HttpMethod.Get, url, ctx);
            req.Headers.Range = new RangeHeaderValue(0, Sniff - 1);
            var resp = await engine.Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            try
            {
                var status = (int)resp.StatusCode;
                var emptyRange = status == 416 && resp.Content.Headers.ContentRange is { HasLength: true, Length: 0 };
                // Some dynamic endpoints reject Range requests (400/405/416/501) even though a plain GET serves the file.
                if (!emptyRange && status is 400 or 405 or 416 or 501)
                {
                    resp.Dispose();
                    resp = await engine.Client.SendAsync(HttpEngine.NewRequest(HttpMethod.Get, url, ctx), HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                    status = (int)resp.StatusCode;
                }

                var finalUri = resp.RequestMessage?.RequestUri ?? new Uri(url);
                if (!emptyRange && status is not (200 or 206))
                    return new(ProbeKind.Error, status, null, null, null, false, finalUri.AbsoluteUri);

                var head = new byte[Sniff];
                var read = 0;
                if (!emptyRange)
                {
                    await using var s = await resp.Content.ReadAsStreamAsync(timeout.Token);
                    int n;
                    while (read < Sniff && (n = await s.ReadAsync(head.AsMemory(read), timeout.Token)) > 0) read += n;
                }

                var partial = status == 206;
                var size = emptyRange ? 0 : partial ? resp.Content.Headers.ContentRange?.Length : resp.Content.Headers.ContentLength;
                var media = resp.Content.Headers.ContentType?.MediaType;
                var name = FileNameResolver.Resolve(resp.Content.Headers.ContentDisposition, finalUri, media);
                return new(Classify(media, head.AsSpan(0, read)), status, size, name, media, partial && size is not null, finalUri.AbsoluteUri);
            }
            finally { resp.Dispose(); }
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            Serilog.Log.Information("Probe of {Host} failed: {Error}", new Uri(url).Host, e.InnerException?.Message ?? e.Message);
            return new(ProbeKind.Error, 0, null, null, null, false);
        }
    }

    /// Probes with the browser's headers first. Some servers drop or challenge a request that claims
    /// to be Chrome but does not have Chrome's TLS fingerprint; if that happens, retry once with our
    /// own User-Agent and, when that works, return the context that worked for the download.
    public static async Task<(ProbeResult Result, RequestContext? Context)> RunWithFallbackAsync(
        HttpEngine engine, string url, RequestContext? ctx, CancellationToken ct)
    {
        var first = await RunAsync(engine, url, ctx, ct);
        if (first.Kind is ProbeKind.File or ProbeKind.Torrent || ctx?.UserAgent is null) return (first, ctx);
        var plain = ctx with { UserAgent = null };
        var second = await RunAsync(engine, url, plain, ct);
        if (second.Kind is not (ProbeKind.File or ProbeKind.Torrent)) return (first, ctx);
        Serilog.Log.Information("Probe of {Host}: browser User-Agent refused, using Fluxer's", new Uri(url).Host);
        return (second, plain);
    }

    /// The User-Agent and cookies each browser with the extension would send with a URL (the cookie bridge).
    public delegate Task<IReadOnlyList<RequestContext>> BrowserContexts(string url, CancellationToken ct);

    /// For a link without the browser's session (typed, pasted, copied): when the server answers with a web page
    /// or refuses it (sign-in, "cookies not found", hotlink protection), ask again the way the browser would:
    /// first with the site's own address as Referer, then with each connected browser's cookies for that link.
    /// The context that got the file is returned, so the download sends the same headers.
    public static async Task<(ProbeResult Result, RequestContext? Context)> RunWithRescueAsync(
        HttpEngine engine, string url, RequestContext? ctx, BrowserContexts? browsers, CancellationToken ct)
    {
        var first = await RunWithFallbackAsync(engine, url, ctx, ct);
        if (!NeedsSession(first.Result)) return first;

        var origin = SiteOrigin(url);
        var withOrigin = string.IsNullOrEmpty(ctx?.Referrer) && origin is not null;
        if (withOrigin)
        {
            var r = await RunWithFallbackAsync(engine, url, (ctx ?? new(null, null, null)) with { Referrer = origin }, ct);
            if (Found(r.Result)) return Rescued(r, "site Referer");
        }

        if (!string.IsNullOrEmpty(ctx?.Cookies) || browsers is null) return first;

        // Ask for the link's cookies; if the first probe redirected to another host on the same site
        // (e.g. site.com/dl -> files.site.com/get), host-only cookies may live on that target host too.
        var urlsToAsk = new List<string> { url };
        if (first.Result.FinalUrl is { } finalUrl && Uri.TryCreate(url, UriKind.Absolute, out var origUri)
            && Uri.TryCreate(finalUrl, UriKind.Absolute, out var finalUri)
            && !string.Equals(origUri.Host, finalUri.Host, StringComparison.OrdinalIgnoreCase)
            && HttpEngine.SameSite(origUri, finalUri))
            urlsToAsk.Add(finalUrl);

        foreach (var askUrl in urlsToAsk)
        {
            IReadOnlyList<RequestContext> contexts;
            try { contexts = await browsers(askUrl, ct); }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                Serilog.Log.Information("Browser cookies for {Host}: {Error}", new Uri(askUrl).Host, e.Message);
                continue;
            }
            foreach (var b in contexts.Where(b => !string.IsNullOrEmpty(b.Cookies)))
            {
                var session = new RequestContext(ctx?.Referrer, b.UserAgent ?? ctx?.UserAgent, b.Cookies);
                var r = await RunWithFallbackAsync(engine, url, session, ct);
                if (Found(r.Result)) return Rescued(r, "browser cookies");
                if (!withOrigin) continue;
                r = await RunWithFallbackAsync(engine, url, session with { Referrer = origin }, ct);
                if (Found(r.Result)) return Rescued(r, "browser cookies and site Referer");
            }
        }
        return first;

        static bool Found(ProbeResult p) => p.Kind is ProbeKind.File or ProbeKind.Torrent;
        (ProbeResult, RequestContext?) Rescued((ProbeResult, RequestContext?) r, string how)
        {
            Serilog.Log.Information("Probe of {Host}: got the file with {How}", new Uri(url).Host, how);
            return r;
        }
    }

    /// Probes a download sent by the browser extension (intercept, context menu, or popup quick-add).
    /// Scopes multi-host browser cookies to the URL being probed, falls back to tabUrl / site origin
    /// when Referer was stripped, and falls back to `finalUrl` when `url` is a one-time or cross-domain
    /// redirect whose first hop no longer serves the file.
    public static async Task<(string Url, ProbeResult Result, RequestContext Context)> RunCapturedAsync(
        HttpEngine engine, string url, string? finalUrl, string? referrer, string? tabUrl, string? userAgent,
        IReadOnlyList<Media.CookieEntry>? cookies, BrowserContexts? browsers, CancellationToken ct)
    {
        var initialRef = ValidHttp(referrer) ?? ValidHttp(tabUrl);
        var (probe, ctx) = await ProbeOneAsync(url, initialRef);
        if (Found(probe)) return (url, probe, ctx);

        if (ValidHttp(finalUrl) is { } resolved && !string.Equals(resolved, url, StringComparison.Ordinal))
        {
            var finalRef = ValidHttp(referrer) ?? ValidHttp(tabUrl) ?? SiteOrigin(url);
            var (finalProbe, finalCtx) = await ProbeOneAsync(resolved, finalRef);
            if (Found(finalProbe))
            {
                Serilog.Log.Information("Probe of {Host}: fell back to browser finalUrl on {FinalHost}", new Uri(url).Host, new Uri(resolved).Host);
                return (resolved, finalProbe, finalCtx);
            }
        }
        return (url, probe, ctx);

        async Task<(ProbeResult Result, RequestContext Context)> ProbeOneAsync(string targetUrl, string? targetRef)
        {
            var initial = new RequestContext(targetRef, userAgent, CookiesFor(targetUrl));
            var (r, used) = await RunWithRescueAsync(engine, targetUrl, initial, browsers, ct);
            var working = used ?? initial;
            // Cross-site referrer (or missing referrer after rescue): try the target site's own origin once.
            if (!Found(r) && NeedsSession(r) && SiteOrigin(targetUrl) is { } origin
                && (working.Referrer is null || !working.Referrer.StartsWith(origin, StringComparison.OrdinalIgnoreCase)))
            {
                var retry = await RunWithFallbackAsync(engine, targetUrl, working with { Referrer = origin }, ct);
                if (Found(retry.Result))
                {
                    Serilog.Log.Information("Probe of {Host}: got the file with site Referer", new Uri(targetUrl).Host);
                    return (retry.Result, retry.Context ?? working with { Referrer = origin });
                }
            }
            return (r, working);
        }

        string? CookiesFor(string targetUrl)
        {
            if (cookies is not { Count: > 0 }) return null;
            if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out var u)) return Media.Cookies.ToHeader(cookies);
            var matched = Media.Cookies.ForUrl(cookies, u);
            return matched.Count > 0 ? Media.Cookies.ToHeader(matched) : null;
        }

        static string? ValidHttp(string? s) =>
            Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? s : null;
        static bool Found(ProbeResult p) => p.Kind is ProbeKind.File or ProbeKind.Torrent;
    }

    /// A page instead of the file, or a refusal that a session or a Referer can turn around.
    internal static bool NeedsSession(ProbeResult p) => p.Kind == ProbeKind.Html || p is { Kind: ProbeKind.Error, Status: 401 or 403 };

    /// "https://host/" (with a non-default port), what a page on that site sends as its Referer.
    internal static string? SiteOrigin(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? u.GetLeftPart(UriPartial.Authority) + "/" : null;

    internal static ProbeKind Classify(string? mediaType, ReadOnlySpan<byte> head)
    {
        if (mediaType is "application/x-bittorrent" || LooksLikeTorrent(head)) return ProbeKind.Torrent;
        if (mediaType is "text/html" or "application/xhtml+xml" || LooksLikeHtml(head)) return ProbeKind.Html;
        return ProbeKind.File;
    }

    /// A .torrent is a bencoded dictionary whose first key is one of a few well-known names.
    internal static bool LooksLikeTorrent(ReadOnlySpan<byte> head)
    {
        var s = Encoding.ASCII.GetString(head);
        return s.StartsWith('d') && (s.Contains(":announce", StringComparison.Ordinal) || s.Contains(":info", StringComparison.Ordinal)
               || s.Contains(":created by", StringComparison.Ordinal) || s.Contains(":comment", StringComparison.Ordinal)
               || s.Contains(":url-list", StringComparison.Ordinal) || s.Contains(":creation date", StringComparison.Ordinal));
    }

    internal static bool LooksLikeHtml(ReadOnlySpan<byte> head)
    {
        var s = Encoding.UTF8.GetString(head).TrimStart('﻿', ' ', '\t', '\r', '\n');
        return s.StartsWith("<!doctype html", StringComparison.OrdinalIgnoreCase) || s.StartsWith("<html", StringComparison.OrdinalIgnoreCase);
    }

    /// Whole .torrent into memory (they are small); null if it is not one.
    public static async Task<byte[]?> FetchTorrentAsync(HttpEngine engine, string url, RequestContext? ctx, CancellationToken ct)
    {
        using var req = HttpEngine.NewRequest(HttpMethod.Get, url, ctx);
        using var resp = await engine.Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentLength > MaxTorrentBytes) return null;
        using var buffer = new MemoryStream();
        await using (var s = await resp.Content.ReadAsStreamAsync(ct))
        {
            var chunk = new byte[81920];
            int n;
            while ((n = await s.ReadAsync(chunk, ct)) > 0)
            {
                buffer.Write(chunk, 0, n);
                if (buffer.Length > MaxTorrentBytes) return null;
            }
        }
        var bytes = buffer.ToArray();
        return LooksLikeTorrent(bytes.AsSpan(0, Math.Min(Sniff, bytes.Length))) ? bytes : null;
    }
}

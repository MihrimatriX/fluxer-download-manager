using System.Net;
using System.Net.Sockets;

namespace Fluxer.Core.Http;

/// Shared HTTP stack: one SocketsHttpHandler for all downloads (connection pool), and the global
/// HTTP rate limit. Torrent limits live in MonoTorrent, not here.
public sealed class HttpEngine : IDisposable
{
    public const string DefaultUserAgent = "Fluxer/0.1";

    private HttpClient _client;

    public HttpEngine(string? proxy = null) => _client = Build(proxy);

    public HttpClient Client => _client;

    /// The site rule for a request's host (set by the engine; reads the current settings). Static because
    /// requests are built in many places that only have a URL and a context.
    public static Func<string, Downloads.SiteRule?>? SiteRules { get; set; }
    public TokenBucket GlobalBucket { get; } = new();

    internal static readonly HttpRequestOptionsKey<string> RedirectCookiesKey = new("Fluxer.RedirectCookies");

    /// Proxy changes need a new handler; in-flight requests keep the old one until they finish.
    public void SetProxy(string? proxy) => _client = Build(proxy);

    private static HttpClient Build(string? proxy)
    {
        var handler = new SocketsHttpHandler
        {
            // Range offsets refer to the encoded entity; decompression would corrupt them.
            AutomaticDecompression = DecompressionMethods.None,
            UseCookies = false,                 // cookies are per download, sent as a header
            AllowAutoRedirect = false,          // RedirectHandler follows redirects and carries Set-Cookie forward
            MaxConnectionsPerServer = 256,      // per-download limits are ours
            ConnectTimeout = TimeSpan.FromSeconds(20),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
            EnableMultipleHttp2Connections = false,
            ConnectCallback = HappyEyeballsAsync,
            Credentials = new SiteCredentials(),
        };
        if (!string.IsNullOrWhiteSpace(proxy))
        {
            handler.Proxy = new WebProxy(proxy);
            handler.UseProxy = true;
        }
        return new HttpClient(new RedirectHandler(handler)) { Timeout = Timeout.InfiniteTimeSpan };
    }

    internal static bool SameSite(Uri a, Uri b) =>
        string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase) || SiteCrawler.SameSite(a, b);

    /// Merges cookies acquired from Set-Cookie during redirects on top of the initial Cookie header,
    /// replacing any cookie whose name was updated by the server.
    internal static string? MergeCookies(string? baseHeader, CookieCollection updates)
    {
        var pairs = new List<(string Name, string Value)>();
        if (!string.IsNullOrWhiteSpace(baseHeader))
        {
            foreach (var part in baseHeader.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var eq = part.IndexOf('=');
                if (eq <= 0) continue;
                var name = part[..eq].Trim();
                var val = part[(eq + 1)..].Trim();
                var idx = pairs.FindIndex(p => string.Equals(p.Name, name, StringComparison.Ordinal));
                if (idx >= 0) pairs[idx] = (name, val);
                else pairs.Add((name, val));
            }
        }
        foreach (Cookie c in updates)
        {
            var idx = pairs.FindIndex(p => string.Equals(p.Name, c.Name, StringComparison.Ordinal));
            if (idx >= 0) pairs[idx] = (c.Name, c.Value);
            else pairs.Add((c.Name, c.Value));
        }
        return pairs.Count == 0 ? null : string.Join("; ", pairs.Select(p => $"{p.Name}={p.Value}"));
    }

    /// Follows HTTP redirects per request with an isolated CookieContainer so Set-Cookie headers
    /// issued mid-redirect (download portals, auth bounces) reach the next hop, while never leaking
    /// the original site's cookies or Authorization header to unrelated hosts.
    private sealed class RedirectHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        private const int MaxRedirects = 10;

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var initialUri = request.RequestUri!;
            var initialCookie = ReadCookieHeader(request);
            var jar = new CookieContainer();
            var jarTouched = false;
            var current = request;

            for (var hops = 0; ; hops++)
            {
                HttpResponseMessage resp;
                try { resp = base.Send(current, cancellationToken); }
                catch
                {
                    if (!ReferenceEquals(current, request)) current.Dispose();
                    throw;
                }
                if (!TryPrepareNext(resp, current, initialUri, initialCookie, jar, ref jarTouched, hops, out var next))
                    return resp;
                resp.Dispose();
                if (!ReferenceEquals(current, request))
                {
                    if (ReferenceEquals(current.Content, next!.Content)) current.Content = null;
                    current.Dispose();
                }
                current = next!;
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var initialUri = request.RequestUri!;
            var initialCookie = ReadCookieHeader(request);
            var jar = new CookieContainer();
            var jarTouched = false;
            var current = request;

            for (var hops = 0; ; hops++)
            {
                HttpResponseMessage resp;
                try { resp = await base.SendAsync(current, cancellationToken).ConfigureAwait(false); }
                catch
                {
                    if (!ReferenceEquals(current, request)) current.Dispose();
                    throw;
                }
                if (!TryPrepareNext(resp, current, initialUri, initialCookie, jar, ref jarTouched, hops, out var next))
                    return resp;
                resp.Dispose();
                if (!ReferenceEquals(current, request))
                {
                    if (ReferenceEquals(current.Content, next!.Content)) current.Content = null;
                    current.Dispose();
                }
                current = next!;
            }
        }

        private static bool TryPrepareNext(HttpResponseMessage resp, HttpRequestMessage current, Uri initialUri, string? initialCookie,
            CookieContainer jar, ref bool jarTouched, int hops, out HttpRequestMessage? next)
        {
            next = null;
            if (hops >= MaxRedirects || !IsRedirect(resp.StatusCode) || resp.Headers.Location is not { } loc) return false;
            var currentUri = current.RequestUri!;
            var nextUri = loc.IsAbsoluteUri ? loc : new Uri(currentUri, loc);
            if (nextUri.Scheme is not ("http" or "https")) return false;
            if (string.Equals(currentUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && string.Equals(nextUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
                return false;

            if (resp.Headers.TryGetValues("Set-Cookie", out var setCookies))
            {
                foreach (var sc in setCookies)
                {
                    try { jar.SetCookies(currentUri, sc); jarTouched = true; }
                    catch (CookieException) { }
                }
            }

            var method = resp.StatusCode == HttpStatusCode.SeeOther
                         || (resp.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found && current.Method == HttpMethod.Post)
                ? HttpMethod.Get
                : current.Method;

            var req = new HttpRequestMessage(method, nextUri)
            {
                Version = current.Version,
                VersionPolicy = current.VersionPolicy,
            };
            if (current.Content is not null && method == current.Method) req.Content = current.Content;

            var sameOrigin = Uri.Compare(currentUri, nextUri, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;
            foreach (var h in current.Headers)
            {
                if (h.Key.Equals("Host", StringComparison.OrdinalIgnoreCase)
                    || h.Key.Equals("Cookie", StringComparison.OrdinalIgnoreCase)
                    || (!sameOrigin && h.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase)))
                    continue;
                req.Headers.TryAddWithoutValidation(h.Key, h.Value);
            }

            var baseCookie = SameSite(initialUri, nextUri)
                ? initialCookie
                : SiteRules?.Invoke(nextUri.Host) is { CookiesProtected: not null } nextRule ? nextRule.Cookies : null;
            var updates = jar.GetCookies(nextUri);
            var merged = MergeCookies(baseCookie, updates);
            if (!string.IsNullOrEmpty(merged)) req.Headers.TryAddWithoutValidation("Cookie", merged);
            if (jarTouched && updates.Count > 0 && !string.IsNullOrEmpty(merged)) req.Options.Set(RedirectCookiesKey, merged);

            next = req;
            return true;
        }

        private static bool IsRedirect(HttpStatusCode code) => code is
            HttpStatusCode.MultipleChoices or HttpStatusCode.MovedPermanently or HttpStatusCode.Found
            or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

        private static string? ReadCookieHeader(HttpRequestMessage req) =>
            req.Headers.TryGetValues("Cookie", out var values) ? string.Join("; ", values) : null;
    }

    /// RFC 8305-style connect: the default handler tries addresses one after another, so a host
    /// with a broken IPv6 route stalls every request until the OS gives up (~21 s). Here IPv6 and
    /// IPv4 attempts are interleaved and staggered by 250 ms; the first socket to connect wins.
    internal static async ValueTask<Stream> HappyEyeballsAsync(SocketsHttpConnectionContext ctx, CancellationToken ct)
    {
        var (host, port) = (ctx.DnsEndPoint.Host, ctx.DnsEndPoint.Port);
        var addresses = IPAddress.TryParse(host, out var literal) ? [literal] : await Dns.GetHostAddressesAsync(host, ct);
        var v6 = addresses.Where(a => a.AddressFamily == AddressFamily.InterNetworkV6).ToList();
        var v4 = addresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).ToList();
        var ordered = new List<IPAddress>();
        for (var i = 0; i < Math.Max(v6.Count, v4.Count); i++)
        {
            if (i < v6.Count) ordered.Add(v6[i]);
            if (i < v4.Count) ordered.Add(v4[i]);
        }

        using var race = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pending = new List<Task<Socket>>();
        Exception? last = null;
        var next = 0;
        while (next < ordered.Count || pending.Count > 0)
        {
            if (next < ordered.Count) pending.Add(ConnectOneAsync(ordered[next++], port, race.Token));
            var stagger = next < ordered.Count ? Task.Delay(250, race.Token) : null;
            var done = await Task.WhenAny(stagger is null ? [.. pending] : [.. pending, stagger]);
            if (done == stagger) continue;

            var attempt = (Task<Socket>)done;
            pending.Remove(attempt);
            if (attempt.IsCompletedSuccessfully)
            {
                await race.CancelAsync();
                foreach (var loser in pending)
                    _ = loser.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); }, TaskScheduler.Default);
                return new NetworkStream(attempt.Result, ownsSocket: true);
            }
            last = attempt.Exception?.InnerException ?? last;
        }
        ct.ThrowIfCancellationRequested();
        throw last ?? new SocketException((int)SocketError.HostNotFound);

        static async Task<Socket> ConnectOneAsync(IPAddress address, int port, CancellationToken ct)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(address, port, ct);
                return socket;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    }

    public static HttpRequestMessage NewRequest(HttpMethod method, string url, Downloads.RequestContext? ctx) =>
        NewRequest(method, url, ctx, Uri.TryCreate(url, UriKind.Absolute, out var u) ? SiteRules?.Invoke(u.Host) : null);

    internal static HttpRequestMessage NewRequest(HttpMethod method, string url, Downloads.RequestContext? ctx, Downloads.SiteRule? rule)
    {
        var req = new HttpRequestMessage(method, url)
        {
            // HTTP/2 multiplexes onto one TCP connection, which defeats multi-connection downloading.
            Version = HttpVersion.Version11,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };
        // A site rule is the user's explicit wish, so its User-Agent wins over the browser's; its Referer only fills a gap.
        req.Headers.TryAddWithoutValidation("User-Agent", rule?.UserAgent is { Length: > 0 } ua ? ua : ctx?.UserAgent ?? DefaultUserAgent);
        var referrer = !string.IsNullOrEmpty(ctx?.Referrer) ? ctx.Referrer : rule?.Referrer;
        if (!string.IsNullOrEmpty(referrer)) req.Headers.TryAddWithoutValidation("Referer", referrer);
        // Sent up front (HTTP Basic). The handler drops it when it follows a redirect, so it never reaches another
        // host; a challenge after that is answered by SiteCredentials for the new address.
        if (rule?.Authorization() is { } auth) req.Headers.TryAddWithoutValidation("Authorization", auth);
        // The browser's cookies are its current session; the site rule's only fill a gap, like its Referer.
        var cookies = !string.IsNullOrEmpty(ctx?.Cookies) ? ctx.Cookies : rule?.CookiesProtected is not null ? rule.Cookies : null;
        if (!string.IsNullOrEmpty(cookies)) req.Headers.TryAddWithoutValidation("Cookie", cookies);
        req.Headers.TryAddWithoutValidation("Accept", "*/*");
        req.Headers.TryAddWithoutValidation("Accept-Encoding", "identity");
        return req;
    }

    /// Answers a server's login challenge (Basic, Digest, NTLM) with the account of the site rule for that address.
    private sealed class SiteCredentials : ICredentials
    {
        public NetworkCredential? GetCredential(Uri uri, string authType) =>
            SiteRules?.Invoke(uri.Host) is { UserName: { Length: > 0 } user } rule ? new NetworkCredential(user, rule.Password) : null;
    }

    public void Dispose() => _client.Dispose();
}

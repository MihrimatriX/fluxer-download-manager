using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Fluxer.Integration.Tests;

/// Range-capable file server whose behaviour each test tunes: range support, per-connection
/// speed, dropped connections, concurrency limit (429), ETag/content changes, expiring tokens.
public sealed class FakeServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private int _concurrent;
    private int _dropBudget;

    public long Size { get; set; } = 4 * 1024 * 1024;
    public bool Ranges { get; set; } = true;
    /// No Content-Length → Kestrel uses chunked transfer encoding.
    public bool Chunked { get; set; }
    public int Version { get; set; } = 1;
    public string ETag => $"\"v{Version}\"";
    /// Bytes/second per response for a given range start; 0 = unlimited.
    public Func<long, long> RateFor { get; set; } = _ => 0;
    public int MaxConcurrent { get; set; }
    /// Status for requests over MaxConcurrent: 429, or 403 like some hosts' per-IP limit.
    public int OverLimitStatus { get; set; } = 429;
    /// Status for an invalid token (403 for most CDNs, 401 for session-cookie sites).
    public int ExpiredStatus { get; set; } = 403;
    /// Largest body a ranged response carries; the client must ask again for the rest (0 = no cap).
    public long MaxChunk { get; set; }
    public long DropAfter { get; set; }
    public int DropResponses { set => _dropBudget = value; }
    public HashSet<string>? ValidTokens { get; set; }
    /// Once more than FailAfterRequests file requests were served, every request gets this status (0 = never).
    public int FailStatus { get; set; }
    public int FailAfterRequests { get; set; }
    public string FileName { get; set; } = "file.bin";

    public int PeakConcurrent;
    public int Requests;
    public int Throttled;

    private FakeServer()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(o => o.Listen(IPAddress.Loopback, 0));
        _app = builder.Build();
        _app.Run(HandleAsync);
    }

    public string BaseUrl { get; private set; } = "";

    public static async Task<FakeServer> StartAsync()
    {
        var s = new FakeServer();
        await s._app.StartAsync();
        s.BaseUrl = s._app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return s;
    }

    public string Url(string? token = null) => $"{BaseUrl}/dl/{FileName}" + (token is null ? "" : $"?token={token}");

    public static byte ByteAt(long i, int version) => (byte)((i * 31) ^ (i >> 11) ^ (version * 97));

    public byte[] ExpectedSha256()
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buf = new byte[1 << 16];
        for (long off = 0; off < Size; off += buf.Length)
        {
            var n = (int)Math.Min(buf.Length, Size - off);
            for (var i = 0; i < n; i++) buf[i] = ByteAt(off + i, Version);
            sha.AppendData(buf, 0, n);
        }
        return sha.GetHashAndReset();
    }

    public string? RejectUserAgentContaining { get; set; }
    /// The file only comes with this cookie ("sid=1"); without it the answer is a sign-in page (200, text/html).
    public string? RequireCookie { get; set; }
    /// The file only comes to a request from the site itself (hotlink protection); otherwise the sign-in page.
    public bool RequireOwnReferer { get; set; }
    /// When > 0, any request carrying a Range header gets this HTTP status (simulates Range-hostile dynamic scripts).
    public int RejectRangeStatus { get; set; }
    public const string SignInPage = "<!DOCTYPE html><html><body>Cookies not found. Please sign in.</body></html>";

    /// Extra static text responses by path (e.g. checksum files); "<…" is served as text/html.
    public Dictionary<string, string> Texts { get; } = [];
    /// Extra static binary responses by path (e.g. zip archives).
    public Dictionary<string, byte[]> Blobs { get; } = [];
    /// Redirects by path: returns 302 with Location and optional Set-Cookie headers.
    public Dictionary<string, (string Location, string[]? SetCookies)> Redirects { get; } = [];
    /// Custom per-request hook; return true if handled.
    public Func<HttpContext, Task<bool>>? Intercept { get; set; }

    private async Task HandleAsync(HttpContext ctx)
    {
        if (RejectUserAgentContaining is { } bad && ctx.Request.Headers.UserAgent.ToString().Contains(bad, StringComparison.Ordinal))
        {
            ctx.Abort(); // like a bot filter dropping "Chrome" requests that lack Chrome's TLS fingerprint
            return;
        }
        if (Intercept is not null && await Intercept(ctx)) return;
        if (Redirects.TryGetValue(ctx.Request.Path.Value ?? "", out var redir))
        {
            ctx.Response.StatusCode = 302;
            ctx.Response.Headers.Location = redir.Location;
            if (redir.SetCookies is not null)
                foreach (var sc in redir.SetCookies) ctx.Response.Headers.Append("Set-Cookie", sc);
            return;
        }
        if (Texts.TryGetValue(ctx.Request.Path.Value ?? "", out var text))
        {
            ctx.Response.ContentType = text.StartsWith('<') ? "text/html" : "text/plain";
            await ctx.Response.WriteAsync(text);
            return;
        }
        if (Blobs.TryGetValue(ctx.Request.Path.Value ?? "", out var blob))
        {
            ctx.Response.ContentType = "application/octet-stream";
            ctx.Response.ContentLength = blob.Length;
            await ctx.Response.Body.WriteAsync(blob);
            return;
        }
        var cookieMissing = RequireCookie is { } need && !ctx.Request.Headers.Cookie.ToString().Split(';').Select(c => c.Trim()).Contains(need);
        var refererMissing = RequireOwnReferer && !ctx.Request.Headers.Referer.ToString().StartsWith(BaseUrl, StringComparison.Ordinal);
        if (cookieMissing || refererMissing)
        {
            ctx.Response.ContentType = "text/html";
            await ctx.Response.WriteAsync(SignInPage);
            return;
        }
        if (RejectRangeStatus > 0 && ctx.Request.Headers.ContainsKey("Range"))
        {
            ctx.Response.StatusCode = RejectRangeStatus;
            return;
        }
        var nth = Interlocked.Increment(ref Requests);
        if (FailStatus > 0 && nth > FailAfterRequests)
        {
            ctx.Response.StatusCode = FailStatus;
            return;
        }
        var c = Interlocked.Increment(ref _concurrent);
        int peak;
        while (c > (peak = Volatile.Read(ref PeakConcurrent)) && Interlocked.CompareExchange(ref PeakConcurrent, c, peak) != peak) { }
        try
        {
            if (ValidTokens is not null && !ValidTokens.Contains(ctx.Request.Query["token"].ToString()))
            {
                ctx.Response.StatusCode = ExpiredStatus;
                return;
            }
            if (MaxConcurrent > 0 && c > MaxConcurrent)
            {
                Interlocked.Increment(ref Throttled);
                ctx.Response.StatusCode = OverLimitStatus;
                ctx.Response.Headers.RetryAfter = "0";
                return;
            }

            long from = 0, to = Size - 1;
            var partial = false;
            var ifRange = ctx.Request.Headers.IfRange.ToString();
            if (Ranges && RangeHeaderValue.TryParse(ctx.Request.Headers.Range.ToString(), out var range)
                && (ifRange.Length == 0 || ifRange == ETag))
            {
                var r = range.Ranges.First();
                from = r.From ?? Size - r.To!.Value;
                to = r.To is { } t && r.From is not null ? Math.Min(t, Size - 1) : Size - 1;
                partial = true;
                if (from >= Size) { ctx.Response.StatusCode = 416; ctx.Response.Headers.ContentRange = $"bytes */{Size}"; return; }
                if (MaxChunk > 0) to = Math.Min(to, from + MaxChunk - 1);
            }

            var res = ctx.Response;
            res.StatusCode = partial ? 206 : 200;
            res.Headers.ETag = ETag;
            if (Ranges) res.Headers.AcceptRanges = "bytes";
            if (partial) res.Headers.ContentRange = $"bytes {from}-{to}/{Size}";
            res.Headers.ContentDisposition = $"attachment; filename=\"{FileName}\"";
            res.ContentType = "application/octet-stream";
            if (!Chunked) res.ContentLength = to - from + 1;

            var rate = RateFor(from);
            var drop = DropAfter > 0 && Interlocked.Decrement(ref _dropBudget) >= 0;
            var buf = new byte[16 * 1024];
            var started = DateTime.UtcNow;
            long sent = 0;
            for (var off = from; off <= to;)
            {
                var n = (int)Math.Min(buf.Length, to - off + 1);
                for (var i = 0; i < n; i++) buf[i] = ByteAt(off + i, Version);
                await res.Body.WriteAsync(buf.AsMemory(0, n), ctx.RequestAborted);
                off += n;
                sent += n;
                if (drop && sent >= DropAfter) { ctx.Abort(); return; }
                if (ValidTokens is { } valid && !valid.Contains(ctx.Request.Query["token"].ToString())) { ctx.Abort(); return; }
                if (rate > 0)
                {
                    var due = started + TimeSpan.FromSeconds(sent / (double)rate);
                    var wait = due - DateTime.UtcNow;
                    if (wait > TimeSpan.Zero) await Task.Delay(wait, ctx.RequestAborted);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        finally
        {
            Interlocked.Decrement(ref _concurrent);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

using System.Collections.Concurrent;

namespace Fluxer.Ipc;

// Cookie bridge (ARCHITECTURE.md §5.5). A link the user copies out of the browser and pastes into Fluxer
// arrives without the browser's session, and sites that check it answer with a sign-in or "cookies not
// found" page instead of the file. Native messaging only lets the browser start a conversation, so the
// extension keeps one port open (chrome.runtime.connectNative) and the app asks through it:
//
//   app ── pipe ──> native host ── stdout ──> extension   cookies.get    { url }
//   app <── pipe ── native host <── stdin ─── extension   cookies.result { userAgent, cookies }
//
// The host only relays these two messages, each checked on the way through.

/// Native host side: relays between the extension's port (stdin/stdout) and the app's pipe until the
/// browser closes the port. The app may start later or restart; the host keeps trying to reach it.
public static class BridgeRelay
{
    public static async Task RunAsync(Stream browserIn, Stream browserOut, byte[] hello,
        Func<CancellationToken, Task<Stream>> connectApp, TimeSpan retry, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Stream? app = null;

        // Browser → app. Ends the relay when the port closes (EOF), which is how the browser says goodbye.
        var fromBrowser = Task.Run(async () =>
        {
            try
            {
                while (await Framing.ReadAsync(browserIn, Protocol.MaxRequestBytes, stop.Token) is { } body)
                {
                    if (Envelope.Parse(body) is not { Type: MessageTypes.CookiesResult } || Volatile.Read(ref app) is not { } to) continue;
                    try { await Framing.WriteAsync(to, body, stop.Token); }
                    catch (Exception e) when (e is IOException or ObjectDisposedException) { }   // the app went away; it stopped waiting too
                }
            }
            catch (Exception e) when (e is IOException or InvalidDataException or OperationCanceledException) { }
            finally { await stop.CancelAsync(); }
        }, CancellationToken.None);

        // App → browser, reconnecting whenever the app is not there.
        while (!stop.IsCancellationRequested)
        {
            Stream pipe;
            try { pipe = await connectApp(stop.Token); }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
            {
                try { await Task.Delay(retry, stop.Token); } catch (OperationCanceledException) { }
                continue;
            }
            catch (OperationCanceledException) { break; }

            await using (pipe)
            {
                try
                {
                    await Framing.WriteAsync(pipe, hello, stop.Token);
                    Volatile.Write(ref app, pipe);
                    while (await Framing.ReadAsync(pipe, Protocol.MaxReplyBytes, stop.Token) is { } body)
                    {
                        // Only a well-formed request for one http(s) address goes to the browser.
                        if (Envelope.Parse(body) is not { Type: MessageTypes.CookiesGet, ProtocolVersion: Protocol.Version } msg
                            || string.IsNullOrEmpty(msg.Id) || !Protocol.IsHttpUrl(msg.PayloadAs<CookiesGet>()?.Url)) continue;
                        await Framing.WriteAsync(browserOut, body, stop.Token);
                    }
                }
                catch (Exception e) when (e is IOException or InvalidDataException or ObjectDisposedException or OperationCanceledException) { }
                finally { Volatile.Write(ref app, null); }
            }
            try { await Task.Delay(retry, stop.Token); } catch (OperationCanceledException) { }
        }
        await fromBrowser;
    }
}

/// App side: the browsers whose extension holds a bridge open, and the cookies.get round trip.
public sealed class BrowserBridge
{
    private readonly ConcurrentDictionary<Link, byte> _links = new();

    /// A browser connected (Settings → Browser integration shows when the extension was last seen).
    public event Action? Attached;

    public int Count => _links.Count;

    /// Serves one host connection that opened with bridge.hello, until it closes.
    public async Task ServeAsync(Stream pipe, BridgeHello hello, CancellationToken ct)
    {
        var link = new Link(pipe, hello.UserAgent);
        _links[link] = 0;
        Attached?.Invoke();
        try
        {
            while (await Framing.ReadAsync(pipe, Protocol.MaxRequestBytes, ct) is { } body)
            {
                if (Envelope.Parse(body) is { Type: MessageTypes.CookiesResult } msg && link.Pending.TryRemove(msg.Id, out var waiting))
                    waiting.TrySetResult(msg.PayloadAs<CookiesResult>() ?? new CookiesResult(null, null));
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException) { }
        finally
        {
            _links.TryRemove(link, out _);
            foreach (var w in link.Pending.Values) w.TrySetResult(null);
        }
    }

    /// What each connected browser would send with `url`; browsers that do not answer in time are left out.
    public async Task<IReadOnlyList<CookiesResult>> CookiesForAsync(string url, TimeSpan timeout, CancellationToken ct)
    {
        if (!Protocol.IsHttpUrl(url) || _links.IsEmpty) return [];
        var asks = _links.Keys.Select(l => l.AskAsync(url, timeout, ct)).ToArray();
        var answers = await Task.WhenAll(asks);
        return [.. answers.OfType<CookiesResult>()];
    }

    private sealed class Link(Stream pipe, string? userAgent)
    {
        private readonly SemaphoreSlim _write = new(1, 1);
        public ConcurrentDictionary<string, TaskCompletionSource<CookiesResult?>> Pending { get; } = new();

        public async Task<CookiesResult?> AskAsync(string url, TimeSpan timeout, CancellationToken ct)
        {
            var id = Guid.NewGuid().ToString("N");
            var answer = new TaskCompletionSource<CookiesResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
            Pending[id] = answer;
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(timeout);
                await _write.WaitAsync(limit.Token);
                try { await Framing.WriteAsync(pipe, Envelope.Create(id, MessageTypes.CookiesGet, new CookiesGet(url)).ToBytes(), limit.Token); }
                finally { _write.Release(); }
                var result = await answer.Task.WaitAsync(limit.Token);
                return result is { UserAgent: null } ? result with { UserAgent = userAgent } : result;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }   // this browser did not answer in time
            catch (Exception e) when (e is IOException or ObjectDisposedException) { return null; }
            finally { Pending.TryRemove(id, out _); }
        }
    }
}

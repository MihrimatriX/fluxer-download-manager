using System.Net;
using System.Net.Sockets;
using Fluxer.Ipc;
using Xunit;

namespace Fluxer.Integration.Tests;

/// The cookie bridge end to end: a test "extension" on the port, the native host's relay, the app's BrowserBridge.
/// Loopback sockets stand in for stdin/stdout and the named pipe, which only differ in how they are opened.
public sealed class BridgeTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task App_GetsTheBrowsersCookies_ThroughTheHost()
    {
        await using var rig = await Rig.StartAsync();
        rig.Answer = url => [new CookieDto("sid", "1", "files.example", "/", true, true, null)];

        var answers = await rig.App.CookiesForAsync("https://files.example/download.php?id=7", Wait, CancellationToken.None);

        var a = Assert.Single(answers);
        Assert.Equal("Chrome/141", a.UserAgent);
        Assert.Equal("sid", Assert.Single(a.Cookies!).Name);
        Assert.Equal("https://files.example/download.php?id=7", Assert.Single(rig.Asked));
    }

    [Fact]
    public async Task App_DoesNotAsk_ForAnythingButAnHttpLink()
    {
        await using var rig = await Rig.StartAsync();

        Assert.Empty(await rig.App.CookiesForAsync("file:///C:/Users/me/secret.txt", Wait, CancellationToken.None));
        Assert.Empty(rig.Asked);
    }

    [Fact]
    public async Task Host_DropsRequestsTheBrowserMustNotSee()
    {
        await using var rig = await Rig.StartAsync();
        // Written straight onto the pipe, as a process pretending to be the app could.
        await Framing.WriteAsync(rig.AppPipe!, Envelope.Create("x", MessageTypes.CookiesGet, new CookiesGet("chrome://settings")).ToBytes(), CancellationToken.None);
        await Framing.WriteAsync(rig.AppPipe!, Envelope.Create("y", MessageTypes.StatusGet, new Empty()).ToBytes(), CancellationToken.None);
        rig.Answer = _ => [];

        var answers = await rig.App.CookiesForAsync("https://ok.example/", Wait, CancellationToken.None);

        Assert.Single(answers);
        Assert.Equal(["https://ok.example/"], rig.Asked);   // only the valid request reached the browser
    }

    [Fact]
    public async Task ABrowserThatDoesNotAnswer_IsLeftOut_AfterTheTimeout()
    {
        await using var rig = await Rig.StartAsync();
        rig.Silent = true;

        var answers = await rig.App.CookiesForAsync("https://slow.example/", TimeSpan.FromMilliseconds(300), CancellationToken.None);

        Assert.Empty(answers);
    }

    [Fact]
    public async Task Relay_Ends_WhenTheBrowserClosesThePort_AndTheAppForgetsIt()
    {
        var rig = await Rig.StartAsync();
        Assert.Equal(1, rig.App.Count);

        await rig.DisposeAsync();   // the browser closes the port: EOF on the host's stdin

        await rig.Relay.WaitAsync(Wait);
        await WaitUntil(() => rig.App.Count == 0);
    }

    [Fact]
    public async Task Relay_WaitsForTheApp_AndReconnectsAfterItRestarts()
    {
        await using var rig = await Rig.StartAsync(appUpAfter: 2);   // the first two attempts find no app
        Assert.Equal(1, rig.App.Count);

        rig.AppPipe!.Dispose();                                       // Fluxer quits...
        await WaitUntil(() => rig.Connects >= 4 && rig.App.Count == 1); // ...and the host finds the next one

        rig.Answer = _ => [];
        Assert.Single(await rig.App.CookiesForAsync("https://again.example/", Wait, CancellationToken.None));
    }

    private static async Task WaitUntil(Func<bool> done)
    {
        var until = DateTime.UtcNow + Wait;
        while (!done())
        {
            Assert.True(DateTime.UtcNow < until, "timed out");
            await Task.Delay(20);
        }
    }

    private static async Task<(Stream A, Stream B)> PairAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var client = new TcpClient();
            var accept = listener.AcceptTcpClientAsync();
            await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            var server = await accept;
            return (client.GetStream(), server.GetStream());
        }
        finally { listener.Stop(); }
    }

    private sealed class Rig : IAsyncDisposable
    {
        private readonly CancellationTokenSource _cts = new();
        private Stream _browser = null!;     // the extension's end of the port
        private Stream _hostPort = null!;    // the host's stdin/stdout
        private int _failFirst;

        public BrowserBridge App { get; } = new();
        public Task Relay { get; private set; } = Task.CompletedTask;
        public Stream? AppPipe { get; private set; }   // the app's end of the current pipe connection
        public int Connects;
        public List<string> Asked { get; } = [];
        public Func<string, CookieDto[]> Answer { get; set; } = _ => [];
        public bool Silent { get; set; }

        public static async Task<Rig> StartAsync(int appUpAfter = 0)
        {
            var rig = new Rig { _failFirst = appUpAfter };
            (rig._browser, rig._hostPort) = await PairAsync();
            var hello = Envelope.Create("h", MessageTypes.BridgeHello, new BridgeHello("Chrome/141")).ToBytes();
            rig.Relay = BridgeRelay.RunAsync(rig._hostPort, rig._hostPort, hello, rig.ConnectAppAsync, TimeSpan.FromMilliseconds(50), CancellationToken.None);
            _ = rig.ExtensionAsync();
            await WaitUntil(() => rig.App.Count == 1);
            return rig;
        }

        // What PipeServer does with a connection that opens with bridge.hello.
        private async Task<Stream> ConnectAppAsync(CancellationToken ct)
        {
            if (Interlocked.Increment(ref Connects) <= _failFirst) throw new TimeoutException();
            var (hostEnd, appEnd) = await PairAsync();
            AppPipe = appEnd;
            _ = Task.Run(async () =>
            {
                var first = Envelope.Parse((await Framing.ReadAsync(appEnd, Protocol.MaxRequestBytes, _cts.Token))!);
                Assert.Equal(MessageTypes.BridgeHello, first!.Type);
                await App.ServeAsync(appEnd, first.PayloadAs<BridgeHello>()!, _cts.Token);
            });
            return hostEnd;
        }

        // The extension: answers each cookies.get it is handed.
        private async Task ExtensionAsync()
        {
            try
            {
                while (await Framing.ReadAsync(_browser, Protocol.MaxRequestBytes, _cts.Token) is { } body)
                {
                    var ask = Envelope.Parse(body)!;
                    var url = ask.PayloadAs<CookiesGet>()!.Url;
                    lock (Asked) Asked.Add(url);
                    if (Silent) continue;
                    var reply = Envelope.Create(ask.Id, MessageTypes.CookiesResult, new CookiesResult(null, Answer(url)));
                    await Framing.WriteAsync(_browser, reply.ToBytes(), _cts.Token);
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
        }

        public async ValueTask DisposeAsync()
        {
            await _cts.CancelAsync();
            _browser.Dispose();
            try { await Relay.WaitAsync(Wait); } catch (TimeoutException) { }
            _hostPort.Dispose();
            AppPipe?.Dispose();
            _cts.Dispose();
        }
    }
}

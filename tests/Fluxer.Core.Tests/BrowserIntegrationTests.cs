using System.Text.Json;
using Fluxer.Core.Media;
using Fluxer.Core.Platform.Windows;
using Fluxer.Ipc;
using Xunit;

namespace Fluxer.Core.Tests;

public sealed class BrowserIntegrationTests
{
    private const string ChromeId = "dckkomckipcaglacbgfmbgmapfckpkja";
    private const string FirefoxId = "fluxer@fluxer-download-manager";

    [Fact]
    public void AllowedCaller_Chrome_ReadsOriginArgument()
    {
        Assert.Equal(ChromeId, Protocol.AllowedCaller([$"chrome-extension://{ChromeId}/"]));
        // Chrome on Windows also passes --parent-window=<hwnd> before or after the origin.
        Assert.Equal(ChromeId, Protocol.AllowedCaller(["--parent-window=0", $"chrome-extension://{ChromeId}/"]));
        Assert.Null(Protocol.AllowedCaller(["chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/"]));
    }

    [Fact]
    public void AllowedCaller_Firefox_ReadsAddonIdAfterManifestPath()
    {
        Assert.Equal(FirefoxId, Protocol.AllowedCaller([@"C:\Users\u\AppData\Local\Fluxer\com.fluxer.host.firefox.json", FirefoxId]));
        Assert.Null(Protocol.AllowedCaller([@"C:\x\com.fluxer.host.firefox.json", "evil@example.com"]));
        Assert.Null(Protocol.AllowedCaller([FirefoxId])); // the ID must come second, after the manifest path
        Assert.Null(Protocol.AllowedCaller([]));
    }

    [Fact]
    public void AllowedCaller_ChromeOriginWins_SoAFirefoxIdCannotBeSmuggledIn()
    {
        Assert.Null(Protocol.AllowedCaller(["chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/", FirefoxId]));
    }

    [Fact]
    public void HostManifest_UsesTheAllowListKeyEachBrowserReads()
    {
        using var chrome = JsonDocument.Parse(ShellIntegration.HostManifest(@"C:\F\host.exe", "allowed_origins", [$"chrome-extension://{ChromeId}/"]));
        using var firefox = JsonDocument.Parse(ShellIntegration.HostManifest(@"C:\F\host.exe", "allowed_extensions", Protocol.AllowedFirefoxIds));

        Assert.Equal(ShellIntegration.HostName, firefox.RootElement.GetProperty("name").GetString());
        Assert.Equal("stdio", firefox.RootElement.GetProperty("type").GetString());
        Assert.Equal(@"C:\F\host.exe", firefox.RootElement.GetProperty("path").GetString());
        Assert.Equal(FirefoxId, firefox.RootElement.GetProperty("allowed_extensions")[0].GetString());
        Assert.False(firefox.RootElement.TryGetProperty("allowed_origins", out _));
        Assert.Equal($"chrome-extension://{ChromeId}/", chrome.RootElement.GetProperty("allowed_origins")[0].GetString());
    }

    [Fact]
    public void PipePeer_MatchesNormalizedPathsAndRejectsImpostors()
    {
        Assert.True(PipePeer.Matches(@"C:\Users\u\AppData\Local\Fluxer\current\Fluxer.exe", @"c:\users\u\appdata\local\fluxer\current\fluxer.exe"));
        Assert.True(PipePeer.Matches(@"\\?\C:\Users\u\Fluxer\Fluxer.exe", @"C:/Users/u/Fluxer/Fluxer.exe"));
        Assert.False(PipePeer.Matches(@"C:\Temp\evil.exe", @"C:\Users\u\Fluxer\Fluxer.exe"));
        Assert.False(PipePeer.Matches(null, @"C:\Users\u\Fluxer\Fluxer.exe"));
        Assert.False(PipePeer.Matches(@"C:\Users\u\Fluxer\Fluxer.exe", ""));
    }

    [Fact]
    public void Cookies_ForUrl_MatchesDomainPathSecureAndExpiry()
    {
        var now = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var future = now.AddHours(1).ToUnixTimeSeconds();
        var past = now.AddHours(-1).ToUnixTimeSeconds();
        CookieEntry[] all =
        [
            new("root", "1", ".example.com", "/", true, true, future),
            new("sub", "2", "dl.example.com", "/files", true, true, null),
            new("hostonly", "3", "example.com", "/", false, false, null),
            new("other", "4", "cdn.other.org", "/", true, true, null),
            new("expired", "5", ".example.com", "/", false, false, past),
            new("wrongpath", "6", "dl.example.com", "/files2", false, false, null),
        ];

        var httpsMatch = Cookies.ForUrl(all, new Uri("https://dl.example.com/files/archive.zip"), now);
        // More specific path (/files) comes before (/); host-only example.com, other.org, expired and /files2 are excluded.
        Assert.Equal(["sub", "root"], httpsMatch.Select(c => c.Name).ToArray());

        // Plain http drops Secure cookies.
        var httpMatch = Cookies.ForUrl(all, new Uri("http://example.com/files/a.zip"), now);
        Assert.Equal(["hostonly"], httpMatch.Select(c => c.Name).ToArray());

        // Loopback allows Secure cookies (matching Chromium/Firefox behavior).
        var loop = Cookies.ForUrl([new("sid", "ok", "127.0.0.1", "/", true, true, null)], new Uri("http://127.0.0.1:8080/dl"), now);
        Assert.Equal(["sid"], loop.Select(c => c.Name).ToArray());
    }
}

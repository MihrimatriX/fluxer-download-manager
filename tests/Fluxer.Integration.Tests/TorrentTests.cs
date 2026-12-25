using System.Net;
using System.Net.Sockets;
using Fluxer.Core.Downloads;
using Fluxer.Core.Torrent;
using MonoTorrent;
using MonoTorrent.Client;
using Xunit;

namespace Fluxer.Integration.Tests;

/// A real transfer between two engines on this machine; no tracker, DHT or other peers.
public sealed class TorrentTests
{
    private const int FileSize = 256 * 1024;        // whole pieces, so no piece spans both files

    [Fact]
    public async Task Only_files_the_torrent_brought_in_are_marked_as_downloaded_and_only_once()
    {
        using var h = new Harness();
        var source = Path.Combine(h.Dir, "seed", "set");
        Directory.CreateDirectory(source);
        foreach (var name in new[] { "had.bin", "tool.exe" })
        {
            var data = new byte[FileSize];
            Random.Shared.NextBytes(data);
            await File.WriteAllBytesAsync(Path.Combine(source, name), data);
        }
        var torrent = (await new TorrentCreator(TorrentType.V1Only) { PieceLength = 64 * 1024 }.CreateAsync(new TorrentFileSource(source))).Encode();

        // The user already has one of the two files.
        var save = Path.Combine(h.Dir, "save");
        Directory.CreateDirectory(Path.Combine(save, "set"));
        string had = Path.Combine(save, "set", "had.bin"), tool = Path.Combine(save, "set", "tool.exe");
        File.Copy(Path.Combine(source, "had.bin"), had);

        var port = FreePort();
        using var seeder = new ClientEngine(new EngineSettingsBuilder
        {
            CacheDirectory = Path.Combine(h.Dir, "seed-cache"),
            AllowPortForwarding = false,
            AllowLocalPeerDiscovery = false,
            DhtEndPoint = null,
            ListenEndPoints = new() { ["ipv4"] = new IPEndPoint(IPAddress.Loopback, port) },
        }.ToSettings());
        var seed = await seeder.AddAsync(Torrent.Load(torrent), Path.Combine(h.Dir, "seed"));
        await seed.StartAsync();
        await UntilAsync(() => seed.State == TorrentState.Seeding);

        var settings = new AppSettings { Dht = false, PeerExchange = false, LocalPeerDiscovery = false, PortForwarding = false, ListenPort = FreePort() };
        await using var host = new TorrentEngineHost(Path.Combine(h.Dir, "cache"), settings);
        var record = new DownloadRecord { Kind = DownloadKind.Torrent, SaveDirectory = save, Torrent = new TorrentInfo { TorrentFile = torrent } };
        h.Db.Insert(record);
        var d = new TorrentDownload(record, host, h.Db, () => settings);

        await RunUntilSeedingAsync(d, new Uri($"ipv4://127.0.0.1:{port}"));
        Assert.Equal(File.ReadAllBytes(Path.Combine(source, "tool.exe")), File.ReadAllBytes(tool));
        Assert.Contains("ZoneId=3", File.ReadAllText(tool + ":Zone.Identifier"));
        Assert.False(File.Exists(had + ":Zone.Identifier"), "a file that was already there got marked");

        File.Delete(tool + ":Zone.Identifier");     // "Unblock" in the file's properties
        await RunUntilSeedingAsync(d, null);
        Assert.False(File.Exists(tool + ":Zone.Identifier"), "an unblocked file got marked again");

        await d.DetachAsync();
        await seeder.StopAllAsync();
    }

    private static async Task RunUntilSeedingAsync(TorrentDownload d, Uri? peer)
    {
        using var cts = new CancellationTokenSource();
        var run = d.RunAsync(cts.Token);
        if (peer is not null)
        {
            await UntilAsync(() => d.Manager is not null);
            await d.Manager!.AddPeerAsync(new PeerInfo(peer));
        }
        await UntilAsync(() => d.State == DownloadState.Seeding);
        await cts.CancelAsync();
        await run;
        Assert.Equal(DownloadState.Completed, d.State);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 300; i++)
        {
            if (condition()) return;
            await Task.Delay(100);
        }
        Assert.Fail("Timed out after 30 s");
    }

    private static int FreePort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }
}

using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32.SafeHandles;

namespace Fluxer.Ipc;

public static class Protocol
{
    public const int Version = 1;
    public const string HostName = "com.fluxer.host";
    public const int MaxRequestBytes = 4 * 1024 * 1024;
    public const int MaxReplyBytes = 1024 * 1024;     // Chrome's host → extension limit

    /// Unpacked dev build (fixed "key" in manifest). Store IDs get added at publish time.
    public static readonly string[] AllowedExtensionIds = ["dckkomckipcaglacbgfmbgmapfckpkja"];

    /// Firefox add-on ID (browser_specific_settings.gecko.id, set by extension/scripts/manifest.mjs).
    /// The same ID is kept on AMO, so unpacked and signed builds share it.
    public static readonly string[] AllowedFirefoxIds = ["fluxer@fluxer-download-manager"];

    /// Who started the native host. Chrome passes the caller origin (chrome-extension://<id>/) as an argument;
    /// Firefox passes the host manifest path and then the add-on ID. Null if neither names an allowed extension.
    public static string? AllowedCaller(IReadOnlyList<string> args)
    {
        const string chromeScheme = "chrome-extension://";
        var origin = args.FirstOrDefault(a => a.StartsWith(chromeScheme, StringComparison.Ordinal));
        if (origin is not null)
        {
            var id = origin[chromeScheme.Length..].TrimEnd('/');
            return AllowedExtensionIds.Contains(id) ? id : null;
        }
        return args.Count >= 2 && AllowedFirefoxIds.Contains(args[1]) ? args[1] : null;
    }

    public static bool IsHttpUrl(string? s) =>
        s is { Length: < 32 * 1024 } && Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);

    /// Optional side-by-side profile (FLUXER_INSTANCE=dev): own pipe, mutex and data folder, no registry changes.
    public static string Instance { get; } = Environment.GetEnvironmentVariable("FLUXER_INSTANCE") ?? "";

    /// Per-user name; the pipe itself is also created with CurrentUserOnly.
    public static string PipeName => "Fluxer.v1." + WindowsIdentity.GetCurrent().User!.Value + (Instance.Length > 0 ? "." + Instance : "");
}

public sealed record Envelope(int ProtocolVersion, string Id, string Type, JsonElement Payload)
{
    public static Envelope Create<T>(string id, string type, T payload) =>
        new(Protocol.Version, id, type, JsonSerializer.SerializeToElement(payload, (System.Text.Json.Serialization.Metadata.JsonTypeInfo<T>)IpcJson.Default.GetTypeInfo(typeof(T))!));

    public T? PayloadAs<T>() =>
        Payload.Deserialize((System.Text.Json.Serialization.Metadata.JsonTypeInfo<T>)IpcJson.Default.GetTypeInfo(typeof(T))!);

    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, IpcJson.Default.Envelope);

    public static Envelope? Parse(ReadOnlySpan<byte> json)
    {
        try { return JsonSerializer.Deserialize(json, IpcJson.Default.Envelope); }
        catch (JsonException) { return null; }
    }

    public static Envelope Error(string id, string code, string? message = null) =>
        Create(id, MessageTypes.Error, new ErrorReply(code, code == ErrorCodes.ProtocolMismatch ? Protocol.Version : null, message));
}

public static class MessageTypes
{
    public const string Ping = "ping", Pong = "pong";
    public const string DownloadAdd = "download.add", DownloadAddResult = "download.add.result";
    public const string StatusGet = "status.get", Status = "status";
    public const string PageSend = "page.send", PageResources = "page.resources";
    public const string DownloadBatch = "download.batch", Command = "command";
    public const string InstanceArgs = "instance.args";
    /// Cookie bridge (extension's long-lived port): the host opens it with bridge.hello, then the app asks
    /// cookies.get for a link the user pasted and the extension answers cookies.result.
    public const string BridgeHello = "bridge.hello", CookiesGet = "cookies.get", CookiesResult = "cookies.result";
    public const string Error = "error";
}

public static class ErrorCodes
{
    public const string ProtocolMismatch = "protocol-mismatch", InvalidMessage = "invalid-message",
        AppUnavailable = "app-unavailable", Internal = "internal";
}

public sealed record CookieDto(string Name, string Value, string Domain, string Path, bool Secure, bool HttpOnly, double? ExpirationDate);

public sealed record DownloadAdd(
    string Url, string? FinalUrl, string? FileName, string? Mime, long? TotalBytes, string Source, string? TabUrl,
    string? Referrer, string? UserAgent, CookieDto[]? Cookies, bool Incognito, string? TorrentPath = null, string? Queue = null);

public sealed record PageSend(string PageUrl, string? Title, string? Referrer, string? UserAgent, CookieDto[]? Cookies, bool Incognito);

public sealed record PageResource(string Url, string Kind, int? Width, int? Height);

public sealed record PageResources(string PageUrl, PageResource[] Resources, string? Referrer, string? UserAgent, CookieDto[]? Cookies, bool Incognito);

/// Several links at once (the popup's batch download); opens the add dialog with all of them.
public sealed record BatchItem(string Url, string? FileName);
public sealed record DownloadBatch(BatchItem[] Items, string PageUrl, string? Referrer, string? UserAgent, CookieDto[]? Cookies, bool Incognito);

/// Remote control from the popup. Id is required for the per-download actions.
public sealed record Command(string Action, long? Id);

public static class CommandActions
{
    public const string Pause = "pause", Resume = "resume", Remove = "remove", Open = "open", Folder = "folder",
        Details = "details", PauseAll = "pauseAll", ResumeAll = "resumeAll", Show = "show";
    public static readonly string[] PerDownload = [Pause, Resume, Remove, Open, Folder, Details];
    public static readonly string[] Global = [PauseAll, ResumeAll, Show];
}

public sealed record DownloadAddResult(string Status, string? Reason);
public sealed record StatusItem(string Name, double Progress, long BytesPerSecond);
/// One row of the popup's download list. State: downloading, queued, paused, completed, failed, seeding.
public sealed record StatusEntry(long Id, string Name, string State, string Kind, double Progress, long BytesPerSecond, long DoneBytes, long? TotalBytes);
public sealed record StatusReply(int Active, int Queued, long BytesPerSecond, StatusItem[] Top, StatusEntry[]? Items = null);
public sealed record ErrorReply(string Code, int? MinProtocolVersion, string? Message);
public sealed record Pong(string AppVersion);
public sealed record Empty;
public sealed record InstanceArgs(string[] Args);

/// First message on the extension's persistent port: which browser is on the other end.
public sealed record BridgeHello(string? UserAgent);
/// App → extension: the cookies the browser would send with this URL.
public sealed record CookiesGet(string Url);
/// Extension → app: no cookies when the user turned sharing off or the site has none.
public sealed record CookiesResult(string? UserAgent, CookieDto[]? Cookies);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Envelope))]
[JsonSerializable(typeof(DownloadAdd))]
[JsonSerializable(typeof(PageSend))]
[JsonSerializable(typeof(PageResources))]
[JsonSerializable(typeof(DownloadBatch))]
[JsonSerializable(typeof(Command))]
[JsonSerializable(typeof(DownloadAddResult))]
[JsonSerializable(typeof(StatusReply))]
[JsonSerializable(typeof(ErrorReply))]
[JsonSerializable(typeof(Pong))]
[JsonSerializable(typeof(Empty))]
[JsonSerializable(typeof(InstanceArgs))]
[JsonSerializable(typeof(BridgeHello))]
[JsonSerializable(typeof(CookiesGet))]
[JsonSerializable(typeof(CookiesResult))]
public sealed partial class IpcJson : JsonSerializerContext;

/// uint32 little-endian length + UTF-8 JSON — Chrome's native messaging framing, reused for the pipe.
public static class Framing
{
    public static async Task<byte[]?> ReadAsync(Stream s, int maxBytes, CancellationToken ct)
    {
        var header = new byte[4];
        if (!await ReadExactAsync(s, header, ct)) return null;
        var len = BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (len > maxBytes) throw new InvalidDataException($"message too large: {len}");
        var body = new byte[len];
        return await ReadExactAsync(s, body, ct) ? body : null;
    }

    public static async Task WriteAsync(Stream s, ReadOnlyMemory<byte> body, CancellationToken ct)
    {
        var header = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)body.Length);
        await s.WriteAsync(header, ct);
        await s.WriteAsync(body, ct);
        await s.FlushAsync(ct);
    }

    private static async Task<bool> ReadExactAsync(Stream s, byte[] buffer, CancellationToken ct)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await s.ReadAsync(buffer.AsMemory(read), ct);
            if (n == 0)
            {
                if (read == 0) return false; // clean close between messages
                throw new EndOfStreamException();
            }
            read += n;
        }
        return true;
    }
}

public static class PipeClient
{
    /// A connection that stays open (the cookie bridge). Throws TimeoutException if no app is listening,
    /// or UnauthorizedAccessException if another process owns the pipe.
    public static async Task<Stream> ConnectAsync(TimeSpan connectTimeout, CancellationToken ct, string? expectedServerExe = null)
    {
        var pipe = new NamedPipeClientStream(".", Protocol.PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(connectTimeout, ct);
            PipePeer.Verify(pipe, expectedServerExe);
            return pipe;
        }
        catch
        {
            await pipe.DisposeAsync();
            throw;
        }
    }

    /// One request/response round trip. Throws TimeoutException if no app is listening,
    /// or UnauthorizedAccessException if another process owns the pipe.
    public static async Task<byte[]?> SendAsync(byte[] request, TimeSpan connectTimeout, CancellationToken ct, string? expectedServerExe = null)
    {
        await using var pipe = new NamedPipeClientStream(".", Protocol.PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(connectTimeout, ct);
        PipePeer.Verify(pipe, expectedServerExe);
        await Framing.WriteAsync(pipe, request, ct);
        return await Framing.ReadAsync(pipe, Protocol.MaxRequestBytes, ct);
    }
}

/// Verifies the executable image of the process hosting the named pipe, so another process running
/// under the same user account cannot squat on the pipe name and intercept messages or cookies.
public static partial class PipePeer
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    public static void Verify(NamedPipeClientStream pipe, string? expectedExePath)
    {
        if (string.IsNullOrWhiteSpace(expectedExePath) || !OperatingSystem.IsWindows()) return;
        if (!Matches(ServerExePath(pipe), expectedExePath))
            throw new UnauthorizedAccessException("pipe server does not match expected executable");
    }

    public static bool Matches(string? actualPath, string? expectedPath)
    {
        if (string.IsNullOrWhiteSpace(actualPath) || string.IsNullOrWhiteSpace(expectedPath)) return false;
        return string.Equals(Normalize(actualPath), Normalize(expectedPath), StringComparison.OrdinalIgnoreCase);

        static string Normalize(string p)
        {
            p = p.Trim();
            if (p.StartsWith(@"\\?\", StringComparison.Ordinal)) p = p[4..];
            p = p.Replace('/', '\\').TrimEnd('\\');
            try { return OperatingSystem.IsWindows() ? Path.GetFullPath(p) : p; }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return p; }
        }
    }

    private static string? ServerExePath(NamedPipeClientStream pipe)
    {
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid) || pid == 0) return null;
        var proc = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (proc == 0) return null;
        try
        {
            var buf = new char[1024];
            var len = (uint)buf.Length;
            if (!QueryFullProcessImageNameW(proc, 0, buf, ref len)) return null;
            return new string(buf, 0, (int)len);
        }
        finally
        {
            CloseHandle(proc);
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageNameW(nint process, uint flags, [Out] char[] exeName, ref uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}

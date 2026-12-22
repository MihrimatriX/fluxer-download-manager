using System.Globalization;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace Fluxer.Core.Media;

public sealed record CookieEntry(string Name, string Value, string Domain, string Path, bool Secure, bool HttpOnly, double? Expires);

public static class Cookies
{
    /// "a=b; c=d" for the Cookie request header.
    public static string ToHeader(IEnumerable<CookieEntry> cookies) => string.Join("; ", cookies.Select(c => $"{c.Name}={c.Value}"));

    /// Cookies from a multi-host browser set that apply to `url` (domain, path, Secure and expiry).
    /// More specific paths come first (RFC 6265 §5.4).
    public static IReadOnlyList<CookieEntry> ForUrl(IEnumerable<CookieEntry> cookies, Uri url, DateTimeOffset? now = null)
    {
        var unixNow = (now ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        var host = url.Host;
        var path = string.IsNullOrEmpty(url.AbsolutePath) ? "/" : url.AbsolutePath;
        var isHttps = string.Equals(url.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) || url.IsLoopback;

        var matched = new List<CookieEntry>();
        foreach (var c in cookies)
        {
            if (c.Secure && !isHttps) continue;
            if (c.Expires is { } exp && exp > 0 && unixNow > exp) continue;
            if (!DomainMatches(c.Domain, host) || !PathMatches(c.Path, path)) continue;
            matched.Add(c);
        }
        matched.Sort((a, b) => (b.Path?.Length ?? 0).CompareTo(a.Path?.Length ?? 0));
        return matched;
    }

    private static bool DomainMatches(string? cookieDomain, string requestHost)
    {
        if (string.IsNullOrWhiteSpace(cookieDomain)) return true;
        var raw = cookieDomain.Trim();
        var sub = raw.StartsWith('.');
        var domain = sub ? raw[1..] : raw;
        if (string.Equals(requestHost, domain, StringComparison.OrdinalIgnoreCase)) return true;
        return sub && requestHost.Length > domain.Length
               && requestHost.EndsWith(domain, StringComparison.OrdinalIgnoreCase)
               && requestHost[requestHost.Length - domain.Length - 1] == '.';
    }

    private static bool PathMatches(string? cookiePath, string requestPath)
    {
        var p = string.IsNullOrEmpty(cookiePath) ? "/" : cookiePath;
        if (string.Equals(requestPath, p, StringComparison.Ordinal)) return true;
        if (!requestPath.StartsWith(p, StringComparison.Ordinal)) return false;
        return p.EndsWith('/') || requestPath[p.Length] == '/';
    }

    /// Writes a "cookies-*.txt" file whose ACL grants only the current user; caller deletes it.
    public static string WritePrivateFile(string directory, string content)
    {
        Directory.CreateDirectory(directory);
        var path = Path.GetFullPath(Path.Combine(directory, $"cookies-{Guid.NewGuid():N}.txt"));
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl, AccessControlType.Allow));
        using (var fs = new FileInfo(path).Create(FileMode.CreateNew, FileSystemRights.FullControl, FileShare.None, 4096, FileOptions.None, security))
        using (var w = new StreamWriter(fs))
            w.Write(content);
        return path;
    }

    /// Netscape cookies.txt, the format yt-dlp's --cookies expects.
    public static string ToNetscape(IEnumerable<CookieEntry> cookies)
    {
        var sb = new StringBuilder("# Netscape HTTP Cookie File\n");
        foreach (var c in cookies)
        {
            var domain = (c.HttpOnly ? "#HttpOnly_" : "") + c.Domain;
            var sub = c.Domain.StartsWith('.') ? "TRUE" : "FALSE";
            var expires = ((long)(c.Expires ?? 0)).ToString(CultureInfo.InvariantCulture);
            sb.Append(CultureInfo.InvariantCulture, $"{domain}\t{sub}\t{c.Path}\t{(c.Secure ? "TRUE" : "FALSE")}\t{expires}\t{c.Name}\t{c.Value}\n");
        }
        return sb.ToString();
    }
}

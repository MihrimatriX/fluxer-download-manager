using System.Text.Json.Serialization;
using Fluxer.Core.Platform.Windows;

namespace Fluxer.Core.Downloads;

/// Settings for one site, applied to every request that goes there: a login (HTTP Basic), how many connections
/// it tolerates, a User-Agent, Referer or cookies it wants, and a speed limit. The password and the cookies are
/// stored encrypted for the Windows user (DPAPI), so a settings export or a copied database is of no use on
/// another account.
public sealed class SiteRule
{
    /// "example.org" (also its subdomains) or "*.example.org".
    public string Host { get; set; } = "";
    public string? UserName { get; set; }
    public string? PasswordProtected { get; set; }      // base64 DPAPI blob
    public int MaxConnections { get; set; }             // 0 = the download's own number
    public string? UserAgent { get; set; }
    public string? Referrer { get; set; }
    public long SpeedLimit { get; set; }                // B/s, 0 = none
    /// "a=b; c=d", sent when the download has no browser cookies of its own (a pasted link, no extension).
    public string? CookiesProtected { get; set; }       // base64 DPAPI blob

    [JsonIgnore]
    public string? Password
    {
        get => Dpapi.UnprotectBase64(PasswordProtected);
        set => PasswordProtected = Dpapi.ProtectToBase64(value);
    }

    [JsonIgnore]
    public string? Cookies
    {
        get => Dpapi.UnprotectBase64(CookiesProtected);
        set => CookiesProtected = Dpapi.ProtectToBase64(NormalizeCookies(value));
    }

    /// What people paste: a "Cookie:" header line from the browser's developer tools, or the value alone.
    public static string? NormalizeCookies(string? text)
    {
        var s = text?.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (s is { Length: >= 7 } && s.StartsWith("cookie:", StringComparison.OrdinalIgnoreCase)) s = s[7..].Trim();
        return string.IsNullOrEmpty(s) ? null : s;
    }

    public bool Matches(string host) => Category.HostMatches(host, Host);

    /// "Basic dXNlcjpwYXNz" when a login is set.
    public string? Authorization() =>
        UserName is { Length: > 0 } u ? "Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{u}:{Password}")) : null;
}

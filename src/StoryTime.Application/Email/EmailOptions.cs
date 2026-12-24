using System.Net;
using System.Net.Sockets;

namespace StoryTime.Application.Email;

public class EmailOptions
{
    public const string SectionName = "Email";

    public string? SmtpHost { get; set; }
    public int SmtpPort { get; set; } = 587;
    public bool UseSsl { get; set; } = true;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string FromAddress { get; set; } = "noreply@storiesbycampfire.com";
    public string? FromName { get; set; }
    /// <summary>
    /// Browser origin used in email links (for example https://stories.example.com).
    /// Must be the public web URL, not an internal Docker hostname or LAN IP.
    /// </summary>
    public string? PublicWebUrl { get; set; }

    public bool IsSmtpConfigured => !string.IsNullOrWhiteSpace(SmtpHost);

    public string ResolvePublicWebUrl(string? siteDomain)
    {
        if (IsPublicOrigin(PublicWebUrl))
            return PublicWebUrl!.Trim().TrimEnd('/');

        var host = SiteBrand.NormalizeDomain(siteDomain);
        if (!string.IsNullOrWhiteSpace(host) && IsPublicOrigin($"https://{host}"))
            return $"https://{host}";

        if (!string.IsNullOrWhiteSpace(PublicWebUrl))
            return PublicWebUrl.Trim().TrimEnd('/');

        return "http://localhost:8080";
    }

    /// <summary>
    /// True when the origin can be opened from outside the host network.
    /// Loopback, RFC1918, and link-local addresses are treated as unpublished.
    /// </summary>
    public static bool IsPublicOrigin(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
            return false;
        if (uri.Scheme is not ("http" or "https"))
            return false;

        var host = uri.Host;
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase))
            return false;

        if (!IPAddress.TryParse(host, out var ip))
            return true;

        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip))
            return false;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            if (b[0] == 10) return false;
            if (b[0] == 172 && b[1] is >= 16 and <= 31) return false;
            if (b[0] == 192 && b[1] == 168) return false;
            if (b[0] == 169 && b[1] == 254) return false;
        }
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            var b = ip.GetAddressBytes();
            if ((b[0] & 0xfe) == 0xfc) return false;
            if (ip.IsIPv6LinkLocal) return false;
        }

        return true;
    }

    public string ResolveFromName(string? siteName, string? siteDomain) =>
        !string.IsNullOrWhiteSpace(FromName)
            ? FromName.Trim()
            : SiteBrand.ResolveName(siteName, siteDomain);
}

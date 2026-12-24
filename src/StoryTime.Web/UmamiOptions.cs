namespace StoryTime.Web;

/// <summary>
/// Self-hosted Umami analytics. When any required value is missing, no tag is rendered.
/// Env: Umami__ScriptUrl, Umami__WebsiteId, Umami__Domains.
/// </summary>
public sealed class UmamiOptions
{
    public const string SectionName = "Umami";

    /// <summary>e.g. https://umami.example.com/script.js</summary>
    public string? ScriptUrl { get; set; }

    /// <summary>Public website UUID from Umami.</summary>
    public string? WebsiteId { get; set; }

    /// <summary>Comma-separated hosts for data-domains.</summary>
    public string? Domains { get; set; }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ScriptUrl)
        && !string.IsNullOrWhiteSpace(WebsiteId)
        && !string.IsNullOrWhiteSpace(Domains);

    /// <summary>Origin of ScriptUrl when it parses as an absolute http(s) URI; otherwise null.</summary>
    public string? ScriptOrigin
    {
        get
        {
            if (!Uri.TryCreate(ScriptUrl?.Trim(), UriKind.Absolute, out var uri))
                return null;
            if (uri.Scheme is not ("http" or "https"))
                return null;
            return uri.GetLeftPart(UriPartial.Authority);
        }
    }

    public static bool IsAdminPath(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return false;
        return path.Equals("/admin", StringComparison.OrdinalIgnoreCase)
               || path.StartsWith("/admin/", StringComparison.OrdinalIgnoreCase);
    }
}

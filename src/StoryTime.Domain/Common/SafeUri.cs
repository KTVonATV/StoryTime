namespace StoryTime.Domain.Common;

/// <summary>
/// Validates URIs shown to clients or stored as remote references.
/// Allows http/https absolute URLs and relative/local storage paths; rejects dangerous schemes.
/// </summary>
public static class SafeUri
{
    private static readonly HashSet<string> AllowedSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        Uri.UriSchemeHttp,
        Uri.UriSchemeHttps
    };

    public static bool IsAllowed(string? uri, bool allowRelativeOrLocalPath = true)
    {
        if (string.IsNullOrWhiteSpace(uri))
            return true;

        var value = uri.Trim();
        if (value.Contains('\0'))
            return false;

        if (Uri.TryCreate(value, UriKind.Absolute, out var absolute))
        {
            if (AllowedSchemes.Contains(absolute.Scheme))
                return true;

            // Reject javascript:, data:, file:, etc. when absolute.
            return false;
        }

        if (!allowRelativeOrLocalPath)
            return false;

        // Relative paths / local storage keys already under app control (no scheme).
        if (value.Contains("://", StringComparison.Ordinal))
            return false;

        var lower = value.ToLowerInvariant();
        if (lower.StartsWith("javascript:") || lower.StartsWith("data:") || lower.StartsWith("file:") || lower.StartsWith("vbscript:"))
            return false;

        return true;
    }

    public static string? RequireAllowed(string? uri, bool allowRelativeOrLocalPath = true, string paramName = "uri")
    {
        if (string.IsNullOrWhiteSpace(uri))
            return null;
        if (!IsAllowed(uri, allowRelativeOrLocalPath))
            throw new ArgumentException("URL must be http(s) or a relative storage path.", paramName);
        return uri.Trim();
    }

    /// <summary>
    /// URLs safe to put in browser href/src for download or playback.
    /// Allows http(s) and app /api/ paths; omits file://, host paths, and other schemes.
    /// </summary>
    public static string? ForBrowserHref(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
            return null;

        var value = uri.Trim();
        if (value.Contains('\0'))
            return null;

        if (value.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)
            && !value.Contains("://", StringComparison.Ordinal))
            return value;

        if (Uri.TryCreate(value, UriKind.Absolute, out var absolute)
            && AllowedSchemes.Contains(absolute.Scheme))
            return value;

        return null;
    }
}

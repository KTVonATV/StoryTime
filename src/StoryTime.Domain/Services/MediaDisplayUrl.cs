namespace StoryTime.Domain.Services;

/// <summary>
/// Viewer img src must go through stored bytes (content endpoint or data URL),
/// never a raw http OriginalUrl that could be an attacker host.
/// </summary>
public static class MediaDisplayUrl
{
    public static string ContentPath(Guid archiveId, Guid mediaId) =>
        $"/api/archives/{archiveId:D}/media/{mediaId:D}/content";

    public static bool IsSafeImgSrc(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var value = url.Trim();
        if (value.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
            return true;
        if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || value.Contains("://", StringComparison.Ordinal))
            return false;
        if (!value.StartsWith("/api/archives/", StringComparison.OrdinalIgnoreCase))
            return false;
        return value.Contains("/media/", StringComparison.OrdinalIgnoreCase)
               && value.Contains("/content", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Browser &lt;img&gt; src for stored photos (#159). Only a data:image/ URL built
    /// server-side from the authenticated content fetch is usable: the browser cannot
    /// attach the API bearer token, and the public host does not route /api, so the
    /// relative <see cref="ContentPath"/> would 404 and paint a broken image.
    /// Returns null when the content could not be loaded, so callers render their
    /// existing no-image state instead.
    /// </summary>
    public static string? ForBrowserImgSrc(string? dataUrl)
    {
        if (string.IsNullOrWhiteSpace(dataUrl)) return null;
        var value = dataUrl.Trim();
        return value.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) ? value : null;
    }

    public static string? ForImgSrc(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (IsSafeImgSrc(candidate))
                return candidate;
        }
        return null;
    }
}

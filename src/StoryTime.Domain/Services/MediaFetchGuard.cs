namespace StoryTime.Domain.Services;

/// <summary>
/// Prevents viewer-level media content from fetching arbitrary OriginalUrl values
/// (SSRF) or sending provider secrets to attacker hosts.
/// </summary>
public static class MediaFetchGuard
{
    public static bool IsUnderConfiguredBase(string? configuredBase, string? candidate)
    {
        if (string.IsNullOrWhiteSpace(configuredBase) || string.IsNullOrWhiteSpace(candidate))
            return false;
        if (!Uri.TryCreate(configuredBase.TrimEnd('/') + "/", UriKind.Absolute, out var baseUri))
            return false;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var url))
            return false;
        if (url.Scheme is not ("http" or "https"))
            return false;
        if (!string.Equals(baseUri.Scheme, url.Scheme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(baseUri.Host, url.Host, StringComparison.OrdinalIgnoreCase)
            || baseUri.Port != url.Port)
            return false;
        var basePath = baseUri.AbsolutePath.TrimEnd('/');
        if (basePath.Length == 0) return true;
        return url.AbsolutePath.Equals(basePath, StringComparison.OrdinalIgnoreCase)
               || url.AbsolutePath.StartsWith(basePath + "/", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsSafeExternalId(string? externalId) =>
        !string.IsNullOrWhiteSpace(externalId)
        && externalId.IndexOfAny(['/', '\\', '?', '#', '&']) < 0;
}

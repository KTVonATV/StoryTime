using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.WebUtilities;

namespace StoryTime.Web.Services;

/// <summary>
/// Builds and validates same-origin relative return URLs for /login?ReturnUrl=…
/// </summary>
public static class ReturnUrlHelper
{
    public static string BuildLoginHref(NavigationManager nav) =>
        BuildLoginHref(nav.Uri, nav.BaseUri);

    public static string BuildLoginHref(string currentUri, string? baseUri = null)
    {
        if (Uri.TryCreate(currentUri, UriKind.Absolute, out var uri))
            return BuildLoginHrefForPath(uri.PathAndQuery + uri.Fragment);

        if (!string.IsNullOrWhiteSpace(baseUri)
            && Uri.TryCreate(baseUri, UriKind.Absolute, out var baseAbsolute)
            && Uri.TryCreate(baseAbsolute, currentUri, out var resolved))
        {
            return BuildLoginHrefForPath(resolved.PathAndQuery + resolved.Fragment);
        }

        return BuildLoginHrefForPath(currentUri);
    }

    public static string BuildLoginHrefForPath(string? relativePath)
    {
        var safe = NormalizeSafeRelativePath(relativePath);
        return safe is null
            ? "/login"
            : "/login?ReturnUrl=" + Uri.EscapeDataString(safe);
    }

    /// <summary>
    /// Extracts a safe relative return path from a /login URI.
    /// Accepts ReturnUrl in any casing, allows same-origin relative paths and
    /// same-origin absolute HTTP(S) URLs, and rejects external origins or unsafe schemes.
    /// </summary>
    public static string? ResolveSafeReturnUrl(string currentLoginUri)
    {
        if (!Uri.TryCreate(currentLoginUri, UriKind.Absolute, out var current))
            return null;

        var query = QueryHelpers.ParseQuery(current.Query);
        string? raw = null;
        foreach (var pair in query)
        {
            if (string.Equals(pair.Key, "ReturnUrl", StringComparison.OrdinalIgnoreCase))
            {
                var candidate = pair.Value.ToString().Trim();
                if (!string.IsNullOrWhiteSpace(candidate))
                {
                    raw = candidate;
                    break;
                }
            }
        }

        if (string.IsNullOrWhiteSpace(raw))
            return null;

        if (raw.StartsWith('/'))
            return NormalizeSafeRelativePath(raw);

        if (Uri.TryCreate(raw, UriKind.Absolute, out var target)
            && (string.Equals(target.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || string.Equals(target.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            && string.Equals(target.Scheme, current.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(target.Host, current.Host, StringComparison.OrdinalIgnoreCase)
            && target.Port == current.Port)
        {
            return NormalizeSafeRelativePath(target.PathAndQuery + target.Fragment);
        }

        return null;
    }

    public static string? NormalizeSafeRelativePath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var trimmed = value.Trim();
        if (!trimmed.StartsWith('/')
            || trimmed.StartsWith("//", StringComparison.Ordinal)
            || trimmed.StartsWith("/\\", StringComparison.Ordinal)
            || trimmed.Contains('\\')
            || trimmed.Contains("://", StringComparison.Ordinal))
        {
            return null;
        }

        foreach (var ch in trimmed)
        {
            if (char.IsControl(ch))
                return null;
        }

        var pathOnly = trimmed;
        var sep = pathOnly.IndexOfAny(['?', '#']);
        if (sep >= 0)
            pathOnly = pathOnly[..sep];

        var normalizedPath = pathOnly.Length > 1 ? pathOnly.TrimEnd('/') : pathOnly;
        if (string.Equals(normalizedPath, "/", StringComparison.Ordinal)
            || string.Equals(normalizedPath, "/stories", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, "/onboarding", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, "/login", StringComparison.OrdinalIgnoreCase)
            || string.Equals(normalizedPath, "/register", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return trimmed;
    }
}

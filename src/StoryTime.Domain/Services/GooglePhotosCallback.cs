namespace StoryTime.Domain.Services;

/// <summary>
/// Google Photos Picker return URLs and allow-listed picker/OAuth hosts.
/// Query must sit before the fragment so /settings#photos does not drop callback params.
/// </summary>
public static class GooglePhotosCallback
{
    private static readonly string[] PickerHosts =
    [
        "photospicker.googleapis.com",
        "photospicker.google.com",
        "photos.google.com",
        "photos.app.goo.gl"
    ];

    private static readonly string[] AuthHosts =
    [
        "accounts.google.com"
    ];

    public static string DefaultReturnPath => "/settings#photos";

    public static string AppendQueryBeforeFragment(string returnUrl, string query)
    {
        var path = string.IsNullOrWhiteSpace(returnUrl) || !returnUrl.StartsWith('/')
            ? DefaultReturnPath
            : returnUrl;
        var hashIndex = path.IndexOf('#');
        var before = hashIndex >= 0 ? path[..hashIndex] : path;
        var fragment = hashIndex >= 0 ? path[hashIndex..] : "";
        var joiner = before.Contains('?', StringComparison.Ordinal) ? "&" : "?";
        var qs = query.Trim().TrimStart('?', '&');
        if (string.IsNullOrWhiteSpace(qs))
            return before + fragment;
        return before + joiner + qs + fragment;
    }

    public static bool IsAllowedPickerUri(string? uri) =>
        IsHttpsHost(uri, PickerHosts);

    public static bool IsAllowedAuthorizationUri(string? uri) =>
        IsHttpsHost(uri, AuthHosts);

    /// <summary>
    /// Hosts that may receive a Google OAuth Bearer token on thumbnail download.
    /// Suffix must be a dot-boundary so evilgoogleusercontent.com is rejected.
    /// </summary>
    public static bool IsAllowedDownloadHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        return IsExactOrDotSuffix(host, "googleusercontent.com")
               || IsExactOrDotSuffix(host, "googleapis.com")
               || host.Equals("photos.google.com", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsExactOrDotSuffix(string host, string suffix)
    {
        if (host.Equals(suffix, StringComparison.OrdinalIgnoreCase))
            return true;
        return host.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsHttpsHost(string? uri, IReadOnlyCollection<string> hosts)
    {
        if (string.IsNullOrWhiteSpace(uri)) return false;
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed)) return false;
        if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;
        return hosts.Any(h => parsed.Host.Equals(h, StringComparison.OrdinalIgnoreCase)
                              || parsed.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));
    }
}

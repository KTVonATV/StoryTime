using Microsoft.AspNetCore.Http;

namespace StoryTime.Web.Services;

/// <summary>
/// Non-secret chrome hint so prerender can paint the signed-in shell
/// without reading sessionStorage. Not used for authentication.
/// </summary>
public static class ShellHint
{
    public const string CookieName = "storytime.shell";
    public const string CookieValue = "1";
    public const string PersistKey = "storytime.shell";

    public static bool HasAppChrome(HttpContext? http)
    {
        if (http?.Request.Cookies is null)
            return false;
        return http.Request.Cookies.TryGetValue(CookieName, out var value)
            && string.Equals(value, CookieValue, StringComparison.Ordinal);
    }
}

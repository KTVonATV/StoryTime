namespace StoryTime.Web;

public static class SecurityHeaders
{
    /// <summary>
    /// Must allow Google Fonts (loaded in App.razor) and blob/data audio for Aria TTS.
    /// When <paramref name="umamiScriptOrigin"/> is set (from Umami:ScriptUrl), that origin
    /// is added to script-src and connect-src so the tracker can load and beacon.
    /// </summary>
    public static string BuildContentSecurityPolicy(string? umamiScriptOrigin = null)
    {
        var scriptSrc = "script-src 'self' 'unsafe-inline' 'unsafe-eval'";
        var connectSrc = "connect-src 'self' ws: wss: http: https:";
        if (!string.IsNullOrWhiteSpace(umamiScriptOrigin))
        {
            scriptSrc += $" {umamiScriptOrigin}";
            // Explicit origin in addition to the broad https: allow-list.
            connectSrc += $" {umamiScriptOrigin}";
        }

        return
            "default-src 'self'; " +
            "img-src 'self' data: https:; " +
            "font-src 'self' data: https://fonts.gstatic.com; " +
            "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; " +
            scriptSrc + "; " +
            connectSrc + "; " +
            "media-src 'self' blob: data:; " +
            "frame-ancestors 'none'; " +
            "base-uri 'self'; " +
            "form-action 'self'";
    }

    /// <summary>Baseline CSP with no analytics origin (tests / unset Umami).</summary>
    public static string ContentSecurityPolicy => BuildContentSecurityPolicy(null);
}

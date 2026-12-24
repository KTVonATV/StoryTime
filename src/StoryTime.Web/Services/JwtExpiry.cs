using System.Text;
using System.Text.Json;

namespace StoryTime.Web.Services;

/// <summary>
/// Reads the JWT <c>exp</c> claim without validating the signature.
/// Used only to stop treating a stored token as a live session after it has expired.
/// </summary>
public static class JwtExpiry
{
    public static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);

    public static bool IsExpired(string? token, DateTimeOffset? utcNow = null)
    {
        var exp = ReadExpiry(token);
        if (exp is null)
            return false;
        var now = utcNow ?? DateTimeOffset.UtcNow;
        return exp.Value <= now + ClockSkew;
    }

    public static DateTimeOffset? ReadExpiry(string? token)
    {
        var unix = ReadUnixExpiry(token);
        return unix is null ? null : DateTimeOffset.FromUnixTimeSeconds(unix.Value);
    }

    static long? ReadUnixExpiry(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return null;
        var parts = token.Split('.');
        if (parts.Length < 2)
            return null;
        try
        {
            var json = Encoding.UTF8.GetString(Base64UrlDecode(parts[1]));
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("exp", out var expEl))
                return null;
            if (expEl.ValueKind == JsonValueKind.Number && expEl.TryGetInt64(out var seconds))
                return seconds;
            if (expEl.ValueKind == JsonValueKind.String
                && long.TryParse(expEl.GetString(), out seconds))
                return seconds;
            return null;
        }
        catch
        {
            return null;
        }
    }

    static byte[] Base64UrlDecode(string input)
    {
        var s = input.Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
        }
        return Convert.FromBase64String(s);
    }
}

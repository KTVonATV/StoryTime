using System.Text.Json;

namespace StoryTime.Application;

public static class SiteBrand
{
    public const string DefaultName = "StoryTime";
    public const string DefaultTagline = "An AI that spends decades getting to know you.";

    public static class SettingKeys
    {
        public const string Domain = "Site.Domain";
        public const string Name = "Site.Name";
        public const string Tagline = "Site.Tagline";
    }

    public static string? NormalizeDomain(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var raw = value.Trim();
        if (!raw.Contains("://", StringComparison.Ordinal))
            raw = "https://" + raw;

        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(uri.Host))
            return value.Trim().TrimEnd('/').ToLowerInvariant();

        var host = uri.IdnHost.Trim().ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal))
            host = host[4..];
        if (string.IsNullOrWhiteSpace(host))
            return null;
        if (!uri.IsDefaultPort)
            host = $"{host}:{uri.Port}";
        return host;
    }

    public static string ResolveName(string? configuredName, string? domain)
    {
        if (!string.IsNullOrWhiteSpace(configuredName))
            return configuredName.Trim();
        var host = NormalizeDomain(domain);
        return string.IsNullOrWhiteSpace(host) ? DefaultName : host;
    }

    public static string ResolveTagline(string? configuredTagline) =>
        string.IsNullOrWhiteSpace(configuredTagline) ? DefaultTagline : configuredTagline.Trim();

    public static IReadOnlyList<string> CorsOriginsForDomain(string? domain)
    {
        var host = NormalizeDomain(domain);
        if (string.IsNullOrWhiteSpace(host))
            return [];

        var origins = new List<string>
        {
            $"https://{host}",
            $"http://{host}"
        };
        if (host.Contains('.', StringComparison.Ordinal)
            && !host.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
        {
            origins.Add($"https://www.{host}");
            origins.Add($"http://www.{host}");
        }

        return origins;
    }

    public static string ReadSettingString(string? valueJson)
    {
        if (string.IsNullOrWhiteSpace(valueJson) || valueJson == "{}")
            return "";

        var v = valueJson.Trim();
        if (v.Length >= 2 && v[0] == '"' && v[^1] == '"')
        {
            try
            {
                return JsonSerializer.Deserialize<string>(v) ?? "";
            }
            catch (JsonException)
            {
                return v[1..^1];
            }
        }

        return v;
    }
}

public class SiteOptions
{
    public const string SectionName = "Site";
    public string? Domain { get; set; }
    public string? Name { get; set; }
    public string? Tagline { get; set; }
}

public sealed record SiteBrandSnapshot(string Name, string? Domain, string Tagline);

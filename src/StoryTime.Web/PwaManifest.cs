using StoryTime.Application;

namespace StoryTime.Web;

public static class PwaManifest
{
    public const string ThemeColor = "#1B6B63";
    public const string BackgroundColor = "#f3efe6";
    public const string Display = "standalone";
    public const string StartUrl = "/";
    public const string ContentType = "application/manifest+json";
    /// <summary>Practical home-screen label length; Chrome allows 32 but truncates earlier.</summary>
    public const int PreferredShortNameMaxLength = 12;
    public const int ChromeShortNameMaxLength = 32;
    public const string Icon192 = "/icons/icon-192.png";
    public const string Icon512 = "/icons/icon-512.png";
    public const string Icon512Maskable = "/icons/icon-512-maskable.png";
    public const string DefaultShortName = "Campfire";

    public static Dictionary<string, object?> Create(string? siteName, string? siteDomain, string? siteTagline)
    {
        var domain = SiteBrand.NormalizeDomain(siteDomain);
        var name = SiteBrand.ResolveName(siteName, domain);
        var tagline = SiteBrand.ResolveTagline(siteTagline);
        var shortName = ResolveShortName(name);

        return new Dictionary<string, object?>
        {
            ["id"] = StartUrl,
            ["lang"] = "en",
            ["name"] = name,
            ["short_name"] = shortName,
            ["description"] = tagline,
            ["start_url"] = StartUrl,
            ["scope"] = "/",
            ["display"] = Display,
            ["background_color"] = BackgroundColor,
            ["theme_color"] = ThemeColor,
            ["categories"] = new[] { "lifestyle", "social" },
            ["icons"] = new object[]
            {
                Icon(Icon192, "192x192", "any"),
                Icon(Icon512, "512x512", "any"),
                Icon(Icon512Maskable, "512x512", "maskable")
            }
        };
    }

    internal static string ResolveShortName(string name)
    {
        if (string.Equals(name, "Stories by Campfire", StringComparison.OrdinalIgnoreCase))
            return DefaultShortName;
        if (name.Length <= PreferredShortNameMaxLength)
            return name;

        var firstWord = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (!string.IsNullOrEmpty(firstWord)
            && firstWord.Length is >= 3 and <= PreferredShortNameMaxLength)
            return firstWord;

        return name.Length <= ChromeShortNameMaxLength
            ? name
            : name[..PreferredShortNameMaxLength];
    }

    private static Dictionary<string, string> Icon(string src, string sizes, string purpose) =>
        new()
        {
            ["src"] = src,
            ["sizes"] = sizes,
            ["type"] = "image/png",
            ["purpose"] = purpose
        };
}

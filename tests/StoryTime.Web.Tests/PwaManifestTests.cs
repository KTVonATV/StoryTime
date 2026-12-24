using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace StoryTime.Web.Tests;

public class PwaManifestTests : IClassFixture<StoryTimeWebFactory>
{
    private readonly StoryTimeWebFactory _factory;

    public PwaManifestTests(StoryTimeWebFactory factory) => _factory = factory;

    [Fact]
    public void Create_Meets_Chromium_Installability_Fields()
    {
        var manifest = PwaManifest.Create("Stories by Campfire", "storiesbycampfire.com", null);

        manifest["name"].Should().Be("Stories by Campfire");
        manifest["short_name"].Should().Be("Campfire");
        manifest["id"].Should().Be("/");
        manifest["lang"].Should().Be("en");
        manifest["description"].Should().Be(StoryTime.Application.SiteBrand.DefaultTagline);
        manifest["start_url"].Should().Be("/");
        manifest["scope"].Should().Be("/");
        manifest["display"].Should().Be("standalone");
        manifest["theme_color"].Should().Be("#1B6B63");
        manifest["background_color"].Should().Be("#f3efe6");
        ((string[])manifest["categories"]!).Should().Contain("lifestyle");

        var icons = (object[])manifest["icons"]!;
        icons.Should().HaveCount(3);
        icons.Select(IconPurpose).Should().BeEquivalentTo(["any", "any", "maskable"]);
        icons.Select(IconSizes).Should().BeEquivalentTo(["192x192", "512x512", "512x512"]);
        icons.Select(IconSrc).Should().Contain(PwaManifest.Icon512Maskable);
        icons.Select(IconSrc).Should().OnlyContain(src => src.StartsWith('/'));
    }

    [Fact]
    public void Create_Truncates_Short_Name_To_Chrome_Limit()
    {
        var longName = new string('A', 40);
        var manifest = PwaManifest.Create(longName, null, "tag");
        var shortName = (string)manifest["short_name"]!;
        shortName.Should().HaveLength(PwaManifest.PreferredShortNameMaxLength);
        shortName.Should().Be(longName[..PwaManifest.PreferredShortNameMaxLength]);
        manifest["name"].Should().Be(longName);
    }

    [Fact]
    public void Create_Uses_Domain_When_Name_Is_Empty()
    {
        var manifest = PwaManifest.Create("", "storiesbycampfire.com", "Hello");
        manifest["name"].Should().Be("storiesbycampfire.com");
        manifest["short_name"].Should().Be("storiesbycampfire.com");
        manifest["description"].Should().Be("Hello");
    }

    [Fact]
    public async Task Endpoint_Serves_Brand_Manifest_With_Correct_Content_Type()
    {
        var client = _factory.CreateClient();
        var response = await client.GetAsync("/manifest.webmanifest");
        response.EnsureSuccessStatusCode();
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/manifest+json");
        response.Headers.TryGetValues("X-Content-Type-Options", out var nosniff).Should().BeTrue();
        nosniff.Should().Contain("nosniff");

        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        var root = doc.RootElement;
        root.GetProperty("name").GetString().Should().Be("Stories by Campfire");
        root.GetProperty("short_name").GetString().Should().Be("Campfire");
        root.GetProperty("id").GetString().Should().Be("/");
        root.GetProperty("lang").GetString().Should().Be("en");
        root.GetProperty("start_url").GetString().Should().Be("/");
        root.GetProperty("scope").GetString().Should().Be("/");
        root.GetProperty("display").GetString().Should().Be("standalone");
        root.GetProperty("theme_color").GetString().Should().Be("#1B6B63");
        root.GetProperty("icons").GetArrayLength().Should().Be(3);

        var purposes = root.GetProperty("icons").EnumerateArray().Select(i => i.GetProperty("purpose").GetString()).ToList();
        purposes.Should().Contain("any");
        purposes.Should().Contain("maskable");
        var maskable = root.GetProperty("icons").EnumerateArray().First(i => i.GetProperty("purpose").GetString() == "maskable");
        maskable.GetProperty("src").GetString().Should().Be("/icons/icon-512-maskable.png");
    }

    [Fact]
    public async Task Endpoint_Uses_Configured_Site_Name()
    {
        var client = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Site:Name"] = "Campfire Stories That Run Very Long Indeed",
                    ["Site:Domain"] = "example.test"
                });
            });
        }).CreateClient();

        var json = await client.GetFromJsonAsync<JsonElement>("/manifest.webmanifest");
        json.GetProperty("name").GetString().Should().Be("Campfire Stories That Run Very Long Indeed");
        json.GetProperty("short_name").GetString().Should().Be("Campfire");
        json.GetProperty("short_name").GetString()!.Length.Should().BeLessThanOrEqualTo(PwaManifest.PreferredShortNameMaxLength);
    }

    [Fact]
    public async Task Endpoint_Falls_Back_To_Domain_When_Name_Blank()
    {
        var client = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Site:Name"] = "",
                    ["Site:Domain"] = "storiesbycampfire.com"
                });
            });
        }).CreateClient();

        var json = await client.GetFromJsonAsync<JsonElement>("/manifest.webmanifest");
        json.GetProperty("name").GetString().Should().Be("storiesbycampfire.com");
    }

    [Fact]
    public async Task Manifest_Icon_Hrefs_Are_Reachable()
    {
        var client = _factory.CreateClient();
        var json = await client.GetFromJsonAsync<JsonElement>("/manifest.webmanifest");
        foreach (var icon in json.GetProperty("icons").EnumerateArray())
        {
            var src = icon.GetProperty("src").GetString()!;
            var response = await client.GetAsync(src);
            response.IsSuccessStatusCode.Should().BeTrue($"manifest icon {src} must be served");
            (await response.Content.ReadAsByteArrayAsync()).Length.Should().BeGreaterThan(100);
        }
    }

    private static string IconPurpose(object icon) => ((Dictionary<string, string>)icon)["purpose"];
    private static string IconSizes(object icon) => ((Dictionary<string, string>)icon)["sizes"];
    private static string IconSrc(object icon) => ((Dictionary<string, string>)icon)["src"];
}

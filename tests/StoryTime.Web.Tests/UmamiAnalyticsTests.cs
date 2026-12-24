using FluentAssertions;
using Microsoft.Extensions.Configuration;

namespace StoryTime.Web.Tests;

public class UmamiOptionsTests
{
    [Fact]
    public void IsConfigured_Requires_All_Three_Values()
    {
        new UmamiOptions().IsConfigured.Should().BeFalse();
        new UmamiOptions { ScriptUrl = "https://umami.example.com/script.js" }.IsConfigured.Should().BeFalse();
        new UmamiOptions
        {
            ScriptUrl = "https://umami.example.com/script.js",
            WebsiteId = "11111111-2222-3333-4444-555555555555"
        }.IsConfigured.Should().BeFalse();
        new UmamiOptions
        {
            ScriptUrl = "https://umami.example.com/script.js",
            WebsiteId = "11111111-2222-3333-4444-555555555555",
            Domains = "stories.example.com"
        }.IsConfigured.Should().BeTrue();
    }

    [Fact]
    public void ScriptOrigin_Derived_From_ScriptUrl()
    {
        new UmamiOptions { ScriptUrl = "https://umami.example.com/script.js" }
            .ScriptOrigin.Should().Be("https://umami.example.com");
        new UmamiOptions { ScriptUrl = "/relative.js" }.ScriptOrigin.Should().BeNull();
        new UmamiOptions { ScriptUrl = null }.ScriptOrigin.Should().BeNull();
    }

    [Theory]
    [InlineData("/admin", true)]
    [InlineData("/Admin", true)]
    [InlineData("/ADMIN", true)]
    [InlineData("/admin/", true)]
    [InlineData("/Admin/", true)]
    [InlineData("/admin/users", true)]
    [InlineData("/ADMIN/users", true)]
    [InlineData("/", false)]
    [InlineData("/memories", false)]
    [InlineData("/administrator", false)]
    [InlineData("/Administrator", false)]
    [InlineData("/adminfoo", false)]
    [InlineData("/AdminFoo", false)]
    public void IsAdminPath_Matches_Admin_Routes_Only(string path, bool expected) =>
        UmamiOptions.IsAdminPath(path).Should().Be(expected);
}

public class UmamiCspTests
{
    [Fact]
    public void BuildContentSecurityPolicy_Without_Umami_Keeps_Baseline()
    {
        var csp = SecurityHeaders.BuildContentSecurityPolicy(null);
        csp.Should().Contain("script-src 'self' 'unsafe-inline' 'unsafe-eval'");
        csp.Should().NotContain("umami.example.com");
        csp.Should().Contain("connect-src 'self' ws: wss: http: https:");
    }

    [Fact]
    public void BuildContentSecurityPolicy_With_Origin_Allows_Umami_In_Script_And_Connect()
    {
        var origin = "https://umami.example.com";
        var csp = SecurityHeaders.BuildContentSecurityPolicy(origin);
        csp.Should().Contain($"script-src 'self' 'unsafe-inline' 'unsafe-eval' {origin}");
        csp.Should().Contain($"connect-src 'self' ws: wss: http: https: {origin}");
    }
}

public class UmamiAnalyticsHtmlTests : IClassFixture<StoryTimeWebFactory>
{
    private readonly StoryTimeWebFactory _factory;

    public UmamiAnalyticsHtmlTests(StoryTimeWebFactory factory) => _factory = factory;

    const string ScriptUrl = "https://umami.example.com/script.js";
    const string WebsiteId = "11111111-2222-3333-4444-555555555555";
    const string Domains = "stories.example.com";

    [Fact]
    public async Task Tag_Absent_When_Umami_Unset()
    {
        var html = await _factory.CreateClient().GetStringAsync("/");
        html.Should().NotContain("umami.example.com");
        html.Should().NotContain("data-website-id");
        html.Should().NotContain("data-domains=");
        html.Should().NotContain("data-before-send");
        // ImportMap may list the static helper; the tracking <script> tags must stay absent.
        html.Should().NotContain("src=\"/umami-before-send.js\"");
        html.Should().NotContain("data-before-send=\"storytimeUmamiBeforeSend\"");
    }

    [Fact]
    public async Task Tag_Present_With_Exact_Attributes_And_BeforeSend_Hook_When_Configured()
    {
        var client = ConfiguredClient();
        var html = await client.GetStringAsync("/");

        html.Should().Contain($"src=\"{ScriptUrl}\"");
        html.Should().Contain($"data-website-id=\"{WebsiteId}\"");
        html.Should().Contain($"data-domains=\"{Domains}\"");
        html.Should().Contain("defer");
        html.Should().Contain("data-before-send=\"storytimeUmamiBeforeSend\"");
        html.Should().Contain("src=\"/umami-before-send.js\"");
        // Must not stub window.umami (blocks umami.track / umami.identify).
        html.Should().NotContain("window.umami =");
        html.Should().NotContain("window.umami||");
        html.Should().NotContain("(window.umami");
    }

    [Fact]
    public async Task Tag_Not_Rendered_On_Admin_Route()
    {
        var client = ConfiguredClient();
        var html = await client.GetStringAsync("/admin");

        html.Should().NotContain($"src=\"{ScriptUrl}\"");
        html.Should().NotContain($"data-website-id=\"{WebsiteId}\"");
        html.Should().NotContain("data-domains=");
        html.Should().NotContain("data-before-send");
    }

    [Fact]
    public async Task Tag_Not_Rendered_On_Admin_Route_Case_Insensitive()
    {
        var client = ConfiguredClient();
        var html = await client.GetStringAsync("/Admin");

        html.Should().NotContain($"src=\"{ScriptUrl}\"");
        html.Should().NotContain($"data-website-id=\"{WebsiteId}\"");
        html.Should().NotContain("data-before-send");
    }

    [Fact]
    public async Task BeforeSend_Script_Is_Served_And_Excludes_Admin_Paths_Only()
    {
        var js = await _factory.CreateClient().GetStringAsync("/umami-before-send.js");
        js.Should().Contain("function storytimeUmamiBeforeSend");
        js.Should().Contain("storytimeUmamiIsAdminPath");
        js.Should().Contain("return false");
        js.Should().Contain("return payload");
        // Case-insensitive: lowercase then exact /admin or /admin/... — not /adminfoo or /administrator
        js.Should().Contain("toLowerCase()");
        js.Should().Contain("p === \"/admin\" || p.indexOf(\"/admin/\") === 0");
        // Full URLs go through new URL(...).pathname before the admin check
        js.Should().Contain("new URL(raw, location.origin).pathname");
        js.Should().NotContain("window.umami =");
        js.Should().NotContain("window.umami||");
    }

    [Fact]
    public async Task Csp_Includes_Umami_Origin_When_Configured()
    {
        var client = ConfiguredClient();
        var response = await client.GetAsync("/");
        var csp = string.Join(" ", response.Headers.GetValues("Content-Security-Policy"));
        csp.Should().Contain("https://umami.example.com");
        csp.Should().Contain("script-src");
        csp.Should().Contain("connect-src");
        // Helper is same-origin ('self') — already allowed by baseline script-src.
        csp.Should().Contain("script-src 'self'");
    }

    [Fact]
    public async Task Csp_Omits_Umami_Origin_When_Unset()
    {
        var response = await _factory.CreateClient().GetAsync("/");
        var csp = string.Join(" ", response.Headers.GetValues("Content-Security-Policy"));
        csp.Should().NotContain("umami.example.com");
    }

    HttpClient ConfiguredClient() =>
        _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Umami:ScriptUrl"] = ScriptUrl,
                    ["Umami:WebsiteId"] = WebsiteId,
                    ["Umami:Domains"] = Domains
                });
            });
        }).CreateClient();
}

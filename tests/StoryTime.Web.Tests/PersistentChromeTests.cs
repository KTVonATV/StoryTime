using FluentAssertions;
using Microsoft.AspNetCore.Http;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

public class ShellHintTests
{
    [Fact]
    public void Missing_Http_Context_Is_Not_App_Chrome()
    {
        ShellHint.HasAppChrome(null).Should().BeFalse();
        ShellHint.HasAppChrome(new DefaultHttpContext()).Should().BeFalse();
    }

    [Fact]
    public void Cookie_Marks_App_Chrome_Without_Being_Auth()
    {
        var http = new DefaultHttpContext();
        http.Request.Headers.Cookie = $"{ShellHint.CookieName}={ShellHint.CookieValue}";
        ShellHint.HasAppChrome(http).Should().BeTrue();
    }

    [Fact]
    public void Other_Cookie_Values_Are_Ignored()
    {
        var http = new DefaultHttpContext();
        http.Request.Headers.Cookie = $"{ShellHint.CookieName}=nope";
        ShellHint.HasAppChrome(http).Should().BeFalse();
    }
}

public class PersistentChromeTests : IClassFixture<StoryTimeWebFactory>
{
    private readonly HttpClient _client;

    public PersistentChromeTests(StoryTimeWebFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Document_Disables_Enhanced_Navigation()
    {
        var html = await (await _client.GetAsync("/")).Content.ReadAsStringAsync();
        html.Should().Contain("data-enhance-nav=\"false\"");
        html.Should().Contain("storytimeShellHint");

        var appRazor = await File.ReadAllTextAsync(Path.Combine(WebContentRoot.Find(), "Components", "App.razor"));
        appRazor.Should().Contain("@rendermode=\"InteractiveServer\"");
        appRazor.Should().NotContain("prerender: false");
        appRazor.Should().NotContain("NoPrerender");
    }

    [Fact]
    public async Task Logged_Out_Home_Prerenders_Marketing_Chrome()
    {
        var html = await (await _client.GetAsync("/")).Content.ReadAsStringAsync();
        html.Should().Contain("landing-chrome");
        html.Should().Contain("landing-hero");
        html.Should().Contain("Stories by Campfire");
        html.Should().NotContain("page-skeleton");
        html.Should().NotContain("class=\"rail\"");
    }

    [Fact]
    public async Task Login_Keeps_Auth_Layout()
    {
        var html = await (await _client.GetAsync("/login")).Content.ReadAsStringAsync();
        html.Should().Contain("auth-chrome");
        html.Should().Contain("Sign in");
        html.Should().NotContain("page-skeleton");
        html.Should().NotContain("class=\"rail\"");
    }

    [Fact]
    public async Task Deep_Link_Prerenders_App_Chrome_And_Pane_Skeleton()
    {
        var html = await (await _client.GetAsync("/memories")).Content.ReadAsStringAsync();
        html.Should().Contain("class=\"rail\"");
        html.Should().Contain("page-skeleton");
        html.Should().Contain("site-footer--app");
        html.Should().Contain("Stories by Campfire");
        html.Should().Contain("Privacy");
        html.Should().Contain("Terms");
        html.Should().NotContain("Sign in to continue with your life archive.");
        html.Should().NotContain("landing-hero");
        html.Should().NotContain("class=\"shell landing\"");
    }

    [Fact]
    public async Task Sidebar_Routes_Prerender_Chrome_Without_Blank_Body()
    {
        foreach (var path in new[] { "/interview", "/families", "/life-graph", "/library", "/settings" })
        {
            var html = await (await _client.GetAsync(path)).Content.ReadAsStringAsync();
            html.Should().Contain("class=\"rail\"", because: $"{path} should paint the signed-in rail");
            html.Should().Contain("page-skeleton", because: $"{path} should paint a pane skeleton before session hydrate");
            html.Should().Contain("site-footer--app");
            html.Should().NotContain("class=\"shell landing\"");
        }
    }

    [Fact]
    public async Task Home_With_Shell_Cookie_Prerenders_App_Chrome_Not_Marketing()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Add("Cookie", $"{ShellHint.CookieName}={ShellHint.CookieValue}");
        var html = await (await _client.SendAsync(request)).Content.ReadAsStringAsync();
        html.Should().Contain("class=\"rail\"");
        html.Should().Contain("page-skeleton");
        html.Should().NotContain("landing-hero");
        html.Should().NotContain("class=\"shell landing\"");
    }

    [Fact]
    public async Task Help_Uses_Marketing_Chrome_Without_Hero()
    {
        var html = await (await _client.GetAsync("/help")).Content.ReadAsStringAsync();
        html.Should().Contain("landing-chrome");
        html.Should().Contain("page-header");
        html.Should().Contain(">Help<");
        html.Should().NotContain("landing-hero");
        html.Should().Contain("legal-copy");
    }

    [Fact]
    public async Task Terms_Uses_Auth_Legal_Stage_With_Readable_Copy()
    {
        var html = await (await _client.GetAsync("/terms")).Content.ReadAsStringAsync();
        html.Should().Contain("auth-chrome");
        html.Should().Contain("legal-stage");
        html.Should().Contain("legal-copy");
        html.Should().Contain(">Terms<");
        html.Should().NotContain("landing-hero");
        html.Should().NotContain("class=\"shell landing\"");
    }
}

using System.Text.RegularExpressions;
using FluentAssertions;

namespace StoryTime.Web.Tests;

public class PwaHtmlTests : IClassFixture<StoryTimeWebFactory>
{
    private readonly HttpClient _client;

    public PwaHtmlTests(StoryTimeWebFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Document_Head_Has_Installability_Hints()
    {
        var response = await _client.GetAsync("/");
        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync();

        html.Should().Contain("rel=\"manifest\"");
        html.Should().Contain("href=\"manifest.webmanifest\"");
        html.Should().Contain("name=\"theme-color\" content=\"#1B6B63\"");
        html.Should().Contain("name=\"mobile-web-app-capable\" content=\"yes\"");
        html.Should().Contain("name=\"apple-mobile-web-app-capable\" content=\"yes\"");
        html.Should().Contain("rel=\"apple-touch-icon\" href=\"/apple-touch-icon.png\"");
        html.Should().Contain("href=\"/favicon.ico\"");
        html.Should().Contain("href=\"/favicon-32.png\"");
        html.Should().Contain("href=\"/icons/icon-192.png\"");
        html.Should().Contain("name=\"viewport\"");
        html.Should().Contain("viewport-fit=cover");
        html.Should().Contain("name=\"description\"");
        html.Should().Contain("navigator.serviceWorker.register('/sw.js?v=10')");
        html.Should().Contain("Blazor.start");
        html.Should().Contain("autostart=\"false\"");
        html.Should().Contain("configureSignalR");
        html.Should().Contain("location.protocol === \"https:\"");
        html.Should().Contain("transport: transport");
        html.Should().Contain("storytimeSpeechSpeak");
        html.Should().Contain("storytimeSpeechReady");
        html.Should().Contain("storytimeSpeechUnlock");
        html.Should().Contain("storytimeSpeechIsMicLive");
        html.Should().Contain("permissions.js");
        html.Should().Contain("id=\"storytime-playback\"");
        html.Should().Contain("class=\"storytime-playback\"");
        html.Should().NotContain("preload=\"auto\" hidden>");
    }

    [Fact]
    public async Task Document_Sends_Framing_And_Csp_Headers_Compatible_With_Service_Worker()
    {
        var response = await _client.GetAsync("/");
        response.Headers.GetValues("X-Frame-Options").Should().Contain("DENY");
        var csp = string.Join(" ", response.Headers.GetValues("Content-Security-Policy"));
        csp.Should().Contain("default-src 'self'");
        csp.Should().Contain("script-src 'self'");
        csp.Should().Contain("https://fonts.googleapis.com");
        csp.Should().Contain("https://fonts.gstatic.com");
        csp.Should().Contain("media-src 'self' blob: data:");
        csp.Should().NotContain("script-src 'none'");
        csp.Should().NotContain("worker-src 'none'");
    }
}

public class PwaServiceWorkerTests : IClassFixture<StoryTimeWebFactory>
{
    private readonly HttpClient _client;

    public PwaServiceWorkerTests(StoryTimeWebFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Service_Worker_Is_Served_And_Network_First_For_App_Shell()
    {
        var response = await _client.GetAsync("/sw.js");
        response.EnsureSuccessStatusCode();
        response.Content.Headers.ContentType!.MediaType.Should().BeOneOf("text/javascript", "application/javascript");
        var js = await response.Content.ReadAsStringAsync();

        js.Should().Contain("storytime-shell-v10");
        js.Should().Contain("self.skipWaiting()");
        js.Should().Contain("self.clients.claim()");
        js.Should().Contain("self.addEventListener(\"fetch\"");
        js.Should().Contain("notificationclick");
        js.Should().Contain("event.request.mode === \"navigate\"");
        js.Should().Contain("manifest.webmanifest");
        js.Should().Contain(".(css|js)");
        js.Should().Contain("/offline.html");
        js.Should().Contain("if (event.request.method !== \"GET\") return;");
        js.Should().Contain("caches.match(event.request).then((cached) => cached || fetch(event.request))");
    }

    [Fact]
    public async Task Service_Worker_Version_Matches_Registration_Query()
    {
        var appRazor = await File.ReadAllTextAsync(Path.Combine(WebContentRoot.Find(), "Components", "App.razor"));
        var sw = await File.ReadAllTextAsync(Path.Combine(WebContentRoot.Wwwroot, "sw.js"));
        var html = await (await _client.GetAsync("/")).Content.ReadAsStringAsync();

        var register = Regex.Match(appRazor, @"sw\.js\?v=(\d+)");
        register.Success.Should().BeTrue();
        var version = register.Groups[1].Value;
        sw.Should().Contain($"storytime-shell-v{version}");
        html.Should().Contain($"'/sw.js?v={version}'");
    }

    [Fact]
    public async Task Precache_Shell_Assets_Exist()
    {
        var sw = await File.ReadAllTextAsync(Path.Combine(WebContentRoot.Wwwroot, "sw.js"));
        var match = Regex.Match(sw, @"const SHELL = \[([^\]]+)\]");
        match.Success.Should().BeTrue();
        var assets = Regex.Matches(match.Groups[1].Value, "\"([^\"]+)\"")
            .Select(m => m.Groups[1].Value)
            .ToList();
        assets.Should().NotBeEmpty();

        foreach (var asset in assets)
        {
            File.Exists(Path.Combine(WebContentRoot.Wwwroot, asset.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)))
                .Should().BeTrue($"precache shell lists {asset}");
            var response = await _client.GetAsync(asset);
            response.IsSuccessStatusCode.Should().BeTrue($"precache shell {asset} must be HTTP 200");
        }
    }

    [Fact]
    public async Task Service_Worker_Registration_Url_With_Cache_Bust_Is_The_Same_Script()
    {
        var plain = await (await _client.GetAsync("/sw.js")).Content.ReadAsStringAsync();
        var busted = await _client.GetAsync("/sw.js?v=5");
        busted.EnsureSuccessStatusCode();
        (await busted.Content.ReadAsStringAsync()).Should().Be(plain);
    }

    [Fact]
    public async Task Stale_Cache_Keys_Are_Deleted_On_Activate()
    {
        var sw = await (await _client.GetAsync("/sw.js")).Content.ReadAsStringAsync();
        sw.Should().Contain("keys.filter((k) => k !== CACHE)");
        sw.Should().Contain("caches.delete(k)");
    }
}

public class ViewportSafeAreaCssTests
{
    [Fact]
    public void Mobile_chrome_pads_safe_area_top_and_sides_with_viewport_fit_cover()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));
        css.Should().Contain("env(safe-area-inset-top, 0px)");
        css.Should().Contain("env(safe-area-inset-left, 0px)");
        css.Should().Contain("env(safe-area-inset-right, 0px)");
        css.Should().Contain("env(safe-area-inset-bottom, 0px)");
        var app = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "App.razor"));
        app.Should().Contain("viewport-fit=cover");
    }
}

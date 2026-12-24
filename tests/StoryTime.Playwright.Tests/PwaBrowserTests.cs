using FluentAssertions;
using Microsoft.Playwright;
using PlaywrightFactory = Microsoft.Playwright.Playwright;

namespace StoryTime.BrowserTests;

/// <summary>
/// Browser-level PWA checks. Requires the Web host (same as other Playwright smokes).
/// Chromium treats localhost as a secure origin, so installability can be evaluated without HTTPS.
/// </summary>
public class PwaBrowserTests : IAsyncLifetime
{
    private static string BaseUrl =>
        Environment.GetEnvironmentVariable("STORYTIME_WEB_URL") ?? "http://127.0.0.1:8080";

    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;

    public async Task InitializeAsync()
    {
        _playwright = await PlaywrightFactory.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
    }

    public async Task DisposeAsync()
    {
        try
        {
            if (_browser is not null)
                await _browser.CloseAsync();
        }
        finally
        {
            _playwright?.Dispose();
        }
    }

    private async Task<IPage> OpenAsync()
    {
        var context = await _browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = BaseUrl,
            IgnoreHTTPSErrors = true,
            ServiceWorkers = ServiceWorkerPolicy.Allow,
            ViewportSize = new ViewportSize { Width = 390, Height = 844 },
            IsMobile = true,
            HasTouch = true
        });
        var page = await context.NewPageAsync();
        var response = await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 15_000 });
        response.Should().NotBeNull();
        response!.Ok.Should().BeTrue($"Web host at {BaseUrl} must be running for Playwright PWA tests");
        return page;
    }

    [Fact]
    public async Task Manifest_Link_And_Icons_Load_In_The_Browser()
    {
        var page = await OpenAsync();

        var manifestHref = await page.Locator("link[rel='manifest']").GetAttributeAsync("href");
        manifestHref.Should().Contain("manifest.webmanifest");

        var manifest = await page.EvaluateAsync<JsonManifest>("""
            async () => {
              const href = document.querySelector('link[rel="manifest"]').getAttribute('href');
              const res = await fetch(href);
              const body = await res.json();
              return {
                ok: res.ok,
                type: res.headers.get('content-type'),
                display: body.display,
                startUrl: body.start_url,
                icons: body.icons.map(i => ({ src: i.src, sizes: i.sizes, purpose: i.purpose }))
              };
            }
            """);

        manifest.Ok.Should().BeTrue();
        manifest.Type.Should().Contain("manifest+json");
        manifest.Display.Should().Be("standalone");
        manifest.StartUrl.Should().Be("/");
        manifest.Icons.Should().Contain(i => i.Sizes == "192x192");
        manifest.Icons.Should().Contain(i => i.Sizes == "512x512" && i.Purpose == "maskable");

        foreach (var icon in manifest.Icons)
        {
            var iconResponse = await page.EvaluateAsync<int>(
                "async src => (await fetch(src)).status",
                icon.Src);
            iconResponse.Should().Be(200, $"{icon.Src} should load");
        }
    }

    [Fact]
    public async Task Service_Worker_Registers_And_Controls_The_Page()
    {
        var page = await OpenAsync();
        await page.WaitForFunctionAsync(
            "() => navigator.serviceWorker.getRegistration().then(r => !!r)",
            null,
            new() { Timeout = 15_000 });

        var scope = await page.EvaluateAsync<string>("""
            async () => {
              const reg = await navigator.serviceWorker.ready;
              return reg.scope;
            }
            """);
        scope.Should().StartWith(BaseUrl.TrimEnd('/') + "/");

        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync(
            "() => navigator.serviceWorker.controller !== null",
            null,
            new() { Timeout = 15_000 });
    }

    [Fact]
    public async Task Chromium_Reports_No_Installability_Errors_On_Localhost()
    {
        var page = await OpenAsync();
        await page.EvaluateAsync("() => navigator.serviceWorker.register('/sw.js?v=5')");
        await page.WaitForFunctionAsync(
            "() => navigator.serviceWorker.ready.then(() => true)",
            null,
            new() { Timeout = 15_000 });
        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync(
            "() => navigator.serviceWorker.controller !== null",
            null,
            new() { Timeout = 15_000 });

        var cdp = await page.Context.NewCDPSessionAsync(page);
        await cdp.SendAsync("Page.enable");
        var result = await cdp.SendAsync("Page.getInstallabilityErrors");
        result.HasValue.Should().BeTrue();
        var json = result.Value.GetRawText();
        json.Should().NotContain("no-manifest");
        json.Should().NotContain("no-icon-available");
        json.Should().NotContain("no-matching-service-worker");
        json.Should().NotContain("manifest-missing-name-or-short-name");
        json.Should().NotContain("start-url-not-valid");
    }

    private sealed class JsonManifest
    {
        public bool Ok { get; set; }
        public string? Type { get; set; }
        public string? Display { get; set; }
        public string? StartUrl { get; set; }
        public List<ManifestIcon> Icons { get; set; } = [];
    }

    private sealed class ManifestIcon
    {
        public string Src { get; set; } = "";
        public string Sizes { get; set; } = "";
        public string Purpose { get; set; } = "";
    }
}

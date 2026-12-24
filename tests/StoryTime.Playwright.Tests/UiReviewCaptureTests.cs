using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Playwright;
using PlaywrightFactory = Microsoft.Playwright.Playwright;
using StoryTime.Application.DTOs;

namespace StoryTime.BrowserTests;

public class UiReviewCaptureTests
{
    private static string ApiUrl =>
        Environment.GetEnvironmentVariable("STORYTIME_API_URL") ?? "http://127.0.0.1:5080";

    private static string BaseUrl =>
        Environment.GetEnvironmentVariable("STORYTIME_WEB_URL") ?? "http://[::1]:8080";

    [Fact]
    public async Task Capture_Authenticated_Pages_For_Ux_Review()
    {
        var outDir = Path.GetFullPath(Path.Combine("..", "..", "..", "..", "..", "artifacts", "ui-review"));
        Directory.CreateDirectory(outDir);

        using var http = new HttpClient { BaseAddress = new Uri(ApiUrl) };
        var login = await http.PostAsJsonAsync("/api/auth/login",
            new AuthLoginRequest("jordan@storytime.local", DemoLogins.Demo));
        login.EnsureSuccessStatusCode();
        var jordan = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jordan.Token);
        var archives = await http.GetFromJsonAsync<List<ArchiveDto>>("/api/archives") ?? [];
        var personal = archives.First(a => a.Kind == "Personal");
        var families = await http.GetFromJsonAsync<List<FamilyDto>>("/api/families") ?? [];

        var authJson = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["Token"] = jordan.Token,
            ["Email"] = jordan.Email,
            ["DisplayName"] = jordan.DisplayName,
            ["ArchiveId"] = personal.Id.ToString("D"),
            ["ArchiveName"] = personal.Name,
            ["Roles"] = jordan.Roles ?? Array.Empty<string>()
        });

        using var playwright = await PlaywrightFactory.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
        var context = await browser.NewContextAsync(new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 },
            IgnoreHTTPSErrors = true,
            ServiceWorkers = ServiceWorkerPolicy.Block
        });
        var page = await context.NewPageAsync();

        async Task Shot(string file, string path)
        {
            await page.GotoAsync(BaseUrl + "/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.EvaluateAsync("json => sessionStorage.setItem('storytime.auth', json)", authJson);
            await page.GotoAsync(BaseUrl + path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.WaitForTimeoutAsync(1600);
            await page.ScreenshotAsync(new() { Path = Path.Combine(outDir, file), FullPage = true });
        }

        var pages = new (string File, string Path)[]
        {
            ("01-home.png", "/"),
            ("02-archive.png", "/archive"),
            ("03-interview.png", "/interview"),
            ("04-history.png", "/history"),
            ("05-people.png", "/people"),
            ("06-relationships.png", "/relationships"),
            ("07-places.png", "/places"),
            ("08-timeline.png", "/timeline"),
            ("09-memories.png", "/memories"),
            ("10-beliefs.png", "/beliefs"),
            ("11-goals.png", "/goals"),
            ("12-organizations.png", "/organizations"),
            ("13-narratives.png", "/narratives"),
            ("14-coverage.png", "/coverage"),
            ("15-search.png", "/search"),
            ("16-families.png", "/families"),
            ("17-media.png", "/media"),
            ("18-documents.png", "/documents"),
            ("19-export.png", "/export"),
            ("20-settings.png", "/settings"),
        };

        foreach (var (file, path) in pages)
            await Shot(file, path);

        if (families.Count > 0)
            await Shot("21-family-feed.png", $"/families/{families[0].Id}");

        // Admin
        var adminLogin = await http.PostAsJsonAsync("/api/auth/login",
            new AuthLoginRequest("admin@storytime.local", DemoLogins.Admin));
        var admin = (await adminLogin.Content.ReadFromJsonAsync<AuthResponse>())!;
        using var adminHttp = new HttpClient { BaseAddress = new Uri(ApiUrl) };
        adminHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", admin.Token);
        var adminArch = await adminHttp.GetFromJsonAsync<List<ArchiveDto>>("/api/archives") ?? [];
        var adminPersonal = adminArch.First(a => a.Kind == "Personal");
        var adminJson = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["Token"] = admin.Token,
            ["Email"] = admin.Email,
            ["DisplayName"] = admin.DisplayName,
            ["ArchiveId"] = adminPersonal.Id.ToString("D"),
            ["ArchiveName"] = adminPersonal.Name,
            ["Roles"] = admin.Roles ?? new[] { "Admin" }
        });
        await page.GotoAsync(BaseUrl + "/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("json => sessionStorage.setItem('storytime.auth', json)", adminJson);
        await page.GotoAsync(BaseUrl + "/admin", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForTimeoutAsync(1800);
        await page.ScreenshotAsync(new() { Path = Path.Combine(outDir, "22-admin.png"), FullPage = true });

        // Elena denied admin
        var elenaLogin = await http.PostAsJsonAsync("/api/auth/login",
            new AuthLoginRequest("elena@storytime.local", DemoLogins.Demo));
        var elena = (await elenaLogin.Content.ReadFromJsonAsync<AuthResponse>())!;
        using var eHttp = new HttpClient { BaseAddress = new Uri(ApiUrl) };
        eHttp.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", elena.Token);
        var eArch = await eHttp.GetFromJsonAsync<List<ArchiveDto>>("/api/archives") ?? [];
        var ePersonal = eArch.First(a => a.Kind == "Personal");
        var elenaJson = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["Token"] = elena.Token,
            ["Email"] = elena.Email,
            ["DisplayName"] = elena.DisplayName,
            ["ArchiveId"] = ePersonal.Id.ToString("D"),
            ["ArchiveName"] = ePersonal.Name,
            ["Roles"] = elena.Roles ?? Array.Empty<string>()
        });
        await page.GotoAsync(BaseUrl + "/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("json => sessionStorage.setItem('storytime.auth', json)", elenaJson);
        await page.GotoAsync(BaseUrl + "/families", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForTimeoutAsync(1600);
        await page.ScreenshotAsync(new() { Path = Path.Combine(outDir, "23-elena-families.png"), FullPage = true });
        await page.GotoAsync(BaseUrl + "/admin", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForTimeoutAsync(1200);
        await page.ScreenshotAsync(new() { Path = Path.Combine(outDir, "24-elena-admin-denied.png"), FullPage = true });

        Assert.True(Directory.EnumerateFiles(outDir, "*.png").Count() >= 20);
    }
}

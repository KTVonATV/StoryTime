using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Playwright;

namespace StoryTime.UiShot;

public static class Program
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static async Task Main(string[] args)
    {
        var baseUrl = args.ElementAtOrDefault(0) ?? "http://[::1]:8080";
        var outDir = args.ElementAtOrDefault(1) ?? "artifacts/ui-shots/before";
        var apiUrl = args.ElementAtOrDefault(2) ?? "http://[::1]:5080";
        Directory.CreateDirectory(outDir);

        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });

        async Task Shot(string path, string name, string? authJson = null)
        {
            Exception? last = null;
            for (var attempt = 1; attempt <= 4; attempt++)
            {
                try
                {
                    await using var context = await browser.NewContextAsync(new()
                    {
                        ViewportSize = new() { Width = 1440, Height = 900 },
                        IgnoreHTTPSErrors = true,
                        ServiceWorkers = ServiceWorkerPolicy.Block
                    });
                    var page = await context.NewPageAsync();
                    if (authJson is not null)
                    {
                        await page.GotoAsync(baseUrl + "/", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 60_000 });
                        await page.EvaluateAsync("json => sessionStorage.setItem('storytime.auth', json)", authJson);
                    }

                    await page.GotoAsync(baseUrl + path, new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 60_000 });
                    await page.WaitForTimeoutAsync(2500);
                    if (authJson is not null)
                    {
                        try
                        {
                            await page.WaitForFunctionAsync(
                                "() => !document.body.innerText.includes('Select an archive first')",
                                null,
                                new() { Timeout = 8000 });
                        }
                        catch
                        {
                            // Empty lists are fine; continue.
                        }
                    }

                    await page.ScreenshotAsync(new() { Path = Path.Combine(outDir, $"{name}.png"), FullPage = true });
                    if (authJson is not null)
                    {
                        var snippet = (await page.InnerTextAsync("main")).Replace("\n", " ").Trim();
                        if (snippet.Length > 160) snippet = snippet[..160];
                        Console.WriteLine($"saved {name} :: {snippet}");
                    }
                    else
                    {
                        Console.WriteLine($"saved {name}");
                    }
                    return;
                }
                catch (Exception ex)
                {
                    last = ex;
                    Console.WriteLine($"retry {name} ({attempt}): {ex.Message}");
                    await Task.Delay(3000 * attempt);
                }
            }
            throw last!;
        }

        await Shot("/", "home");
        await Shot("/login", "login");
        await Shot("/register", "register");

        using var http = new HttpClient { BaseAddress = new Uri(apiUrl) };
        var email = $"shot_{Guid.NewGuid():N}@example.com";
        var register = await http.PostAsJsonAsync("/api/auth/register", new
        {
            username = $"shot_{Guid.NewGuid():N}"[..12],
            firstName = "Shot",
            lastName = "User",
            email,
            phone = "5551234567",
            password = "Str0ng!Pass99"
        });
        var registerBody = await register.Content.ReadAsStringAsync();
        if (!register.IsSuccessStatusCode)
            throw new InvalidOperationException($"register failed: {register.StatusCode} {registerBody}");
        var auth = JsonSerializer.Deserialize<AuthDto>(registerBody, JsonOpts)
            ?? throw new InvalidOperationException("register returned empty body");

        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        var archiveResp = await http.PostAsJsonAsync("/api/archives", new
        {
            name = "Shot Archive",
            subjectDisplayName = "Casey"
        });
        var archiveBody = await archiveResp.Content.ReadAsStringAsync();
        if (!archiveResp.IsSuccessStatusCode)
            throw new InvalidOperationException($"archive failed: {archiveResp.StatusCode} {archiveBody}");
        var archive = JsonSerializer.Deserialize<ArchiveDto>(archiveBody, JsonOpts)
            ?? throw new InvalidOperationException("archive create failed");

        var persisted = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["Token"] = auth.Token,
            ["Email"] = auth.Email,
            ["DisplayName"] = auth.DisplayName,
            ["ArchiveId"] = archive.Id.ToString()
        });
        Console.WriteLine($"auth payload archive={archive.Id}");

        var appRoutes = new (string Path, string Name)[]
        {
            ("/archive", "archive"),
            ("/interview", "interview"),
            ("/history", "history"),
            ("/people", "people"),
            ("/timeline", "timeline"),
            ("/memories", "memories"),
            ("/beliefs", "beliefs"),
            ("/search", "search"),
            ("/narratives", "narratives"),
            ("/coverage", "coverage"),
            ("/media", "media"),
            ("/export", "export")
        };

        foreach (var (path, name) in appRoutes)
            await Shot(path, name, persisted);
    }

    private sealed record AuthDto(string Token, string Email, string DisplayName, Guid? DefaultArchiveId);
    private sealed record ArchiveDto(Guid Id, string Name, string? SubjectDisplayName, DateTimeOffset CreatedAt);
}

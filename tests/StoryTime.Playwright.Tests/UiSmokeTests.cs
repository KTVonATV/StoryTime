using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Playwright;
using PlaywrightFactory = Microsoft.Playwright.Playwright;
using StoryTime.Application.DTOs;

namespace StoryTime.BrowserTests;

public class UiSmokeTests : IAsyncLifetime
{
    private static string ApiUrl =>
        Environment.GetEnvironmentVariable("STORYTIME_API_URL") ?? "http://127.0.0.1:5080";

    private static string BaseUrl =>
        Environment.GetEnvironmentVariable("STORYTIME_WEB_URL") ?? "http://[::1]:8080";

    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;

    public async Task InitializeAsync()
    {
        _playwright = await PlaywrightFactory.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true
        });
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

    private async Task<IPage> NewPageAsync()
    {
        var context = await _browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = BaseUrl,
            IgnoreHTTPSErrors = true,
            ServiceWorkers = ServiceWorkerPolicy.Block
        });
        return await context.NewPageAsync();
    }

    private static async Task<(string AuthJson, Guid ArchiveId)> SeedAuthenticatedArchiveAsync()
    {
        using var http = new HttpClient { BaseAddress = new Uri(ApiUrl) };
        var email = $"pw_{Guid.NewGuid():N}@example.com";
        var register = await http.PostAsJsonAsync("/api/auth/register",
            new AuthRegisterRequest($"pw_{Guid.NewGuid():N}"[..12], "Playwright", "User", email, "5551234567", "Str0ng!Pass99"));
        register.EnsureSuccessStatusCode();
        var pending = (await register.Content.ReadFromJsonAsync<AuthResponse>())!;
        AuthResponse auth;
        if (pending.RequiresEmailConfirmation)
        {
            var confirm = await http.PostAsJsonAsync("/api/auth/confirm-email",
                new ConfirmEmailRequest(pending.Email, pending.EmailConfirmationToken!));
            confirm.EnsureSuccessStatusCode();
            auth = (await confirm.Content.ReadFromJsonAsync<AuthResponse>())!;
        }
        else
        {
            auth = pending;
        }
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);

        Guid archiveId;
        if (auth.DefaultArchiveId is Guid existingId)
        {
            archiveId = existingId;
            await http.PutAsJsonAsync($"/api/archives/{archiveId}/settings",
                new UpdateArchiveSettingsRequest("Playwright Life", "Casey"));
        }
        else
        {
            var archiveResponse = await http.PostAsJsonAsync("/api/archives",
                new CreateArchiveRequest("Playwright Life", "Casey"));
            archiveResponse.EnsureSuccessStatusCode();
            var created = (await archiveResponse.Content.ReadFromJsonAsync<ArchiveDto>())!;
            archiveId = created.Id;
        }

        await http.PostAsync($"/api/archives/{archiveId}/first-run/skip", null);

        var archive = new ArchiveDto(archiveId, "Playwright Life", "Casey", DateTimeOffset.UtcNow);

        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["Token"] = auth.Token,
            ["Email"] = auth.Email,
            ["DisplayName"] = auth.DisplayName,
            ["ArchiveId"] = archive.Id.ToString("D"),
            ["ArchiveName"] = archive.Name
        });
        return (json, archive.Id);
    }

    private static async Task InjectAuthAndGotoAsync(IPage page, string authJson, string path)
    {
        await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("json => sessionStorage.setItem('storytime.auth', json)", authJson);
        await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForTimeoutAsync(2500);
        try
        {
            await page.WaitForFunctionAsync(
                "() => document.body.innerText.includes('Sign out')",
                null,
                new() { Timeout = 15_000 });
        }
        catch (TimeoutException ex)
        {
            var body = await page.InnerTextAsync("body");
            throw new TimeoutException($"Auth did not hydrate on {page.Url}. Body:\n{body}", ex);
        }
    }

    [Fact]
    public async Task Home_Shows_StoryTime_Brand()
    {
        var page = await NewPageAsync();
        await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "StoryTime" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByText("An AI that spends decades getting to know you.")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Create account" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Register_Form_Is_Interactive()
    {
        var page = await NewPageAsync();
        await page.GotoAsync("/register", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Create account" })).ToBeVisibleAsync();
        await page.GetByLabel("Username").FillAsync($"ui_{Guid.NewGuid():N}"[..12]);
        await page.GetByLabel("First name").FillAsync("UI");
        await page.GetByLabel("Last name").FillAsync("User");
        await page.GetByLabel("Email").FillAsync($"ui_{Guid.NewGuid():N}@example.com");
        await page.GetByLabel("Phone").FillAsync("5551234567");
        await page.Locator("input[type=password]").FillAsync("Str0ng!Pass99");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Create account" })).ToBeEnabledAsync();
    }

    [Fact]
    public async Task Authenticated_Home_Interview_And_Goals()
    {
        var (authJson, _) = await SeedAuthenticatedArchiveAsync();
        var page = await NewPageAsync();
        await InjectAuthAndGotoAsync(page, authJson, "/");

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { NameRegex = new("^Welcome") })).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Record with Aria" }).First).ToBeVisibleAsync(new() { Timeout = 15_000 });
        await Assertions.Expect(page.Locator("aside.rail").GetByRole(AriaRole.Link, new() { Name = "Home", Exact = true })).ToBeVisibleAsync(new() { Timeout = 15_000 });

        await page.Locator("aside.rail nav").GetByRole(AriaRole.Link, new() { Name = "Record with Aria" }).ClickAsync();
        await page.WaitForURLAsync("**/interview**", new() { Timeout = 15_000 });
        await page.WaitForTimeoutAsync(2000);
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Record with Aria" })).ToBeVisibleAsync(new() { Timeout = 45_000 });

        await page.Locator("aside.rail nav").GetByRole(AriaRole.Link, new() { Name = "Life Graph" }).ClickAsync();
        await page.WaitForURLAsync("**/life-graph**", new() { Timeout = 15_000 });
        await page.GetByRole(AriaRole.Link, new() { Name = "Goals" }).ClickAsync();
        await page.WaitForURLAsync("**/goals**", new() { Timeout = 15_000 });
        await page.WaitForTimeoutAsync(2000);
        await Assertions.Expect(page.GetByText("Ambitions and intentions")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await page.Locator("form").GetByLabel("Title").FillAsync("Finish memoir draft");
        await page.Locator("form").GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Finish memoir draft")).ToBeVisibleAsync(new() { Timeout = 30_000 });
    }

    [Fact]
    public async Task Timeline_And_Search_Navigation()
    {
        var (authJson, _) = await SeedAuthenticatedArchiveAsync();
        var page = await NewPageAsync();
        await InjectAuthAndGotoAsync(page, authJson, "/timeline");

        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Timeline" })).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await page.GetByLabel("Title").FillAsync("First day of school");
        await page.GetByLabel("Year").FillAsync("1992");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add to timeline" }).ClickAsync();
        await Assertions.Expect(page.GetByText("First day of school")).ToBeVisibleAsync(new() { Timeout = 30_000 });

        await page.Locator(".page-trail").GetByRole(AriaRole.Link, new() { Name = "Life Graph" }).ClickAsync();
        await page.WaitForURLAsync("**/life-graph**", new() { Timeout = 15_000 });
        await page.GetByRole(AriaRole.Link, new() { Name = "Search" }).ClickAsync();
        await page.WaitForTimeoutAsync(1000);
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Search" })).ToBeVisibleAsync();
        await page.GetByLabel("Query").FillAsync("school");
        await page.GetByRole(AriaRole.Button, new() { Name = "Search" }).ClickAsync();
    }

    [Fact]
    public async Task Api_Health_Is_Reachable()
    {
        using var client = new HttpClient { BaseAddress = new Uri(ApiUrl) };
        var response = await client.GetAsync("/health");
        response.IsSuccessStatusCode.Should().BeTrue();
    }

    [Fact]
    public async Task History_Beliefs_Goals_And_Media_Flows()
    {
        var (authJson, archiveId) = await SeedAuthenticatedArchiveAsync();
        using var http = new HttpClient { BaseAddress = new Uri(ApiUrl) };
        var token = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(authJson)!["Token"].GetString()!;
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var created = await http.PostAsJsonAsync($"/api/archives/{archiveId}/conversations",
            new CreateConversationRequest("UI history seed"));
        created.EnsureSuccessStatusCode();
        var conversation = (await created.Content.ReadFromJsonAsync<ConversationDto>())!;
        await http.PostAsJsonAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/turns",
            new AddTurnRequest("user", "I believe kindness shapes a family. Nora taught me that."));
        await http.PostAsJsonAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/complete",
            new CompleteConversationRequest("Seed"));
        (await http.PostAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/process", null)).EnsureSuccessStatusCode();

        await http.PostAsJsonAsync($"/api/archives/{archiveId}/beliefs",
            new CreateBeliefRequest("Kindness", "Kindness comes first", 0.9, 2001));

        var page = await NewPageAsync();
        await InjectAuthAndGotoAsync(page, authJson, "/history");
        await Assertions.Expect(page.Locator("aside.rail").GetByRole(AriaRole.Link, new() { Name = "Playwright Life" })).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "History", Exact = true })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Promote" }).First).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await page.GetByRole(AriaRole.Button, new() { Name = "Promote" }).First.ClickAsync();
        await page.WaitForTimeoutAsync(1500);

        await page.Locator(".page-trail").GetByRole(AriaRole.Link, new() { Name = "Life Graph" }).ClickAsync();
        await page.WaitForURLAsync("**/life-graph**");
        await page.GetByRole(AriaRole.Link, new() { Name = "Beliefs" }).ClickAsync();
        await page.WaitForURLAsync("**/beliefs**");
        await Assertions.Expect(page.GetByText("Kindness", new() { Exact = true })).ToBeVisibleAsync(new() { Timeout = 30_000 });
        var beliefsMain = await page.Locator("main").InnerTextAsync();
        beliefsMain.Should().NotContain("v@b.Version");
        beliefsMain.Should().MatchRegex(@"v\d+");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Show history" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Evolve" }).First).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Evolve" }).First.ClickAsync();
        await page.GetByLabel("New statement").FillAsync("Kindness and honesty come first.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save evolution" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Kindness and honesty come first.")).ToBeVisibleAsync(new() { Timeout = 30_000 });

        await page.Locator(".page-trail").GetByRole(AriaRole.Link, new() { Name = "Life Graph" }).ClickAsync();
        await page.WaitForURLAsync("**/life-graph**");
        await page.GetByRole(AriaRole.Link, new() { Name = "Goals" }).ClickAsync();
        await page.WaitForURLAsync("**/goals**");
        await page.Locator("form").GetByLabel("Title").FillAsync("Ship StoryTime");
        await page.Locator("form").GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Ship StoryTime")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await page.GetByRole(AriaRole.Button, new() { Name = "Mark achieved" }).ClickAsync();
        await Assertions.Expect(page.Locator("main").GetByText("Achieved", new() { Exact = true })).ToBeVisibleAsync(new() { Timeout = 30_000 });

        await page.Locator("aside.rail nav").GetByRole(AriaRole.Link, new() { Name = "Library" }).ClickAsync();
        await page.WaitForURLAsync("**/library**");
        await page.GetByRole(AriaRole.Link, new() { Name = "Media" }).ClickAsync();
        await page.WaitForURLAsync("**/media**");
        await page.Locator("form").GetByLabel("Title").FillAsync("Imported still");
        await page.GetByLabel("URL").FillAsync("http://example.com/still.jpg");
        await page.GetByRole(AriaRole.Button, new() { Name = "Import" }).ClickAsync();
        await Assertions.Expect(page.GetByText("Imported still")).ToBeVisibleAsync(new() { Timeout = 30_000 });
    }
}

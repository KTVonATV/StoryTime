using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Playwright;
using PlaywrightFactory = Microsoft.Playwright.Playwright;
using StoryTime.Application.DTOs;

namespace StoryTime.BrowserTests;

/// <summary>
/// Live test-server E2E (defaults to the local Docker stack).
/// Override with STORYTIME_WEB_URL / STORYTIME_API_URL.
/// </summary>
public class TestServerE2ETests : IAsyncLifetime
{
    private static string ApiUrl =>
        Environment.GetEnvironmentVariable("STORYTIME_API_URL") ?? "http://localhost:5080";

    private static string WebUrl =>
        Environment.GetEnvironmentVariable("STORYTIME_WEB_URL") ?? "http://localhost:8080";

    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;

    public async Task InitializeAsync()
    {
        _playwright = await PlaywrightFactory.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync(new()
        {
            Headless = true,
            Args =
            [
                "--use-fake-ui-for-media-stream",
                "--use-fake-device-for-media-stream"
            ]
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

    [Fact]
    public async Task Landing_Shows_Brand_And_CTAs()
    {
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl + "/", new() { WaitUntil = WaitUntilState.NetworkIdle });
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Stories by Campfire" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Create account" })).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Sign in" }).First).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Login_Wrong_Password_Shows_Error()
    {
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl + "/login", new() { WaitUntil = WaitUntilState.NetworkIdle });
        await page.GetByLabel("Email").FillAsync("jordan@storytime.local");
        await page.GetByLabel("Password").FillAsync("definitely-wrong-password");
        await page.GetByRole(AriaRole.Button, new() { Name = "Continue" }).ClickAsync();
        await Assertions.Expect(page.Locator(".error")).ToBeVisibleAsync(new() { Timeout = 15_000 });
        var text = await page.Locator(".error").InnerTextAsync();
        text.Should().Match(t =>
            t.Contains("Invalid", StringComparison.OrdinalIgnoreCase)
            || t.Contains("Too many", StringComparison.OrdinalIgnoreCase)
            || t.Contains("credentials", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Interview_Start_Enters_Conversational_Loop_Without_Undefined_Crash()
    {
        var (authJson, _) = await SeedJordanAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl + "/login", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("json => sessionStorage.setItem('storytime.auth', json)", authJson);
        await page.GotoAsync(WebUrl + "/interview", new() { WaitUntil = WaitUntilState.DOMContentLoaded });

        var errors = new List<string>();
        page.Console += (_, msg) =>
        {
            if (msg.Type == "error")
                errors.Add(msg.Text);
        };
        page.PageError += (_, err) => errors.Add(err);

        await OpenInterviewAsync(page);
        await StartFreshInterviewAsync(page);

        // Conversational UX: Aria speaks then listens — no manual Speak/Record mid-chat.
        await Assertions.Expect(page.GetByText("Listening", new() { Exact = false }))
            .ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Pause" }))
            .ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Record voice" }))
            .ToHaveCountAsync(0);

        var dups = page.GetByText("[speech transcript]");
        var before = await dups.CountAsync();
        await page.WaitForTimeoutAsync(800);
        (await dups.CountAsync()).Should().Be(before,
            "interview transcribe must not auto-insert a duplicate user turn");

        var undefinedCrash = errors.Any(e =>
            e.Contains("undefined is not an object", StringComparison.OrdinalIgnoreCase)
            || e.Contains("Cannot read properties of undefined", StringComparison.OrdinalIgnoreCase));
        undefinedCrash.Should().BeFalse($"console/page errors: {string.Join(" | ", errors)}");
        errors.Should().NotContain(e =>
            e.Contains("Failed to start the transport 'WebSockets'", StringComparison.OrdinalIgnoreCase)
            || e.Contains("Unexpected response code: 200", StringComparison.OrdinalIgnoreCase),
            because: "HTTPS must skip proxy-broken WebSockets instead of probing them");
    }

    [Fact]
    public async Task Interview_Page_Records_Audio_And_Keeps_Mic_Session()
    {
        var (authJson, _) = await SeedJordanAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl + "/login", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("json => sessionStorage.setItem('storytime.auth', json)", authJson);
        await page.GotoAsync(WebUrl + "/interview", new() { WaitUntil = WaitUntilState.DOMContentLoaded });

        await OpenInterviewAsync(page);

        var result = await page.EvaluateAsync<SessionProbe>("""
            async () => {
              try {
                window.storytimeWarmupMic();
                window.storytimeSpeechUnlock();
                await window.storytimeAcquireMic();
                const afterAcquire = window.storytimeSpeech.isMicLive();
                await window.storytimeSpeech.speak('Hello from Aria', null, null, { lang: 'en-US' });
                const out = await window.storytimeSpeech.listen({
                  preferBrowser: false,
                  maxMs: 1200,
                  minMs: 0,
                  silenceMs: 80
                });
                const afterListen = window.storytimeSpeech.isMicLive();
                window.storytimeSpeech.idle();
                const afterIdle = window.storytimeSpeech.isMicLive();
                window.storytimeSpeech.stopAll();
                return {
                  ok: !!(afterAcquire && afterListen && afterIdle && out && out.mime && out.cancelled !== true),
                  error: null,
                  mime: out && out.mime,
                  liveAfterStop: window.storytimeSpeech.isMicLive()
                };
              } catch (e) {
                return {
                  ok: false,
                  error: String(e && e.message ? e.message : e),
                  mime: null,
                  liveAfterStop: false
                };
              }
            }
            """);

        result.Ok.Should().BeTrue($"hardware session failed: {result.Error}");
        result.Mime.Should().NotBeNullOrWhiteSpace();
        result.LiveAfterStop.Should().BeFalse();
    }

    [Fact]
    public async Task Interview_Start_Without_Microphone_Opens_Typed_Conversation()
    {
        var (authJson, _) = await SeedJordanAsync();
        await using var browser = await _playwright.Chromium.LaunchAsync(new() { Headless = true });
        var context = await browser.NewContextAsync(new()
        {
            BaseURL = WebUrl,
            IgnoreHTTPSErrors = true,
            ServiceWorkers = ServiceWorkerPolicy.Block
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(WebUrl + "/login", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("json => sessionStorage.setItem('storytime.auth', json)", authJson);
        await page.GotoAsync(WebUrl + "/interview", new() { WaitUntil = WaitUntilState.DOMContentLoaded });

        await OpenInterviewAsync(page);
        await StartFreshInterviewAsync(page);

        await Assertions.Expect(page.Locator(".bubble.assistant").First)
            .ToBeVisibleAsync(new() { Timeout = 25_000 });
        await Assertions.Expect(page.GetByLabel("Type a reply"))
            .ToBeVisibleAsync(new() { Timeout = 10_000 });
        await Assertions.Expect(page.Locator(".error")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "hear Aria" }))
            .ToBeVisibleAsync(new() { Timeout = 15_000 });
        await page.GetByRole(AriaRole.Button, new() { Name = "hear Aria" }).ClickAsync();

        await page.GetByLabel("Type a reply").FillAsync("I am Jordan Lee, and this is a typed reply.");
        var assistantBefore = await page.Locator(".bubble.assistant").CountAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Send" }).ClickAsync();
        // Visible submit: field clears while the turn is accepted.
        await Assertions.Expect(page.GetByLabel("Type a reply"))
            .ToHaveValueAsync("", new() { Timeout = 10_000 });
        await Assertions.Expect(page.Locator(".bubble.user").Last)
            .ToContainTextAsync("typed reply", new() { Timeout = 20_000 });
        // Advance: Aria's next turn appears (or thinking status while waiting).
        await Assertions.Expect(page.Locator(".bubble.assistant"))
            .ToHaveCountAsync(assistantBefore + 1, new() { Timeout = 25_000 });
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Done — process" }))
            .ToBeVisibleAsync();
    }

    [Fact]
    public async Task Interview_Can_Leave_Without_Processing()
    {
        var (authJson, _) = await SeedJordanAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl + "/login", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("json => sessionStorage.setItem('storytime.auth', json)", authJson);
        await page.GotoAsync(WebUrl + "/interview", new() { WaitUntil = WaitUntilState.DOMContentLoaded });

        await OpenInterviewAsync(page);
        await StartFreshInterviewAsync(page);

        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Save for later" }))
            .ToBeVisibleAsync(new() { Timeout = 25_000 });
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Done — process" }))
            .ToHaveCountAsync(0);
        await page.GetByRole(AriaRole.Button, new() { Name = "Save for later" }).ClickAsync();

        await OpenInterviewAsync(page);
        await Assertions.Expect(page.Locator(".bubble.assistant"))
            .ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Interview_Expired_Token_Asks_To_Sign_In()
    {
        var expiredJwt = ExpiredJwt();
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl + "/login", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync(
            @"t => sessionStorage.setItem('storytime.auth', JSON.stringify({ Token: t, Email: 'jordan@storytime.local', DisplayName: 'Jordan' }))",
            expiredJwt);
        await page.GotoAsync(WebUrl + "/interview", new() { WaitUntil = WaitUntilState.DOMContentLoaded });

        await Assertions.Expect(page.GetByText("Sign in to continue"))
            .ToBeVisibleAsync(new() { Timeout = 20_000 });
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Talk with Aria" }))
            .ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Start with Aria" }))
            .ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Resume" }))
            .ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Interview_Start_On_Direct_Http_Falls_Back_To_Typing()
    {
        // Must be plain http on a non-localhost address, where browsers block the microphone.
        var httpWeb = Environment.GetEnvironmentVariable("STORYTIME_HTTP_WEB_URL") ?? WebUrl;
        var (authJson, _) = await SeedJordanAsync();
        await using var browser = await _playwright.Chromium.LaunchAsync(new() { Headless = true });
        var context = await browser.NewContextAsync(new()
        {
            BaseURL = httpWeb,
            ServiceWorkers = ServiceWorkerPolicy.Block
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(httpWeb + "/login", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("json => sessionStorage.setItem('storytime.auth', json)", authJson);
        await page.GotoAsync(httpWeb + "/interview", new() { WaitUntil = WaitUntilState.DOMContentLoaded });

        await OpenInterviewAsync(page);
        await StartFreshInterviewAsync(page);
        await Assertions.Expect(page.Locator(".bubble.assistant").First)
            .ToBeVisibleAsync(new() { Timeout = 25_000 });
        await Assertions.Expect(page.GetByLabel("Type a reply"))
            .ToBeVisibleAsync(new() { Timeout = 10_000 });
        var error = await page.Locator(".error").InnerTextAsync();
        error.Should().Match(t =>
            t.Contains("secure", StringComparison.OrdinalIgnoreCase)
            || t.Contains("microphone", StringComparison.OrdinalIgnoreCase)
            || t.Contains("https", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Interview_Start_Without_Microphone_Works_In_WebKit()
    {
        IBrowser browser;
        try
        {
            browser = await _playwright.Webkit.LaunchAsync(new() { Headless = true });
        }
        catch (PlaywrightException ex) when (ex.Message.Contains("Executable doesn't exist", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Playwright webkit is not installed. Run: pwsh bin/Debug/net10.0/playwright.ps1 install webkit",
                ex);
        }

        await using (browser)
        {
            var context = await browser.NewContextAsync(new()
            {
                BaseURL = WebUrl,
                IgnoreHTTPSErrors = true,
                ServiceWorkers = ServiceWorkerPolicy.Block
            });
            var page = await context.NewPageAsync();
            var (authJson, _) = await SeedJordanAsync();
            await page.GotoAsync(WebUrl + "/login", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.EvaluateAsync("json => sessionStorage.setItem('storytime.auth', json)", authJson);
            await page.GotoAsync(WebUrl + "/interview", new() { WaitUntil = WaitUntilState.DOMContentLoaded });

            await OpenInterviewAsync(page);
            await StartFreshInterviewAsync(page);
            await Assertions.Expect(page.Locator(".bubble.assistant").First)
                .ToBeVisibleAsync(new() { Timeout = 25_000 });
            await Assertions.Expect(page.GetByLabel("Type a reply"))
                .ToBeVisibleAsync(new() { Timeout = 10_000 });
        }
    }

    [Fact]
    public async Task Speech_Js_On_Test_Server_Includes_Conversational_Apis()
    {
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl + "/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var js = await page.EvaluateAsync<string>("""
            async () => {
              const el = document.querySelector('script[src*="speech"]');
              const url = (el && el.src) ? el.src : '/speech.js';
              return await (await fetch(url, { cache: 'no-store' })).text();
            }
            """);
        js.Should().Contain("async listen");
        js.Should().Contain("stopAll");
        js.Should().Contain("ensureMic");
        js.Should().Contain("ensureSession");
        js.Should().Contain("storytimeSpeechIdle");
        js.Should().Contain("storytimeSpeechSpeak");
        js.Should().Contain("storytimeBindSpeechAliases");
        js.Should().Contain("storytimeSpeechUnlock");
        js.Should().Contain("/bff/transcribe");
        js.Should().Contain("audio.load()");
        js.Should().Contain("OnSpeechStatus");
        js.Should().Contain("thinking time");
        js.Should().Contain("ECHO_SETTLE_MS");
        js.Should().Contain("keepWaiting");
        js.Should().Contain("pagehide");
        js.Should().Contain("storytimeSpeechIsMicLive");
        js.Should().Contain("addEventListener(\"ended\"");
        js.Should().Contain("requireExistingMic");
        js.Should().Contain("unauthorized: true");
        js.Should().Contain("mute.connect(ctx.destination)");
        js.Should().Contain("resumePlaybackIfInterrupted");
        js.Should().Contain("classList.add(\"storytime-playback\")");
        js.Should().Contain("Promise.resolve(api.ensureMic())");
        js.Should().Contain("Promise.resolve(ensureMic())");
        js.Should().Contain("api.warmup()");
        js.Should().Contain("startRecorder");
        js.Should().Contain("new SpeechSynthesisUtterance(\" \")");
        js.Should().Contain("waitCanPlay");
        js.Should().Contain("addEventListener(\"canplay\"");
        js.Should().Contain("stopRecorder");
        js.Should().Contain("hardwareUnlocked");
        js.Should().Contain("setTimeout(queueSpeak, 60)");
        js.Should().Contain("now - lastLevelAt < 200");
        js.Should().Contain("ensureAudioCtxRunning");
        js.Should().Contain("latencyHint: \"interactive\"");
        js.Should().Contain("isAppleBrowser() ? 450");
        js.Should().Contain("if (!blob.size)");
        js.Should().Contain("VAD_ECHO_TAIL_MS_APPLE");
        js.Should().Contain("pastEcho");
        js.Should().Contain("not a valid MPEG-4 file");
        js.Should().Contain("!isAppleBrowser() && typeof rec.requestData");
        js.Should().Contain("addEventListener(\"loadeddata\"");
        js.Should().Contain("setTimeout(done, 2500)");
        js.Should().Contain("permanently silences");
        js.Should().Contain("resolve(\"timeout\"), 2500");
    }

    [Fact]
    public async Task Interview_Bff_Transcribe_Returns_Whisper_Text()
    {
        var (authJson, archiveId) = await SeedJordanAsync();
        using var auth = JsonDocument.Parse(authJson);
        var token = auth.RootElement.GetProperty("Token").GetString();
        token.Should().NotBeNullOrWhiteSpace();

        using var http = new HttpClient { BaseAddress = new Uri(WebUrl.TrimEnd('/') + "/") };
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(archiveId.ToString("D")), "archiveId");
        await using var stream = File.OpenRead(JfkWavPath());
        var file = new StreamContent(stream);
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(file, "file", "jfk.wav");
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await http.PostAsync("bff/transcribe", form);
        ((int)response.StatusCode).Should().Be(200, await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var transcript = body.GetProperty("transcript").GetString();
        transcript.Should().NotBeNullOrWhiteSpace();
        transcript.Should().Match(t => t!.Contains("country", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Authenticated_Core_Pages_Load()
    {
        var (authJson, _) = await SeedJordanAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl + "/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("json => sessionStorage.setItem('storytime.auth', json)", authJson);

        foreach (var path in new[] { "/", "/memories", "/families", "/life-graph", "/library", "/settings", "/people", "/search", "/coverage", "/history", "/beliefs" })
        {
            await page.GotoAsync(WebUrl + path, new() { WaitUntil = WaitUntilState.NetworkIdle });
            await Assertions.Expect(page.Locator("main")).ToBeVisibleAsync(new() { Timeout = 20_000 });
            page.Url.Should().NotContain("/login", because: $"{path} should stay authenticated");
        }
    }

    [Fact]
    public async Task Life_Graph_Shows_Hub_Not_SignIn_When_Authenticated()
    {
        var (authJson, _) = await SeedJordanAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl + "/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("json => sessionStorage.setItem('storytime.auth', json)", authJson);
        await page.GotoAsync(WebUrl + "/life-graph", new() { WaitUntil = WaitUntilState.NetworkIdle });
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "People & connections" }))
            .ToBeVisibleAsync(new() { Timeout = 20_000 });
        await Assertions.Expect(page.GetByText("Sign in to open your Life Graph.")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Beliefs_Show_Numeric_Version_Not_Razor_Token()
    {
        var (authJson, _) = await SeedJordanAsync();
        var page = await NewPageAsync();
        await page.GotoAsync(WebUrl + "/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("json => sessionStorage.setItem('storytime.auth', json)", authJson);
        await page.GotoAsync(WebUrl + "/beliefs", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Beliefs", Exact = true }))
            .ToBeVisibleAsync(new() { Timeout = 20_000 });
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Show history" }).First)
            .ToBeVisibleAsync(new() { Timeout = 20_000 });
        var main = await page.Locator("main").InnerTextAsync();
        main.Should().NotContain("v@b.Version");
        main.Should().NotContain("Show historyEvolve");
        main.Should().MatchRegex(@"v\d+");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Evolve" }).First)
            .ToBeVisibleAsync();
    }

    [Fact]
    public async Task Family_Reinvite_Active_Member_Is_Rejected_On_Test_Api()
    {
        using var http = new HttpClient { BaseAddress = new Uri(ApiUrl) };
        var login = await http.PostAsJsonAsync("/api/auth/login",
            new AuthLoginRequest("jordan@storytime.local", DemoLogins.Demo));
        login.EnsureSuccessStatusCode();
        var auth = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);

        var families = await http.GetFromJsonAsync<List<FamilyDto>>("/api/families");
        families.Should().NotBeNull();
        var lee = families!.FirstOrDefault(f => f.Name.Contains("Lee", StringComparison.OrdinalIgnoreCase));
        lee.Should().NotBeNull("demo Lee Family should exist on test");

        var again = await http.PostAsJsonAsync($"/api/families/{lee!.Id}/invites",
            new FamilyInviteRequest("elena@storytime.local", "Contributor"));
        ((int)again.StatusCode).Should().Be(400);
    }

    private static ILocator InterviewStartActions(IPage page) =>
        page.GetByRole(AriaRole.Button, new() { Name = "Talk with Aria" })
            .Or(page.GetByText("Would you like to continue your last session"))
            .Or(page.GetByText("Would you like to tell a story"));

    private static async Task OpenInterviewAsync(IPage page)
    {
        await Assertions.Expect(InterviewStartActions(page))
            .ToBeVisibleAsync(new() { Timeout = 20_000 });
    }

    private static async Task StartFreshInterviewAsync(IPage page)
    {
        await OpenInterviewAsync(page);
        var talk = page.GetByRole(AriaRole.Button, new() { Name = "Talk with Aria" });
        if (await talk.CountAsync() > 0)
            await talk.First.ClickAsync();

        await CompleteAriaOpeningAsync(page);
    }

    private static async Task CompleteAriaOpeningAsync(IPage page)
    {
        for (var i = 0; i < 10; i++)
        {
            var typeBox = page.GetByLabel("Type a reply");
            var preferType = page.GetByRole(AriaRole.Button, new() { Name = "Prefer to type instead?" });
            var sessionAsk = page.GetByText("continue your last session");
            var modeAsk = page.GetByText("Would you like to tell a story");
            var inStory = page.GetByText("Tell me the story in your own words");
            var listening = page.GetByText("Listening", new() { Exact = false });

            if (await inStory.CountAsync() > 0)
                return;
            if (await sessionAsk.CountAsync() == 0 && await modeAsk.CountAsync() == 0
                && await page.Locator(".bubble.assistant").CountAsync() > 0
                && await page.GetByRole(AriaRole.Button, new() { Name = "Talk with Aria" }).CountAsync() == 0)
                return;

            if (await typeBox.CountAsync() == 0 && await preferType.CountAsync() > 0
                && (await sessionAsk.CountAsync() > 0 || await modeAsk.CountAsync() > 0))
            {
                await preferType.ClickAsync();
                await page.WaitForTimeoutAsync(400);
                continue;
            }

            if (await typeBox.CountAsync() > 0 && await sessionAsk.CountAsync() > 0)
            {
                await typeBox.FillAsync("start a new one");
                await page.GetByRole(AriaRole.Button, new() { Name = "Send" }).ClickAsync();
                await page.WaitForTimeoutAsync(800);
                continue;
            }

            if (await typeBox.CountAsync() > 0 && await modeAsk.CountAsync() > 0)
            {
                await typeBox.FillAsync("interview me");
                await page.GetByRole(AriaRole.Button, new() { Name = "Send" }).ClickAsync();
                await page.WaitForTimeoutAsync(800);
                continue;
            }

            if (await listening.CountAsync() > 0 && await typeBox.CountAsync() == 0)
                return;

            await page.WaitForTimeoutAsync(500);
        }
    }

    private async Task<IPage> NewPageAsync()
    {
        var context = await _browser.NewContextAsync(new()
        {
            BaseURL = WebUrl,
            IgnoreHTTPSErrors = true,
            ServiceWorkers = ServiceWorkerPolicy.Block,
            Permissions = ["microphone", "notifications"]
        });
        return await context.NewPageAsync();
    }

    private static async Task<(string AuthJson, Guid ArchiveId)> SeedJordanAsync()
    {
        using var http = new HttpClient { BaseAddress = new Uri(ApiUrl) };
        var response = await http.PostAsJsonAsync("/api/auth/login",
            new AuthLoginRequest("jordan@storytime.local", DemoLogins.Demo));
        response.EnsureSuccessStatusCode();
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        auth.DefaultArchiveId.Should().NotBeNull();
        var payload = new
        {
            Token = auth.Token,
            Email = auth.Email,
            DisplayName = auth.DisplayName,
            ArchiveId = auth.DefaultArchiveId!.Value.ToString("D"),
            ArchiveKind = "Personal",
            Roles = auth.Roles,
            RequiresTwoFactorSetup = false
        };
        return (JsonSerializer.Serialize(payload), auth.DefaultArchiveId.Value);
    }

    private static string ExpiredJwt()
    {
        static string B64Url(string json)
        {
            var raw = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json));
            return raw.TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        return $"{B64Url("""{"alg":"none"}""")}.{B64Url("""{"exp":1}""")}.sig";
    }

    private static string JfkWavPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "fixtures", "audio", "jfk.wav"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "fixtures", "audio", "jfk.wav")),
            Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "tests", "fixtures", "audio", "jfk.wav"))
        };
        return candidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("Missing tests/fixtures/audio/jfk.wav");
    }

    private sealed class SessionProbe
    {
        public bool Ok { get; set; }
        public string? Error { get; set; }
        public string? Mime { get; set; }
        public bool LiveAfterStop { get; set; }
    }
}

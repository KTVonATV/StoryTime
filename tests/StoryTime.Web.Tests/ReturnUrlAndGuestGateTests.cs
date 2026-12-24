using System.Net;
using System.Net.Http.Json;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Components.Shared;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

/// <summary>
/// For #75: preserve ReturnUrl across guest invite links and all protected-route guest gates,
/// accept ReturnUrl/returnUrl casing on Login, reject external origins, and render all guest gates
/// through the single ArchiveGate component.
/// </summary>
public class ReturnUrlAndGuestGateTests : BunitContext
{
    static readonly Guid ArchiveId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    static readonly Guid InviteId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
    static readonly Guid FamilyId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    sealed class StubAuthHandler : HttpMessageHandler
    {
        public bool FirstRunNeeded { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/auth/features")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new AuthFeaturesDto(GoogleEnabled: false, RequireTwoFactor: false))
                });
            }

            if (path == "/api/auth/login")
            {
                var dto = new AuthResponse(
                    Token: "jwt-token",
                    Email: "member@example.com",
                    DisplayName: "Member",
                    DefaultArchiveId: ArchiveId,
                    RequiresTwoFactor: false,
                    RequiresTwoFactorSetup: false);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(dto)
                });
            }

            if (path == $"/api/archives/{ArchiveId}/first-run")
            {
                var status = new FirstRunStatusDto(
                    Needed: FirstRunNeeded,
                    Completed: !FirstRunNeeded,
                    Populated: !FirstRunNeeded,
                    SubjectName: "Member",
                    BirthYear: null,
                    SuggestedTopics: Array.Empty<FirstRunTopicDto>(),
                    ChosenTopics: Array.Empty<string>(),
                    InterviewPath: "/interview?start=true");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(status)
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    readonly StubAuthHandler _handler = new();

    public ReturnUrlAndGuestGateTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddDataProtection();
        Services.AddScoped<ProtectedSessionStorage>();
        Services.AddScoped<ProtectedLocalStorage>();
        Services.AddScoped<AuthState>();
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        Services.AddScoped(sp => new ApiClient(
            new HttpClient(_handler) { BaseAddress = new Uri("http://localhost/") },
            sp.GetRequiredService<AuthState>()));
        Services.AddScoped<SiteBrandState>();
    }

    [Theory]
    [InlineData("https://stories.test/login?ReturnUrl=%2Finvite%2Faaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee", "/invite/aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee")]
    [InlineData("https://stories.test/login?returnUrl=%2Finvite%2Faaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee", "/invite/aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee")]
    [InlineData("https://stories.test/login?returnurl=%2Fmemories%3Fq%3Dsummer%26tag%3Dfamily", "/memories?q=summer&tag=family")]
    [InlineData("https://stories.test/login?ReturnUrl=%2Fsettings%23archives", "/settings#archives")]
    [InlineData("https://stories.test/login?returnUrl=https%3A%2F%2Fstories.test%2Finvite%2F1234%3Ffrom%3Dmail", "/invite/1234?from=mail")]
    public void ResolveSafeReturnUrl_accepts_same_origin_paths_in_any_query_key_casing(string loginUri, string expected)
    {
        ReturnUrlHelper.ResolveSafeReturnUrl(loginUri).Should().Be(expected);
    }

    [Theory]
    [InlineData("https://stories.test/login")]
    [InlineData("https://stories.test/login?ReturnUrl=")]
    [InlineData("https://stories.test/login?ReturnUrl=https%3A%2F%2Fevil.example%2Finvite%2F1234")]
    [InlineData("https://stories.test/login?returnUrl=https%3A%2F%2Fevil.example%2Fmemories")]
    [InlineData("https://stories.test/login?ReturnUrl=http%3A%2F%2Fstories.test%2Fmemories")]
    [InlineData("https://stories.test/login?ReturnUrl=https%3A%2F%2Fstories.test%3A8443%2Fmemories")]
    [InlineData("https://stories.test/login?ReturnUrl=%2F%2Fevil.example%2Fphish")]
    [InlineData("https://stories.test/login?ReturnUrl=%2F%5Cevil.example%2Fphish")]
    [InlineData("https://stories.test/login?ReturnUrl=javascript%3Aalert(1)")]
    [InlineData("https://stories.test/login?ReturnUrl=data%3Atext%2Fhtml%2C%3Cscript%3E")]
    [InlineData("https://stories.test/login?ReturnUrl=%2F")]
    [InlineData("https://stories.test/login?ReturnUrl=%2Flogin")]
    [InlineData("https://stories.test/login?ReturnUrl=%2Fregister")]
    [InlineData("https://stories.test/login?ReturnUrl=%2Fonboarding")]
    [InlineData("https://stories.test/login?ReturnUrl=%2Fstories")]
    public void ResolveSafeReturnUrl_rejects_external_origins_unsafe_schemes_and_loop_paths(string loginUri)
    {
        ReturnUrlHelper.ResolveSafeReturnUrl(loginUri).Should().BeNull();
    }

    [Theory]
    [InlineData("https://stories.test/memories?q=camp&era=1980s", "/login?ReturnUrl=%2Fmemories%3Fq%3Dcamp%26era%3D1980s")]
    [InlineData("https://stories.test/people", "/login?ReturnUrl=%2Fpeople")]
    [InlineData("https://stories.test/memoir", "/login?ReturnUrl=%2Fmemoir")]
    [InlineData("https://stories.test/search?q=dad", "/login?ReturnUrl=%2Fsearch%3Fq%3Ddad")]
    [InlineData("https://stories.test/library", "/login?ReturnUrl=%2Flibrary")]
    [InlineData("https://stories.test/life-graph", "/login?ReturnUrl=%2Flife-graph")]
    [InlineData("https://stories.test/history?tab=proposed", "/login?ReturnUrl=%2Fhistory%3Ftab%3Dproposed")]
    [InlineData("https://stories.test/", "/login")]
    [InlineData("https://stories.test/login", "/login")]
    public void BuildLoginHref_emits_relative_return_url_preserving_path_and_query(string currentUri, string expectedHref)
    {
        ReturnUrlHelper.BuildLoginHref(currentUri, "https://stories.test/").Should().Be(expectedHref);
    }

    [Fact]
    public void FamilyInvite_guest_gate_uses_relative_return_url_and_shared_gate_actions()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"http://localhost/invite/{InviteId:D}");

        var cut = Render<FamilyInvite>(p => p.Add(x => x.MembershipId, InviteId));

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain(ArchiveGate.DefaultSignInPrompt);
            cut.Find("a.btn:not(.secondary)").GetAttribute("href")
                .Should().Be($"/login?ReturnUrl=%2Finvite%2F{InviteId:D}");
            cut.Find("a.btn.secondary").GetAttribute("href")
                .Should().Be("/register");
        });
    }

    [Theory]
    [InlineData("/memories?q=campfire")]
    [InlineData("/people?filter=family")]
    [InlineData("/memoir")]
    [InlineData("/search?q=grandma")]
    [InlineData("/life-graph")]
    [InlineData("/history?view=all")]
    public void ArchiveAware_guest_gate_renders_shared_gate_with_route_and_query(string route)
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"http://localhost{route}");

        var cut = Render<ArchiveAware>();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain(ArchiveGate.DefaultSignInPrompt);
            cut.Find("a.btn:not(.secondary)").GetAttribute("href")
                .Should().Be("/login?ReturnUrl=" + Uri.EscapeDataString(route));
            cut.Find("a.btn.secondary").GetAttribute("href")
                .Should().Be("/register");
        });
    }

    [Fact]
    public void Library_Settings_Families_and_FamilyFeed_guest_gates_all_render_ArchiveGate()
    {
        var nav = Services.GetRequiredService<NavigationManager>();

        nav.NavigateTo("http://localhost/library?section=photos");
        AssertSharedGuestGate(Render<Library>(), "/library?section=photos");

        nav.NavigateTo("http://localhost/settings#archives");
        AssertSharedGuestGate(Render<Settings>(), "/settings#archives");

        nav.NavigateTo("http://localhost/families");
        AssertSharedGuestGate(Render<Families>(), "/families");

        nav.NavigateTo($"http://localhost/families/{FamilyId:D}");
        AssertSharedGuestGate(Render<FamilyFeed>(p => p.Add(x => x.FamilyId, FamilyId)), $"/families/{FamilyId:D}");
    }

    [Fact]
    public async Task Login_returns_to_invite_even_when_first_run_is_needed()
    {
        _handler.FirstRunNeeded = true;
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"http://localhost/login?returnUrl=%2Finvite%2F{InviteId:D}");

        var cut = Render<Login>();
        cut.Find("input[type='email']").Change("member@example.com");
        cut.Find("input[type='password']").Change("secret123");
        await cut.Find("form").SubmitAsync();

        nav.Uri.Should().Be($"http://localhost/invite/{InviteId:D}");
    }

    [Fact]
    public async Task Login_returns_to_protected_route_with_query_string()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("http://localhost/login?ReturnUrl=%2Fmemories%3Fq%3Dsummer%26page%3D2");

        var cut = Render<Login>();
        cut.Find("input[type='email']").Change("member@example.com");
        cut.Find("input[type='password']").Change("secret123");
        await cut.Find("form").SubmitAsync();

        nav.Uri.Should().Be("http://localhost/memories?q=summer&page=2");
    }

    [Fact]
    public async Task Login_ignores_external_return_url_and_falls_back_to_home()
    {
        _handler.FirstRunNeeded = false;
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("http://localhost/login?ReturnUrl=https%3A%2F%2Fevil.example%2Finvite%2F123");

        var cut = Render<Login>();
        cut.Find("input[type='email']").Change("member@example.com");
        cut.Find("input[type='password']").Change("secret123");
        await cut.Find("form").SubmitAsync();

        nav.Uri.Should().Be("http://localhost/");
    }

    [Fact]
    public async Task Login_without_return_url_still_enters_onboarding_when_first_run_is_needed()
    {
        _handler.FirstRunNeeded = true;
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("http://localhost/login");

        var cut = Render<Login>();
        cut.Find("input[type='email']").Change("member@example.com");
        cut.Find("input[type='password']").Change("secret123");
        await cut.Find("form").SubmitAsync();

        nav.Uri.Should().Be("http://localhost/onboarding");
    }

    static void AssertSharedGuestGate(IRenderedComponent<IComponent> cut, string expectedReturnPath)
    {
        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain(ArchiveGate.DefaultSignInPrompt);
            cut.Find("a.btn:not(.secondary)").GetAttribute("href")
                .Should().Be("/login?ReturnUrl=" + Uri.EscapeDataString(expectedReturnPath));
            cut.Find("a.btn.secondary").GetAttribute("href")
                .Should().Be("/register");
        });
    }
}

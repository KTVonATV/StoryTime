using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

/// <summary>
/// For #176: on portrait phones 320-399 wide, in the typed gate ("Continue last session" / "Start a new one")
/// with a photo and no mic error, the dock (gate buttons + composer) was taller than its 30dvh floor and clipped
/// Hide and Send (overflow: hidden). In that state only, the stage scrolls and the dock is pinned at its full
/// content height; the gate buttons are compact 44px rows. bUnit renders the real Interview page to check the
/// markup the selector relies on; layout is measured in the offline replica (see the MR).
/// </summary>
public class GatePhotoNoErrorButtonsTests : BunitContext
{
    const string Stage = ".interview-live--typed .interview-stage:has(> .interview-dock > .interview-gate-actions):has(> .interview-stage-extras > .interview-photo):not(:has(> .interview-dock > .interview-mic-chip-wrap))";
    const string Mic = "This site is blocked from the microphone. Use the lock icon in the address bar or your system privacy settings, then tap Continue talking.";

    public GatePhotoNoErrorButtonsTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddDataProtection();
        Services.AddScoped<ProtectedSessionStorage>();
        Services.AddScoped<ProtectedLocalStorage>();
        Services.AddScoped<AuthState>();
        Services.AddScoped(sp => new ApiClient(
            new HttpClient(new NotFoundHandler()) { BaseAddress = new Uri("http://localhost/") },
            sp.GetRequiredService<AuthState>()));
    }

    sealed class NotFoundHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    static void Set(Interview page, string field, object? value) =>
        typeof(Interview).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, value);

    static object? Get(Interview page, string field) =>
        typeof(Interview).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);

    IRenderedComponent<Interview> RenderGate(bool photo, string? micError)
    {
        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", Guid.NewGuid(), Roles: ["User"])).GetAwaiter().GetResult();
        var cut = Render<Interview>();
        cut.InvokeAsync(() =>
        {
            var p = cut.Instance;
            Set(p, "showTypeReply", true);
            Set(p, "micSessionLive", true);
            Set(p, "inGate", true);
            Set(p, "gateChoosingSession", true);
            Set(p, "resumable", new ConversationDto(Guid.NewGuid(), "Last", "Active", "Seed", false, null, null, null, []));
            ((List<ConversationTurnDto>)Get(p, "gateTurns")!).Add(new ConversationTurnDto(1, "assistant",
                "Welcome back. Would you like to pick up your last session, or start a new one?", DateTimeOffset.UtcNow));
            if (photo) Set(p, "currentPhoto", new MediaAssetDto(Guid.NewGuid(), "Local", "x", "Cottage", null, null, null, true));
            Set(p, "startError", micError);
            Set(p, "startErrorIsMic", micError is not null);
            typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(p, null);
        }).GetAwaiter().GetResult();
        return cut;
    }

    static string Css() => Regex.Replace(File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css")), @"/\*.*?\*/", "", RegexOptions.Singleline);

    static string MediaBlock(string css, string media, string mustContain)
    {
        var at = -1;
        for (var i = css.IndexOf(media, StringComparison.Ordinal); i >= 0; i = css.IndexOf(media, i + 1, StringComparison.Ordinal))
        {
            var end = css.IndexOf("\n}", i, StringComparison.Ordinal);
            if (css[i..end].Contains(mustContain, StringComparison.Ordinal)) at = i;
        }
        at.Should().BeGreaterThan(0, $"a {media} block with {mustContain}");
        return css[at..(css.IndexOf("\n}", at, StringComparison.Ordinal) + 2)];
    }

    static string Rule(string block, string selector)
    {
        var at = block.IndexOf(selector + " {", StringComparison.Ordinal);
        at.Should().BeGreaterThan(0, $"rule {selector}");
        return block[at..(block.IndexOf('}', at) + 1)];
    }

    [Fact]
    public void Gate_with_a_photo_and_no_mic_error_has_the_markup_the_176_rule_matches()
    {
        var cut = RenderGate(photo: true, micError: null);

        var stage = cut.Find("section.interview-live.interview-live--typed > .interview-stage");
        var dock = stage.Children.Single(c => c.Id == "interview-dock");
        dock.Children.Should().Contain(c => c.ClassList.Contains("interview-gate-actions"));
        dock.Children.Should().NotContain(c => c.ClassList.Contains("interview-mic-chip-wrap"));
        stage.Children.Single(c => c.ClassList.Contains("interview-stage-extras"))
            .Children.Should().Contain(c => c.LocalName == "figure" && c.ClassList.Contains("interview-photo"));

        // The gate buttons, Send and Hide are all in the pinned dock.
        cut.FindAll("#interview-dock > .interview-gate-actions .btn").Select(b => b.TextContent.Trim())
            .Should().Equal("Continue last session", "Start a new one");
        cut.Find("#interview-dock > #interview-type-composer button[type=submit]").TextContent.Trim().Should().Be("Send");
        cut.FindAll("#interview-dock > #interview-type-composer .interview-hide-keyboard").Should().HaveCount(1);
    }

    [Fact]
    public void With_a_mic_error_the_chip_shows_so_the_176_rule_does_not_apply_and_without_a_photo_neither()
    {
        var withError = RenderGate(photo: true, micError: Mic);
        withError.FindAll("#interview-dock > .interview-mic-chip-wrap").Should().HaveCount(1);

        var noPhoto = RenderGate(photo: false, micError: null);
        noPhoto.FindAll(".interview-stage-extras > .interview-photo").Should().BeEmpty();
        noPhoto.FindAll("#interview-dock > .interview-gate-actions").Should().HaveCount(1);
    }

    [Fact]
    public void Portrait_phones_under_400_pin_the_full_height_dock_and_scroll_the_stage_in_that_state_only()
    {
        var block = MediaBlock(Css(), "@media (max-width: 399px) and (min-height: 501px) {", "position: sticky;");

        Rule(block, Stage).Should().Contain("overflow-y: auto;").And.Contain("overscroll-behavior: contain;");
        Rule(block, Stage + " > .interview-stage-extras").Should().Contain("flex: 0 0 auto;").And.Contain("overflow: visible;");
        var dock = Rule(block, Stage + " > .interview-dock");
        dock.Should().Contain("flex: 0 0 auto;").And.Contain("min-height: min-content;").And.Contain("position: sticky;")
            .And.Contain("bottom: 0;").And.Contain("background: var(--surface);").And.Contain("box-shadow: 0 1rem 0 0 var(--surface);");

        // Every rule in the block is scoped to the gate with a photo and without the mic chip.
        foreach (Match m in Regex.Matches(block, @"\n    ([^\n{]+) \{"))
            m.Groups[1].Value.Should().StartWith(Stage);
    }

    [Fact]
    public void Gate_buttons_in_that_state_are_compact_but_keep_a_44px_target()
    {
        var css = Css();
        var block = MediaBlock(css, "@media (max-width: 399px) and (min-height: 501px) {", "line-height: 1.2;");
        Rule(block, Stage + " > .interview-dock > .interview-gate-actions").Should().Contain("margin-top: 0.5rem;");
        var btn = Rule(block, Stage + " > .interview-dock > .interview-gate-actions .btn");
        btn.Should().Contain("min-height: 44px;").And.Contain("padding-top: 0.3rem;").And.Contain("padding-bottom: 0.3rem;");

        var narrow = MediaBlock(css, "@media (max-width: 339px) and (min-height: 501px) {", ":not(:has(> .interview-dock > .interview-mic-chip-wrap)) > .interview-dock > .interview-gate-actions .btn");
        Rule(narrow, "html.elder-mode " + Stage + " > .interview-dock > .interview-gate-actions .btn")
            .Should().Contain("white-space: nowrap;").And.NotContain("min-height");
    }

    [Fact]
    public void The_176_rules_do_not_reach_landscape_tablets_or_desktop()
    {
        var css = Css();
        foreach (Match m in Regex.Matches(css, @"@media ([^{]+)\{"))
        {
            var start = m.Index;
            var end = css.IndexOf("\n}", start, StringComparison.Ordinal);
            if (!css[start..end].Contains(":has(> .interview-stage-extras > .interview-photo):not(:has(> .interview-dock > .interview-mic-chip-wrap))", StringComparison.Ordinal))
                continue;
            m.Groups[1].Value.Should().MatchRegex(@"^\(max-width: (399|339)px\) and \(min-height: 501px\) $");
        }
    }
}

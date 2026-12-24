using System.Net;
using System.Reflection;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using StoryTime.Application.DTOs;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Components.Shared;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

/// <summary>
/// For #181: a tester (Chrome on iPad) saw "Microphone is blocked" on the mic-check screen with no way to fix it. That
/// screen is its own path (the #167 chip is gated on !inMicCheck) and its only button re-ran getUserMedia, which
/// iOS keeps refusing. A refused mic now shows platform steps (Chrome on iPad/iPhone first), a 44px Try again that
/// recovers in place, a Reload page offer after a failed retry, and Type my answers instead, on the mic-check
/// screen, under the stage error, and in the #167 sheet. Layout is measured in the offline replica (see the MR).
/// </summary>
public class MicBlockedRecoveryTests : BunitContext
{
    static readonly string Root = FindRoot();
    static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "StoryTime.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }
    static string Read(string rel) => File.ReadAllText(Path.Combine(Root, rel)).Replace("\r\n", "\n");

    public MicBlockedRecoveryTests()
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

    static T Get<T>(Interview page, string field) =>
        (T)typeof(Interview).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

    static void Rerender(IRenderedComponent<Interview> cut) =>
        typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(cut.Instance, null);

    IRenderedComponent<Interview> RenderSignedIn()
    {
        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "test@storytime.local", "Test", Guid.NewGuid(), Roles: ["User"])).GetAwaiter().GetResult();
        return Render<Interview>();
    }

    bool micAllowed;

    void PlanMic()
    {
        JSInterop.SetupVoid("storytimeAcquireMic").SetException(new JSException("mic-denied: The microphone is blocked for this site."));
    }

    void AllowMic() => JSInterop.SetupVoid("storytimeAcquireMic").SetVoidResult();

    IRenderedComponent<Interview> RenderBlockedMicCheck()
    {
        PlanMic();
        var cut = RenderSignedIn();
        var start = typeof(Interview).GetMethod("StartTalkAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        cut.InvokeAsync(async () =>
        {
            await (Task)start.Invoke(cut.Instance, [true])!;
            Rerender(cut);
        }).GetAwaiter().GetResult();
        return cut;
    }

    IRenderedComponent<Interview> RenderTypedWithMicError(string message, bool blocked)
    {
        var cut = RenderSignedIn();
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "showTypeReply", true);
            Set(cut.Instance, "conversation", new ConversationDto(Guid.NewGuid(), "Seed interview", "Active", "Seed", false, null, null, null,
                [new ConversationTurnDto(1, "assistant", "Where did you grow up?", DateTimeOffset.UtcNow)]));
            Set(cut.Instance, "startError", message);
            Set(cut.Instance, "startErrorIsMic", true);
            Set(cut.Instance, "micBlocked", blocked);
            Rerender(cut);
        }).GetAwaiter().GetResult();
        return cut;
    }

    // ---- guide content ----

    [Fact]
    public void Chrome_on_iPad_steps_come_first_with_the_OS_switch_and_the_site_permission()
    {
        var (primary, others) = MicBlockedGuide.For("ios-chrome");
        primary!.Title.Should().Be("Chrome on iPad or iPhone");
        primary.Steps[0].Should().Contain("Settings app").And.Contain("Apps").And.Contain("Chrome").And.Contain("Microphone on");
        primary.Steps[1].Should().Contain("left of the web address").And.Contain("Permissions").And.Contain("Microphone on");
        primary.Note.Should().Contain("never asks");
        others.Select(o => o.Key).Should().NotContain("ios-chrome").And.Contain(["ios-safari", "desktop-chrome", "desktop-edge", "desktop-firefox", "desktop-safari"]);
    }

    [Fact]
    public void Safari_on_iPad_steps_use_aA_website_settings_and_the_greyed_out_fallback()
    {
        var (primary, _) = MicBlockedGuide.For("ios-safari");
        string.Join(" ", primary!.Steps).Should().Contain("aA").And.Contain("Website Settings").And.Contain("Allow");
        primary.Note.Should().Contain("greyed out").And.Contain("Settings app").And.Contain("Safari").And.Contain("Ask or Allow");
    }

    [Theory]
    [InlineData("desktop-chrome", "site settings icon")]
    [InlineData("desktop-edge", "lock icon")]
    [InlineData("desktop-firefox", "Blocked")]
    [InlineData("desktop-safari", "Settings for this website")]
    public void Desktop_browsers_get_their_own_address_bar_steps(string platform, string expected)
    {
        var (primary, _) = MicBlockedGuide.For(platform);
        primary!.Key.Should().Be(platform);
        string.Join(" ", primary.Steps).Should().Contain(expected);
    }

    [Fact]
    public void An_unknown_platform_lists_every_section_with_chrome_on_ipad_first()
    {
        var (primary, others) = MicBlockedGuide.For("something-else");
        primary.Should().BeNull();
        others.Should().HaveCount(MicBlockedGuide.All.Count);
        others[0].Key.Should().Be("ios-chrome");
        MicBlockedGuide.For("ios-other").Primary!.Key.Should().Be("ios-chrome");
    }

    [Theory]
    [InlineData("mic-denied: The microphone is blocked for this site.", true)]
    [InlineData("NotAllowedError: Permission denied", true)]
    [InlineData("PermissionDeniedError", true)]
    [InlineData("mic-needs-gesture: Tap Continue talking so Aria can hear you.", false)]
    [InlineData("mic-timeout: Still waiting for the browser mic prompt.", false)]
    [InlineData("NotFoundError: Requested device not found", false)]
    [InlineData(null, false)]
    public void Only_a_refused_mic_counts_as_blocked(string? message, bool blocked) =>
        MicBlockedGuide.IsBlockedError(message).Should().Be(blocked);

    [Fact]
    public void A_refused_mic_is_worded_toward_the_steps_not_a_lock_icon()
    {
        var friendly = typeof(Interview).GetMethod("FriendlySpeechError", BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (var raw in new[] { "mic-denied: x", "NotAllowedError: Permission denied" })
        {
            var text = (string)friendly.Invoke(null, [raw])!;
            text.Should().Be(MicBlockedGuide.BlockedMessage);
            text.Should().NotContain("lock icon").And.Contain("Try again").And.Contain("type your answers");
        }
        ((string)friendly.Invoke(null, ["mic-needs-gesture: x"])!).Should().Be("Tap Continue talking so Aria can hear you.");
    }

    // ---- component ----

    [Fact]
    public void The_help_shows_the_detected_platform_first_and_the_others_behind_a_disclosure()
    {
        var cut = Render<MicBlockedHelp>(p => p.Add(x => x.Platform, "ios-chrome").Add(x => x.OnRetry, () => { }));
        cut.Find(".mic-blocked-help").GetAttribute("data-platform").Should().Be("ios-chrome");
        cut.Find(".mic-blocked-help__title").TextContent.Should().Contain("Chrome on iPad or iPhone");
        cut.FindAll(".mic-blocked-help > .mic-blocked-help__steps > li").Should().HaveCount(3);
        var more = cut.Find("details.mic-blocked-help__more");
        more.HasAttribute("open").Should().BeFalse();
        more.QuerySelector("summary")!.TextContent.Should().Be("Steps for other browsers");
        more.QuerySelectorAll("section.mic-blocked-help__other").Select(s => s.GetAttribute("data-platform"))
            .Should().Equal("ios-safari", "desktop-chrome", "desktop-edge", "desktop-firefox", "desktop-safari");
    }

    [Fact]
    public void The_platform_comes_from_speech_js_when_not_pinned()
    {
        JSInterop.Setup<string?>("storytimeMicPlatform").SetResult("ios-safari");
        var cut = Render<MicBlockedHelp>(p => p.Add(x => x.OnRetry, () => { }));
        cut.WaitForAssertion(() => cut.Find(".mic-blocked-help__title").TextContent.Should().Contain("Safari on iPad or iPhone"));
    }

    [Fact]
    public void Try_again_warms_the_mic_in_the_tap_and_reload_and_type_are_offered()
    {
        var retried = 0;
        var typed = 0;
        var cut = Render<MicBlockedHelp>(p => p.Add(x => x.Platform, "ios-chrome")
            .Add(x => x.OnRetry, () => { retried++; })
            .Add(x => x.OnType, () => { typed++; }));
        var retry = cut.Find("button.mic-blocked-help__retry");
        retry.TextContent.Should().Be("Try again");
        retry.GetAttribute("onpointerdown").Should().Contain("storytimeWarmupMic");
        retry.GetAttribute("ontouchstart").Should().Contain("storytimeWarmupMic");
        cut.FindAll(".mic-blocked-help__reload").Should().BeEmpty();
        retry.Click();
        retried.Should().Be(1);
        cut.Find("button.mic-blocked-help__type").TextContent.Should().Be("Type my answers instead");
        cut.Find("button.mic-blocked-help__type").Click();
        typed.Should().Be(1);

        cut.Render(p => p.Add(x => x.ShowReload, true));
        var reload = cut.Find("button.mic-blocked-help__reload");
        reload.TextContent.Should().Be("Reload page");
        reload.GetAttribute("onclick").Should().Contain("location.reload()");
        var still = cut.Find(".mic-blocked-help__still");
        still.GetAttribute("role").Should().Be("status");
        still.TextContent.Should().Be(MicBlockedGuide.StillBlockedMessage);
    }

    // ---- mic-check screen (iPad path) ----

    [Fact]
    public void A_blocked_mic_check_shows_the_steps_try_again_and_type_my_answers_instead()
    {
        var cut = RenderBlockedMicCheck();

        var card = cut.Find(".interview-miccheck.is-bad");
        card.QuerySelector(".interview-miccheck__title")!.TextContent.Should().Be("Microphone is blocked");
        var err = card.QuerySelector("p.interview-miccheck__error")!;
        err.GetAttribute("role").Should().Be("alert");
        err.TextContent.Should().Be(MicBlockedGuide.BlockedMessage);
        card.QuerySelectorAll(".interview-miccheck__copy").Should().BeEmpty("the message is not said twice");
        card.QuerySelector(".mic-blocked-help")!.Should().NotBeNull();
        card.QuerySelector("button.mic-blocked-help__retry")!.TextContent.Should().Be("Try again");
        card.QuerySelector("button.mic-blocked-help__type")!.TextContent.Should().Be("Type my answers instead");
        card.QuerySelectorAll(".mic-blocked-help__reload").Should().BeEmpty();
        cut.Markup.Should().NotContain("Try the mic again");
    }

    [Fact]
    public void Try_again_recovers_in_place_once_the_mic_is_allowed()
    {
        var cut = RenderBlockedMicCheck();
        AllowMic();

        cut.Find("button.mic-blocked-help__retry").Click();

        cut.WaitForAssertion(() => cut.Find(".interview-miccheck.is-ok"));
        cut.FindAll(".mic-blocked-help").Should().BeEmpty();
        cut.FindAll("button").Select(b => b.TextContent.Trim()).Should().Contain("Begin session");
        Get<bool>(cut.Instance, "micBlocked").Should().BeFalse();
        JSInterop.Invocations.Count(i => i.Identifier == "storytimeAcquireMic").Should().Be(2);
    }

    [Fact]
    public void A_retry_that_is_still_refused_offers_reload_page()
    {
        var cut = RenderBlockedMicCheck();

        cut.Find("button.mic-blocked-help__retry").Click();

        cut.WaitForAssertion(() => cut.Find(".interview-miccheck .mic-blocked-help__reload"));
        cut.Find(".interview-miccheck .mic-blocked-help__still").TextContent.Should().Be(MicBlockedGuide.StillBlockedMessage);
        cut.Find(".interview-miccheck button.mic-blocked-help__type").Should().NotBeNull();
        Get<int>(cut.Instance, "micBlockedRetries").Should().Be(1);
    }

    // ---- in-interview path (#167 stage error + chip sheet) ----

    [Fact]
    public void In_the_interview_a_blocked_mic_puts_the_steps_under_the_error_and_in_the_167_sheet()
    {
        var cut = RenderTypedWithMicError(MicBlockedGuide.BlockedMessage, blocked: true);

        var err = cut.Find(".interview-stage-extras > p.error");
        err.GetAttribute("role").Should().Be("alert");
        var inline = cut.Find(".interview-stage-extras > .interview-mic-blocked-inline");
        inline.QuerySelector("button.mic-blocked-help__retry")!.Should().NotBeNull();
        inline.QuerySelectorAll("button.mic-blocked-help__type").Should().BeEmpty("the typed composer is already the fallback");

        var detail = cut.Find("#interview-mic-chip-detail");
        detail.QuerySelector(".interview-mic-chip__text")!.TextContent.Should().Be(MicBlockedGuide.BlockedMessage);
        detail.QuerySelector(".mic-blocked-help button.mic-blocked-help__retry")!.TextContent.Should().Be("Try again");
        detail.QuerySelector("button.interview-mic-chip__close").Should().NotBeNull();
        cut.Find("form.interview-type-composer").Should().NotBeNull();
    }

    [Fact]
    public void Another_mic_problem_keeps_the_plain_167_sheet()
    {
        var cut = RenderTypedWithMicError("No microphone was found on this device. Plug one in, or type your reply.", blocked: false);
        cut.FindAll(".mic-blocked-help").Should().BeEmpty();
        cut.Find("#interview-mic-chip-detail .interview-mic-chip__text").Should().NotBeNull();
    }

    [Fact]
    public void A_failed_retry_from_the_sheet_keeps_the_sheet_open_with_reload_page()
    {
        PlanMic();
        var cut = RenderTypedWithMicError(MicBlockedGuide.BlockedMessage, blocked: true);
        cut.Find("button.interview-mic-chip").Click();
        cut.Find("#interview-mic-chip-detail").HasAttribute("hidden").Should().BeFalse();

        cut.Find("#interview-mic-chip-detail button.mic-blocked-help__retry").Click();

        cut.WaitForAssertion(() => cut.Find("#interview-mic-chip-detail button.mic-blocked-help__reload"));
        cut.Find("#interview-mic-chip-detail").HasAttribute("hidden").Should().BeFalse();
        Get<bool>(cut.Instance, "micBlocked").Should().BeTrue();
    }

    // ---- speech.js and CSS ----

    [Fact]
    public void Speech_js_treats_NotAllowedError_as_blocked_and_detects_chrome_on_ipad()
    {
        var js = Read("src/StoryTime.Web/wwwroot/speech.js");
        js.Should().Contain("if (name === \"NotAllowedError\" || name === \"PermissionDeniedError\")");
        js.Should().Contain("if (permission === \"denied\") {");
        js.Should().Contain("window.storytimeMicPlatform = function storytimeMicPlatform()");
        js.Should().Contain("/CriOS\\//.test(ua) || typeof window.__gCrWeb !== \"undefined\"");
        js.Should().Contain("(navigator.maxTouchPoints || 0) > 1");
    }

    [Fact]
    public void The_help_styles_keep_44px_targets_and_sit_above_the_final_171_blocks()
    {
        var css = Read("src/StoryTime.Web/wwwroot/app.css");
        var help = css.IndexOf(".mic-blocked-help__actions .btn {", StringComparison.Ordinal);
        help.Should().BeGreaterThan(0);
        css.Substring(help, 200).Should().Contain("min-height: 44px");
        var summary = css.IndexOf(".mic-blocked-help__more > summary {", StringComparison.Ordinal);
        css.Substring(summary, 200).Should().Contain("min-height: 46px");
        var last171 = css.IndexOf("@media (max-width: 359px) and (min-height: 501px) {\n    html.elder-mode .interview-live--typed form.interview-type-composer > .actions {", StringComparison.Ordinal);
        last171.Should().BeGreaterThan(help);
    }
}

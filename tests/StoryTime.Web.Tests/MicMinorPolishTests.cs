using System.Net;
using System.Reflection;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using StoryTime.Application.DTOs;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

/// <summary>
/// Follow-up to #181 (QA note 13732, main 5bf86a5a): five minor notes. One test per item.
/// 1. iPad, dismissed prompt, sheet open: "Tap Continue talking" showed in the stage line and in the sheet.
/// 2. Desktop pre-prompt at 1280x800 (elder on): "Type my answers" clipped by 15px by the idle level meter.
/// 3. 568x320 sheet after a failed retry: the "still blocked" line pushed step 1 down so only its first line showed.
/// 4. First retry with the whole action group already in view scrolled the page to satisfy the 8px/12px margins.
/// 5. Second retry at short heights: the banner switched to "Checking the microphone...", which wraps on narrow
///    phones with elder on, so the page grew 24px and shrank back.
/// Layout numbers come from the local replica described in the MR; these tests pin the rules and markup it relies on.
/// </summary>
public class MicMinorPolishTests : BunitContext
{
    static readonly string Root = FindRoot();
    static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "StoryTime.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }
    static string Read(string rel) => File.ReadAllText(Path.Combine(Root, rel)).Replace("\r\n", "\n");
    static string Css() => Read("src/StoryTime.Web/wwwroot/app.css");

    public MicMinorPolishTests()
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

    static void Set(object o, string field, object? value) =>
        o.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(o, value);
    static object? Get(object o, string field) =>
        o.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(o);

    static void Rerender(IRenderedComponent<Interview> cut) =>
        typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(cut.Instance, null);

    IRenderedComponent<Interview> RenderSignedIn()
    {
        JSInterop.Setup<string?>("storytimeMicPlatform").SetResult("ios-chrome");
        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "test@storytime.local", "Test", Guid.NewGuid(), Roles: ["User"])).GetAwaiter().GetResult();
        return Render<Interview>();
    }

    IRenderedComponent<Interview> RenderMicCheckAfter(string jsError)
    {
        JSInterop.SetupVoid("storytimeAcquireMic").SetException(new JSException(jsError));
        var cut = RenderSignedIn();
        var start = typeof(Interview).GetMethod("StartTalkAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        cut.InvokeAsync(async () =>
        {
            await (Task)start.Invoke(cut.Instance, [true])!;
            Rerender(cut);
        }).GetAwaiter().GetResult();
        return cut;
    }

    static string RevealFn()
    {
        var js = Read("src/StoryTime.Web/wwwroot/speech.js");
        var start = js.IndexOf("window.storytimeRevealMicHelp = function storytimeRevealMicHelp(el, mode, focusSelector) {", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0);
        return js.Substring(start, js.IndexOf("window.storytimeMicPermission", start, StringComparison.Ordinal) - start);
    }

    // ---- 1. iPad dismissed prompt: the sheet's copy is the only visible one ----

    [Fact]
    public void With_the_mic_help_sheet_open_the_stage_line_it_repeats_is_hidden_visually()
    {
        var css = Css();
        var rule = ".interview-live--typed .interview-stage:has(> .interview-dock > .interview-mic-chip-wrap > .interview-mic-chip__detail:not([hidden])) > .interview-stage-extras > p.error {";
        var i = css.IndexOf(rule, StringComparison.Ordinal);
        i.Should().BeGreaterThan(0, "the open sheet repeats the stage mic message");
        var media = css.LastIndexOf("@media (max-width: 900px) {", i, StringComparison.Ordinal);
        media.Should().BeGreaterThan(0, "phones and iPad portrait only; desktop hides the chip");
        css.Substring(i, css.IndexOf('}', i) - i).Should().Contain("visibility: hidden;",
            "hidden visually, so the layout keeps its place and the sheet's copy is the one shown");

        // Markup the selector relies on: typed interview, dismissed prompt, sheet closed then open.
        var cut = RenderSignedIn();
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "showTypeReply", true);
            Set(cut.Instance, "phase", "paused");
            Set(cut.Instance, "conversation", new ConversationDto(Guid.NewGuid(), "Seed interview", "Active", "Seed", false, null, null, null,
                [new ConversationTurnDto(1, "assistant", "Where did you grow up?", DateTimeOffset.UtcNow)]));
            Set(cut.Instance, "startError", "Tap Continue talking so Aria can hear you.");
            Set(cut.Instance, "startErrorIsMic", true);
            Set(cut.Instance, "micBlocked", false);
            Rerender(cut);
        }).GetAwaiter().GetResult();

        cut.Find("section.interview-live").ClassList.Should().Contain("interview-live--typed");
        cut.Find(".interview-stage > .interview-stage-extras > p.error").TextContent.Should().Contain("Tap Continue talking so Aria can hear you.");
        var detail = cut.Find(".interview-stage > .interview-dock > .interview-mic-chip-wrap > .interview-mic-chip__detail");
        detail.HasAttribute("hidden").Should().BeTrue("closed sheet: the stage line stays");

        cut.Find("button.interview-mic-chip").Click();
        detail = cut.Find(".interview-stage > .interview-dock > .interview-mic-chip-wrap > .interview-mic-chip__detail");
        detail.HasAttribute("hidden").Should().BeFalse();
        detail.QuerySelector(".interview-mic-chip__text")!.TextContent.Should().Contain("Tap Continue talking so Aria can hear you.");
    }

    // ---- 2. desktop pre-prompt: Type my answers fully visible ----

    [Fact]
    public void The_desktop_pre_prompt_card_hides_the_idle_level_meter_so_type_my_answers_fits()
    {
        var css = Css();
        var rule = ".interview-phone:has(> .interview-miccheck:not(.is-ok):not(.is-bad)) > .interview-meter {";
        var i = css.IndexOf(rule, StringComparison.Ordinal);
        i.Should().BeGreaterThan(0);
        css.LastIndexOf("@media (min-width: 901px) {", i, StringComparison.Ordinal).Should().BeGreaterThan(0, "desktop only; phones keep their layout");
        css.Substring(i, css.IndexOf('}', i) - i).Should().Contain("display: none;");

        var cut = RenderMicCheckAfter("mic-needs-gesture: Tap Continue talking so Aria can hear you.");
        var phone = cut.Find(".interview-phone");
        var card = phone.Children.Single(c => c.ClassList.Contains("interview-miccheck"));
        card.ClassList.Should().NotContain("is-ok").And.NotContain("is-bad", "the pre-prompt card matches :not(.is-ok):not(.is-bad)");
        card.QuerySelector(".interview-miccheck__title")!.TextContent.Should().Be("Allow the microphone");
        phone.Children.Should().Contain(c => c.ClassList.Contains("interview-meter"), "the meter is a direct child of the phone card");
        card.QuerySelectorAll(".interview-phone__actions button").Select(b => b.TextContent.Trim()).Should().Contain("Type my answers");
    }

    // ---- 3. 568x320 sheet: step 1 fully visible after a failed retry ----

    [Fact]
    public void In_the_short_landscape_sheet_the_still_blocked_line_sits_in_the_buttons_column()
    {
        // Follow-up to #181 (QA note 13746, item 2): the line is in the buttons column's own box, in normal flow under the
        // buttons, not a grid item with a 7rem top margin (which slid over the pinned buttons once the sheet scrolled).
        var css = Css();
        css.Should().NotContain("margin: 7rem 0 0;");
        css.Should().NotContain(".interview-mic-chip__detail > .mic-blocked-help > .mic-blocked-help__still {");
        var rule = ".interview-mic-chip__detail > .mic-blocked-help > .mic-blocked-help__side > .mic-blocked-help__still {";
        var i = css.IndexOf(rule, StringComparison.Ordinal);
        i.Should().BeGreaterThan(0);
        var body = css.Substring(i, css.IndexOf('}', i) - i);
        body.Should().Contain("order: 0;").And.Contain("margin: 0;").And.NotContain("position:").And.NotContain("grid-row");
        // The #171 blocks stay last.
        css.LastIndexOf("@media (max-width: 359px)", StringComparison.Ordinal).Should().BeGreaterThan(i);
    }

    // ---- 4. no scroll when the whole action group is already in view ----

    [Fact]
    public void A_failed_retry_does_not_scroll_when_the_whole_action_group_is_already_on_screen()
    {
        var fn = RevealFn();
        const string check = "if (retryOnly && rowFits && a.top >= visTop - 1 && a.bottom <= visBottom + 1) return focusWithin(top, bottom, retry);";
        fn.Should().Contain("const visTop = chrome > 0 ? chrome : 0;");
        fn.Should().Contain("const visBottom = navShown ? Math.min(window.innerHeight, nav.getBoundingClientRect().top) : window.innerHeight;");
        fn.Should().Contain(check);
        // It runs after the padded in-view check and before the scroll target is chosen.
        fn.IndexOf(check, StringComparison.Ordinal).Should().BeGreaterThan(
            fn.IndexOf("if (retryIn && (!rowFits || (a.top >= top && a.bottom <= bottom))) return focusWithin(top, bottom, retry);", StringComparison.Ordinal));
        fn.IndexOf(check, StringComparison.Ordinal).Should().BeLessThan(fn.IndexOf("const target = rowFits ? a : r;", StringComparison.Ordinal));
    }

    // ---- 5. second retry at short heights: banner height stays stable ----

    [Fact]
    public void While_a_retry_from_the_blocked_panel_runs_the_banner_keeps_mic_check_paused()
    {
        var cut = RenderMicCheckAfter("mic-denied: The microphone is blocked for this site.");
        cut.Find(".interview-stage-extras .interview-status").TextContent.Trim().Should().Be("Mic check paused");

        // Mid-retry: the same state the panel is in while Try again waits for the mic.
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "micRetryBusy", true);
            Set(cut.Instance, "micRetryError", Get(cut.Instance, "startError"));
            Set(cut.Instance, "startError", null);
            ((InterviewRecordingHud)Get(cut.Instance, "hud")!).BeginMicCheck();
            Rerender(cut);
        }).GetAwaiter().GetResult();

        cut.Find(".interview-stage-extras .interview-status").TextContent.Trim().Should().Be("Mic check paused",
            "'Checking the microphone...' wraps onto a second line on narrow phones with elder mode on");
        cut.FindAll(".mic-blocked-help").Should().NotBeEmpty("the blocked panel stays while the retry runs");
    }
}

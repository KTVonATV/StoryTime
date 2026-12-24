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
/// Follow-up to #181 (QA note 13693 on main 71c10f1f), the blocked-mic recovery panel:
/// 1. The panel first rendered the generic "Turn the microphone on" steps (every browser, expanded), scrolled against that
///    and then shrank once the platform was known: wrong steps for about 1s, overshoot and snap-back, and three jumps on
///    every failed retry. The page now reads the platform on its first render and passes it in; a panel without one shows
///    no steps until it has asked. The reveal runs once, against the final layout; a failed retry only scrolls when Try
///    again is out of view, and the panel stays mounted while the retry runs.
/// 2. The reveal clears every sticky top bar plus a margin.
/// 3. 568x320: the buttons column of the short landscape sheet is sticky, so step 1 and Try again fit together.
/// 4. Each mic-check failure has its own title and says its sentence once; "Tap Continue talking" is not shown where
///    there is no Continue talking button; a failed retry on an unusable mic says "still isn't working"; a drop during
///    the listen turn's echo gap reaches the panel.
/// 5. The sheet's smooth scroll stops on user input.
/// Layout and timing are measured in the offline replica (see the MR); these tests pin the markup, state and contracts.
/// </summary>
public class MicBlockedPolish2Tests : BunitContext
{
    static readonly string Root = FindRoot();
    static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "StoryTime.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }
    static string Read(string rel) => File.ReadAllText(Path.Combine(Root, rel)).Replace("\r\n", "\n");

    public MicBlockedPolish2Tests()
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
    static void Call(Interview page, string method, params object?[] args) =>
        typeof(Interview).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, args);

    static void Rerender(IRenderedComponent<Interview> cut) =>
        typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(cut.Instance, null);

    IRenderedComponent<Interview> RenderSignedIn()
    {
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

    IRenderedComponent<Interview> RenderTypedWithBlockedMic(string phase = "paused")
    {
        var cut = RenderSignedIn();
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "showTypeReply", true);
            Set(cut.Instance, "phase", phase);
            Set(cut.Instance, "conversation", new ConversationDto(Guid.NewGuid(), "Seed interview", "Active", "Seed", false, null, null, null,
                [new ConversationTurnDto(1, "assistant", "Where did you grow up?", DateTimeOffset.UtcNow)]));
            Set(cut.Instance, "startError", MicBlockedGuide.BlockedMessage);
            Set(cut.Instance, "startErrorIsMic", true);
            Set(cut.Instance, "micBlocked", true);
            Rerender(cut);
        }).GetAwaiter().GetResult();
        return cut;
    }

    static int Count(string text, string needle)
    {
        var n = 0;
        for (var i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal)) n++;
        return n;
    }

    int Calls(string id) => JSInterop.Invocations.Count(i => i.Identifier == id);

    // ---- 1. the final steps first, one scroll ----

    [Fact]
    public void A_panel_given_the_platform_renders_its_final_steps_at_once_and_reveals_once()
    {
        var cut = Render<MicBlockedHelp>(p => p.Add(x => x.Platform, "ios-chrome"));

        cut.Find(".mic-blocked-help").GetAttribute("data-platform").Should().Be("ios-chrome");
        cut.Find(".mic-blocked-help__title").TextContent.Should().Be("Turn the microphone on: Chrome on iPad or iPhone");
        cut.Find("details.mic-blocked-help__more").HasAttribute("open").Should().BeFalse("Steps for other browsers stays collapsed");
        cut.Find("details.mic-blocked-help__more > summary").TextContent.Should().Be("Steps for other browsers");
        Calls("storytimeMicPlatform").Should().Be(0, "the page already knew it");
        Calls("storytimeRevealMicHelp").Should().Be(1);
    }

    [Fact]
    public void A_panel_without_the_platform_shows_no_steps_until_it_knows_and_reveals_after_that()
    {
        var detect = JSInterop.Setup<string?>("storytimeMicPlatform");
        var cut = Render<MicBlockedHelp>();

        // Before the answer: no generic list (it used to flash, expanded, for about a second) and no scroll yet.
        cut.Find(".mic-blocked-help").GetAttribute("data-platform").Should().Be("pending");
        cut.FindAll(".mic-blocked-help__steps").Should().BeEmpty();
        cut.FindAll("details.mic-blocked-help__more").Should().BeEmpty();
        cut.Find(".mic-blocked-help__retry").Should().NotBeNull("Try again is there from the start");
        Calls("storytimeRevealMicHelp").Should().Be(0);

        detect.SetResult("ios-chrome");

        cut.WaitForAssertion(() => cut.Find(".mic-blocked-help").GetAttribute("data-platform").Should().Be("ios-chrome"));
        cut.Find(".mic-blocked-help__steps li").TextContent.Should().StartWith("Open the Settings app");
        cut.WaitForAssertion(() => Calls("storytimeRevealMicHelp").Should().Be(1));
        var order = JSInterop.Invocations.Select(i => i.Identifier).Where(i => i is "storytimeMicPlatform" or "storytimeRevealMicHelp").ToList();
        order.Should().Equal("storytimeMicPlatform", "storytimeRevealMicHelp");
    }

    [Fact]
    public void Without_a_platform_answer_the_panel_still_lists_every_browser()
    {
        var cut = Render<MicBlockedHelp>();
        cut.WaitForAssertion(() => cut.Find(".mic-blocked-help").GetAttribute("data-platform").Should().Be("other"));
        cut.Find("details.mic-blocked-help__more").HasAttribute("open").Should().BeTrue();
        cut.FindAll(".mic-blocked-help__other").Should().HaveCount(MicBlockedGuide.All.Count);
    }

    [Fact]
    public void A_failed_retry_asks_for_a_retry_reveal_that_scrolls_the_group_and_then_focuses_reload()
    {
        var cut = Render<MicBlockedHelp>(p => p.Add(x => x.Platform, "ios-chrome"));
        Calls("storytimeRevealMicHelp").Should().Be(1);

        cut.Render(p => p.Add(x => x.Platform, "ios-chrome").Add(x => x.ShowReload, true).Add(x => x.Attempts, 1));

        var reveals = JSInterop.Invocations.Where(i => i.Identifier == "storytimeRevealMicHelp").ToList();
        reveals.Should().HaveCount(2);
        reveals[1].Arguments.Should().HaveCount(3);
        reveals[1].Arguments[1].Should().Be("retry", "speech.js moves the page only as far as the action group needs");
        // Follow-up to #181 (QA note 13720): focus moves inside speech.js, after the group is in view. Blazor's own focus
        // call (with preventScroll) ran before the scroll and could land on a button under the bottom nav.
        reveals[1].Arguments[2].Should().Be(".mic-blocked-help__reload");
        JSInterop.Invocations.Should().NotContain(i => i.Identifier.EndsWith("focus", StringComparison.OrdinalIgnoreCase));

        cut.Render(p => p.Add(x => x.Platform, "ios-chrome").Add(x => x.ShowReload, true).Add(x => x.Attempts, 1).Add(x => x.Busy, true));
        Calls("storytimeRevealMicHelp").Should().Be(2, "a re-render without a new failed attempt does not scroll");
    }

    [Fact]
    public void The_interview_page_reads_the_platform_on_its_first_render_and_passes_it_to_the_panel()
    {
        JSInterop.Setup<string?>("storytimeMicPlatform").SetResult("ios-chrome");
        var cut = RenderMicCheckAfter("mic-denied: The microphone is blocked for this site.");

        Calls("storytimeMicPlatform").Should().Be(1, "only the page asks; the panel gets it as a parameter");
        var panel = cut.Find(".interview-miccheck .mic-blocked-help");
        panel.GetAttribute("data-platform").Should().Be("ios-chrome");
        cut.Find(".interview-miccheck .mic-blocked-help__title").TextContent.Should().Be("Turn the microphone on: Chrome on iPad or iPhone");
    }

    [Fact]
    public void The_panel_stays_mounted_with_its_title_while_a_mic_check_retry_runs()
    {
        var cut = RenderMicCheckAfter("mic-denied: The microphone is blocked for this site.");
        cut.Find(".interview-miccheck .mic-blocked-help").Should().NotBeNull();

        cut.InvokeAsync(() =>
        {
            // What StartTalkAsync does at the start of a Try again: back to Checking, the error cleared.
            Set(cut.Instance, "micRetryBusy", true);
            Set(cut.Instance, "micRetryError", Get<string?>(cut.Instance, "startError"));
            Set(cut.Instance, "startError", null);
            Get<InterviewRecordingHud>(cut.Instance, "hud").BeginMicCheck();
            Rerender(cut);
        }).GetAwaiter().GetResult();

        cut.FindAll(".interview-miccheck .mic-blocked-help").Should().ContainSingle("unmounting it made the page jump up and back down");
        cut.Find(".interview-miccheck__title").TextContent.Should().Be("Microphone is blocked");
        cut.Find(".interview-miccheck__error").TextContent.Should().Be(MicBlockedGuide.BlockedMessage, "the alert text does not change, so it is not re-announced");
        cut.Find(".mic-blocked-help__retry").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void A_retry_from_the_sheet_keeps_the_sheet_open()
    {
        var cut = RenderTypedWithBlockedMic();
        cut.Find("button.interview-mic-chip").Click();
        Get<bool>(cut.Instance, "micChipOpen").Should().BeTrue();

        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "micRetryBusy", true);
            Call(cut.Instance, "SetMicError", MicBlockedGuide.BlockedMessage);
        }).GetAwaiter().GetResult();
        Get<bool>(cut.Instance, "micChipOpen").Should().BeTrue("closing and reopening it re-ran the open scroll");

        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "micRetryBusy", false);
            Call(cut.Instance, "SetMicError", "Something else");
        }).GetAwaiter().GetResult();
        Get<bool>(cut.Instance, "micChipOpen").Should().BeFalse("a new error outside a retry still closes it");
    }

    // ---- 4. titles and copy ----

    [Fact]
    public void A_dismissed_prompt_on_the_mic_check_is_allow_the_microphone_with_its_own_button()
    {
        var cut = RenderMicCheckAfter("mic-needs-gesture: Tap Continue talking so Aria can hear you.");

        cut.Find(".interview-miccheck__title").TextContent.Should().Be("Allow the microphone");
        cut.Markup.Should().NotContain("Microphone is blocked");
        Count(cut.Markup, "Continue talking").Should().Be(0, "this screen has no Continue talking button");
        cut.FindAll(".interview-miccheck button").Select(b => b.TextContent.Trim()).Should().Contain("Allow microphone");
        cut.Find(".interview-stage-extras .interview-status").TextContent.Trim().Should().Be("Mic check paused");
        Count(cut.Markup, "Tap Allow microphone so the browser can ask for the mic.").Should().Be(1);
    }

    [Fact]
    public void No_microphone_on_a_computer_has_its_own_title_and_says_it_once()
    {
        var cut = RenderMicCheckAfter("NotFoundError: Requested device not found");

        cut.Find(".interview-miccheck__title").TextContent.Should().Be("No microphone found");
        Count(cut.Markup, "No microphone was found on this device").Should().Be(1, "banner, body and red line used to repeat it");
        cut.Find(".interview-stage-extras .interview-status").TextContent.Trim().Should().Be("Mic check paused");
        cut.FindAll(".interview-miccheck button").Select(b => b.TextContent.Trim()).Should().Contain("Try the mic again");
    }

    [Fact]
    public void Another_mic_check_failure_is_not_called_blocked_and_never_points_at_continue_talking()
    {
        var cut = RenderMicCheckAfter("Microphone access needs a secure page (https or localhost). Try Chrome or Edge.");

        cut.Find(".interview-miccheck__title").TextContent.Should().Be("Microphone didn’t start");
        Count(cut.Markup, "Continue talking").Should().Be(0);
        Count(cut.Markup, "Tap Try the mic again so Aria can hear you.").Should().Be(1);
    }

    [Fact]
    public void Blocked_and_unusable_mic_checks_keep_their_titles()
    {
        RenderMicCheckAfter("mic-denied: The microphone is blocked for this site.")
            .Find(".interview-miccheck__title").TextContent.Should().Be("Microphone is blocked");
    }

    [Fact]
    public void An_unusable_mic_check_keeps_its_title()
    {
        RenderMicCheckAfter("mic-unavailable: Aria can’t use the microphone right now.")
            .Find(".interview-miccheck__title").TextContent.Should().Be("Microphone isn’t working");
    }

    [Fact]
    public void A_failed_retry_on_an_unusable_mic_says_it_still_is_not_working()
    {
        var cut = Render<MicBlockedHelp>(p => p.Add(x => x.Platform, "ios-chrome").Add(x => x.Unavailable, true).Add(x => x.ShowReload, true));
        cut.Find(".mic-blocked-help__still").TextContent.Should().Be(MicBlockedGuide.StillUnavailableMessage);
        cut.Markup.Should().NotContain("still blocked");

        var blocked = Render<MicBlockedHelp>(p => p.Add(x => x.Platform, "ios-chrome").Add(x => x.ShowReload, true));
        blocked.Find(".mic-blocked-help__still").TextContent.Should().Be(MicBlockedGuide.StillBlockedMessage);
    }

    [Fact]
    public void The_interview_passes_the_unusable_state_to_every_panel()
    {
        var razor = Read("src/StoryTime.Web/Components/Pages/Interview.razor");
        Count(razor, "<MicBlockedHelp ").Should().Be(3);
        Count(razor, "Platform=\"@micPlatform\" Unavailable=\"micUnavailable\" Attempts=\"micBlockedRetries\"").Should().Be(3);
    }

    [Fact]
    public void While_the_help_panel_shows_in_the_interview_the_status_names_the_problem()
    {
        var cut = RenderTypedWithBlockedMic();
        var status = cut.Find(".interview-stage-extras .interview-status").TextContent.Trim();
        status.Should().Be("Paused — microphone problem");
        cut.Markup.Should().NotContain("Paused — tap Continue talking");
    }

    [Fact]
    public void A_tap_continue_talking_prompt_is_not_repeated_by_the_status_line()
    {
        var cut = RenderSignedIn();
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "showTypeReply", true);
            Set(cut.Instance, "phase", "paused");
            Set(cut.Instance, "conversation", new ConversationDto(Guid.NewGuid(), "Seed interview", "Active", "Seed", false, null, null, null,
                [new ConversationTurnDto(1, "assistant", "Where did you grow up?", DateTimeOffset.UtcNow)]));
            Set(cut.Instance, "startError", "Tap Continue talking so Aria can hear you.");
            Set(cut.Instance, "startErrorIsMic", true);
            Rerender(cut);
        }).GetAwaiter().GetResult();

        cut.Find(".interview-stage-extras .interview-status").TextContent.Trim().Should().Be("Paused");
        cut.FindAll("button").Select(b => b.TextContent.Trim()).Should().Contain("Continue talking", "the prompt points at a button that is on screen");
    }

    [Fact]
    public void A_mic_drop_during_the_echo_gap_fails_the_listen_turn_instead_of_a_quiet_cancel()
    {
        var js = Read("src/StoryTime.Web/wwwroot/speech.js");
        var gap = js.IndexOf("if (options.requireExistingMic && !liveTracks(mediaStream).length) {", StringComparison.Ordinal);
        gap.Should().BeGreaterThan(0);
        var body = js.Substring(gap, js.IndexOf("return { cancelled: true, audioBase64: null };", gap, StringComparison.Ordinal) - gap);
        body.Should().Contain("if (micLost) {").And.Contain("micLost = false;").And.Contain("throw new Error(MIC_UNAVAILABLE_MESSAGE);");
        // The thrown mic-unavailable error is what ReportVoiceError routes to the panel.
        MicBlockedGuide.IsBlockedError("Error: mic-unavailable: Aria can’t use the microphone right now.").Should().BeTrue();
    }

    [Fact]
    public void A_voice_loop_mic_unavailable_error_opens_the_panel()
    {
        var cut = RenderTypedWithBlockedMic();
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "micBlocked", false);
            Set(cut.Instance, "startError", null);
            Call(cut.Instance, "ReportVoiceError", "Error: mic-unavailable: Aria can’t use the microphone right now. It may be turned off for this browser, or another app may be using it.");
            Rerender(cut);
        }).GetAwaiter().GetResult();
        Get<bool>(cut.Instance, "micBlocked").Should().BeTrue();
        Get<bool>(cut.Instance, "micUnavailable").Should().BeTrue();
        cut.FindAll("#interview-mic-chip-detail .mic-blocked-help").Should().ContainSingle();
    }

    // ---- 2, 3, 5. speech.js reveal and the 568x320 sheet ----

    static string RevealFn()
    {
        var js = Read("src/StoryTime.Web/wwwroot/speech.js");
        var start = js.IndexOf("window.storytimeRevealMicHelp = function storytimeRevealMicHelp(el, mode, focusSelector) {", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0);
        return js.Substring(start, js.IndexOf("window.storytimeMicPermission", start, StringComparison.Ordinal) - start);
    }

    [Fact]
    public void The_reveal_clears_every_sticky_top_bar_with_a_margin_and_never_aims_past_the_page_end()
    {
        var fn = RevealFn();
        fn.Should().Contain("const HEADER_GAP = 12;");
        fn.Should().Contain("cs.position !== \"sticky\" && cs.position !== \"fixed\"");
        fn.Should().Contain("const top = (chrome > 0 ? chrome + HEADER_GAP : 0) + PAD;");
        fn.Should().Contain("const maxY = Math.max(0, document.documentElement.scrollHeight - window.innerHeight);");
    }

    [Fact]
    public void A_retry_reveal_leaves_the_page_alone_only_while_the_whole_action_group_is_in_view()
    {
        var fn = RevealFn();
        fn.Should().Contain("const retryOnly = mode === \"retry\";");
        // Follow-up to #181 (QA note 13720): Try again being in view is not enough (a failed retry pushed Reload page and
        // Type my answers instead under the bottom nav while Try again stayed visible).
        fn.Should().NotContain("if (retryOnly && retryIn) return;\n        const rowFits");
        fn.Should().Contain("if (retryIn && (!rowFits || (a.top >= top && a.bottom <= bottom))) return focusWithin(top, bottom, retry);");
    }

    [Fact]
    public void The_sheet_smooth_scroll_stops_on_user_input()
    {
        var fn = RevealFn();
        fn.Should().Contain("stopOnUserInput(sheet);");
        fn.Should().Contain("stopOnUserInput(null);");
        fn.IndexOf("stopOnUserInput(sheet);", StringComparison.Ordinal).Should().BeLessThan(fn.IndexOf("sheet.scrollBy(", StringComparison.Ordinal));
    }

    [Fact]
    public void The_short_landscape_sheet_keeps_try_again_beside_step_1()
    {
        var css = Read("src/StoryTime.Web/wwwroot/app.css");
        var mark = css.IndexOf("/* Follow-up to #181 (QA note 13693, 568x320)", StringComparison.Ordinal);
        mark.Should().BeGreaterThan(0);
        var media = css.LastIndexOf("@media (max-width: 900px) and (max-height: 500px) {", mark, StringComparison.Ordinal);
        css.Substring(media, mark - media).Should().Contain(".panel:has(.interview-mic-chip__detail:not([hidden]))", "inside the short landscape sheet block");
        var rule = css.Substring(mark, css.IndexOf('}', mark) - mark);
        // Follow-up to #181 (QA note 13746): the sticky box is the buttons column (buttons and the "still blocked" line).
        rule.Should().Contain(".interview-mic-chip__detail > .mic-blocked-help > .mic-blocked-help__side {");
        rule.Should().Contain("position: sticky;").And.Contain("top: 0;");
        RevealFn().Should().Contain("const stickyRow = getComputedStyle(actions).position === \"sticky\" || (!!side && getComputedStyle(side).position === \"sticky\");");

        var firstFinal = css.IndexOf("@media (max-width: 359px) and (min-height: 501px) {\n    html.elder-mode .interview-live--typed form.interview-type-composer > .actions {", StringComparison.Ordinal);
        firstFinal.Should().BeGreaterThan(mark, "the two #171 blocks stay last");
    }
}

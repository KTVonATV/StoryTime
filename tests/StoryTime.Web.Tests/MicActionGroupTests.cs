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
/// Follow-up to #181 (QA note 13720, still broken at d1794cf2): after a failed Try again on a 390x844 / 393x852 iPhone the
/// "still blocked" line pushed Reload page and Type my answers instead ~85px down while Try again stayed in view, so the
/// reveal returned early, Reload page (which had focus) sat under the bottom nav and Type was fully hidden. The check is
/// now the whole action group between the sticky header and the bottom nav (or the sheet's Close), and focus moves only
/// after that scroll, and never to a covered button. Plus three small fixes: the 568x320 sheet keeps the intro's top, the
/// desktop no-mic card shows Type my answers without scrolling, and the desktop no-mic status matches its state.
/// Layout numbers come from the local replica described in the MR; these tests pin the logic and the markup it relies on.
/// </summary>
public class MicActionGroupTests : BunitContext
{
    static readonly string Root = FindRoot();
    static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "StoryTime.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }
    static string Read(string rel) => File.ReadAllText(Path.Combine(Root, rel)).Replace("\r\n", "\n");

    public MicActionGroupTests()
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

    static void Rerender(IRenderedComponent<Interview> cut) =>
        typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(cut.Instance, null);

    IRenderedComponent<Interview> RenderSignedIn()
    {
        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "test@storytime.local", "Test", Guid.NewGuid(), Roles: ["User"])).GetAwaiter().GetResult();
        return Render<Interview>();
    }

    static ConversationDto SeedConversation() =>
        new(Guid.NewGuid(), "Seed interview", "Active", "Seed", false, null, null, null,
            [new ConversationTurnDto(1, "assistant", "Where did you grow up?", DateTimeOffset.UtcNow)]);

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

    static string MediaBlock(string css, string head, string marker)
    {
        var from = 0;
        while (true)
        {
            var i = css.IndexOf(head + " {", from, StringComparison.Ordinal);
            if (i < 0) throw new InvalidOperationException($"No {head} block contains {marker}");
            var depth = 0;
            for (var k = css.IndexOf('{', i); k < css.Length; k++)
            {
                if (css[k] == '{') depth++;
                else if (css[k] == '}' && --depth == 0)
                {
                    var block = css.Substring(i, k - i + 1);
                    if (block.Contains(marker, StringComparison.Ordinal)) return block;
                    from = k;
                    break;
                }
            }
            if (from <= i) from = i + head.Length;
        }
    }

    // ---- 1. the whole action group, then focus ----

    [Fact]
    public void The_page_reveal_measures_the_whole_action_group_against_the_header_and_the_bottom_nav()
    {
        var fn = RevealFn();
        // The group row is the target when it fits; Try again alone only when the row is taller than the free area.
        fn.Should().Contain("const actions = root.querySelector(\".mic-blocked-help__actions\") || root.querySelector(\".interview-phone__actions\") || retry;");
        fn.Should().Contain("const rowFits = a.height <= bottom - top;");
        fn.Should().Contain("const target = rowFits ? a : r;");
        // The free area is under every sticky top bar and above the bottom nav.
        fn.Should().Contain("const top = (chrome > 0 ? chrome + HEADER_GAP : 0) + PAD;");
        fn.Should().Contain("const nav = document.querySelector(\".mobile-bottom-nav\");");
        fn.Should().Contain("Math.min(window.innerHeight, nav.getBoundingClientRect().top)");
        // Try again being in view no longer ends the check (QA note 13720): the group has to be, too.
        fn.Should().Contain("if (retryIn && (!rowFits || (a.top >= top && a.bottom <= bottom))) return focusWithin(top, bottom, retry);");
        fn.Should().NotContain("if (retryOnly && retryIn) return;\n        const rowFits");
    }

    [Fact]
    public void The_sheet_reveal_puts_the_whole_action_group_above_the_pinned_close_button()
    {
        var fn = RevealFn();
        fn.Should().Contain("const bottom = (cr && cr.top > sr.top ? cr.top : sr.bottom) - PAD;");
        fn.Should().Contain("if (retryIn && a.top >= top && a.bottom <= bottom) return focusWithin(top, bottom, retry);");
        // The group first (the row's bottom), Try again always kept in view; step 1's top no longer wins over the row.
        fn.Should().Contain("dy = Math.max(r.bottom - bottom, a.bottom - bottom);");
        fn.Should().Contain("if (r.top - dy < top) dy = r.top - top;");
        fn.Should().NotContain("const rowDy = Math.min(a.bottom - bottom, s1 ? s1.top - top : Infinity);");
    }

    [Fact]
    public void Focus_moves_only_after_the_scroll_and_never_to_a_covered_button()
    {
        var fn = RevealFn();
        // Asked to focus: the scroll is instant, so there is no frame with the focused button under the nav.
        fn.Should().Contain("const behavior = reduce || focusSelector ? \"auto\" : \"smooth\";");
        // The page scroll is issued before focusWithin runs, and the sheet scroll before its focusWithin.
        fn.IndexOf("window.scrollBy({ top: dy, left: 0, behavior });", StringComparison.Ordinal)
            .Should().BeLessThan(fn.LastIndexOf("focusWithin(top, bottom, retry);", StringComparison.Ordinal));
        fn.IndexOf("sheet.scrollBy({ top: dy, left: 0, behavior });", StringComparison.Ordinal)
            .Should().BeLessThan(fn.IndexOf("return focusWithin(top, bottom, retry);", fn.IndexOf("sheet.scrollBy(", StringComparison.Ordinal), StringComparison.Ordinal));
        // Focus lands on the requested button only when it is inside the free area; otherwise Try again (if it is), else nothing.
        fn.Should().Contain("return b.top >= top - 1 && b.bottom <= bottom + 1;");
        fn.Should().Contain("const target = inside(want) ? want : inside(retry) ? retry : null;");
        fn.Should().Contain("target.focus({ preventScroll: true })");
        // Every exit of the page and sheet paths goes through focusWithin, so an already-visible group still gets its focus.
        Count(fn, "return focusWithin(top, bottom, retry);").Should().BeGreaterThanOrEqualTo(7);
    }

    [Fact]
    public void The_panel_no_longer_focuses_reload_before_the_scroll()
    {
        var razor = Read("src/StoryTime.Web/Components/Shared/MicBlockedHelp.razor");
        razor.Should().NotContain("FocusAsync").And.NotContain("@ref=\"reloadButton\"");
        razor.Should().Contain("var focusSelector = focusReload ? \".mic-blocked-help__reload\" : null;");
        razor.Should().Contain("\"storytimeRevealMicHelp\", root, null, focusSelector");
        razor.Should().Contain("\"storytimeRevealMicHelp\", root, \"retry\", focusSelector");
    }

    [Fact]
    public void A_failed_retry_hands_speech_js_the_reload_selector_in_the_same_call_as_the_scroll()
    {
        var cut = Render<MicBlockedHelp>(p => p.Add(x => x.Platform, "ios-chrome"));
        var first = JSInterop.Invocations.Single(i => i.Identifier == "storytimeRevealMicHelp");
        first.Arguments.Should().HaveCount(3);
        first.Arguments[1].Should().BeNull();
        first.Arguments[2].Should().BeNull("nothing to focus on first open");

        cut.Render(p => p.Add(x => x.Platform, "ios-chrome").Add(x => x.ShowReload, true).Add(x => x.Attempts, 1));

        var second = JSInterop.Invocations.Last(i => i.Identifier == "storytimeRevealMicHelp");
        second.Arguments[1].Should().Be("retry");
        second.Arguments[2].Should().Be(".mic-blocked-help__reload");
        cut.Find(".mic-blocked-help__actions").Children.Select(c => c.TextContent.Trim())
            .Should().Equal("Try again", "Reload page")
            .And.NotContain("Type my answers instead", "this copy has no Type button (the sheet)");
    }

    [Fact]
    public void The_mic_check_group_holds_try_again_reload_and_type_in_one_row_the_reveal_measures()
    {
        var cut = RenderMicCheckAfter("mic-denied: The microphone is blocked for this site.");
        cut.Find("button.mic-blocked-help__retry").Click();
        cut.WaitForAssertion(() => cut.Find(".interview-miccheck .mic-blocked-help__reload"));

        var group = cut.Find(".interview-miccheck .mic-blocked-help__actions");
        group.Children.Select(c => c.TextContent.Trim()).Should().Equal("Try again", "Reload page", "Type my answers instead");
        // The still-blocked line shares a box with the group (QA note 13746) and still shows first in the panel (order: -1,
        // the box itself has no layout here), so it is what pushes the group down.
        var still = cut.Find(".interview-miccheck .mic-blocked-help > .mic-blocked-help__side > .mic-blocked-help__still");
        still.PreviousElementSibling!.ClassList.Should().Contain("mic-blocked-help__actions");
        var reveals = JSInterop.Invocations.Where(i => i.Identifier == "storytimeRevealMicHelp").ToList();
        reveals.Last().Arguments[2].Should().Be(".mic-blocked-help__reload");
    }

    // ---- minor 1: the 568x320 sheet keeps the intro's top ----

    [Fact]
    public void The_short_landscape_sheet_scroll_keeps_the_intro_top_while_step_1_still_starts_in_view()
    {
        var fn = RevealFn();
        fn.Should().Contain("const INTRO_EDGE = 2;").And.Contain("const INTRO_STEP_PEEK = 44;");
        fn.Should().Contain("const intro = sheet.querySelector(\".interview-mic-chip__text\");");
        fn.Should().Contain("const keep = Math.max(0, intro.getBoundingClientRect().top - (sr.top + INTRO_EDGE));");
        fn.Should().Contain("if (keep < dy && s1.top - keep <= sb - INTRO_STEP_PEEK) dy = keep;");
        // After a failed retry the pinned group is in view and the sheet keeps its place (no second scroll).
        fn.Should().Contain("if (retryOnly && retryIn) return focusWithin(top, bottom, retry);");
    }

    [Fact]
    public void The_short_landscape_sheet_gives_the_text_column_the_width()
    {
        var css = Read("src/StoryTime.Web/wwwroot/app.css");
        var block = MediaBlock(css, "@media (max-width: 900px) and (max-height: 500px)", ".panel:has(.interview-mic-chip__detail:not([hidden]))");
        block.Should().Contain("grid-template-columns: minmax(0, 1fr) minmax(9rem, 11rem);");
        block.Should().NotContain("minmax(11rem, 16rem)", "the buttons column was 16rem wide and squeezed the intro and step 1");
        // The two #171 blocks stay last.
        var mine = css.IndexOf("minmax(9rem, 11rem)", StringComparison.Ordinal);
        var firstFinal = css.IndexOf("@media (max-width: 359px) and (min-height: 501px) {\n    html.elder-mode .interview-live--typed form.interview-type-composer > .actions {", StringComparison.Ordinal);
        var lastFinal = css.IndexOf("@media (max-width: 359px) and (min-height: 501px) and (max-height: 640px) {", StringComparison.Ordinal);
        firstFinal.Should().BeGreaterThan(mine);
        lastFinal.Should().BeGreaterThan(firstFinal);
        css.IndexOf("@media (max-width: 359px)", lastFinal + 10, StringComparison.Ordinal).Should().Be(-1, "nothing after the last #171 block opens another 359px block");
    }

    // ---- minor 2: desktop no-mic, Type my answers without scrolling ----

    [Fact]
    public void A_desktop_with_no_microphone_hides_the_idle_level_meter_so_type_my_answers_is_in_view()
    {
        var css = Read("src/StoryTime.Web/wwwroot/app.css");
        var block = MediaBlock(css, "@media (min-width: 901px)", ".interview-meter");
        block.Should().Contain(".interview-phone:has(> .interview-miccheck.is-bad):not(:has(.mic-blocked-help)) > .interview-meter {");
        block.Should().Contain("display: none;");
        block.Should().NotContain(":has(> .interview-miccheck.is-bad:not(:has(", "a :has() inside :has() is invalid CSS and drops the whole rule");
    }

    [Fact]
    public void The_no_mic_card_has_the_markup_shape_the_meter_rule_needs()
    {
        var cut = RenderMicCheckAfter("NotFoundError: Requested device not found");

        var phone = cut.Find(".interview-phone");
        var kids = phone.Children.ToList();
        var card = kids.Single(c => c.ClassList.Contains("interview-miccheck"));
        card.ClassList.Should().Contain("is-bad");
        var meter = kids.Single(c => c.ClassList.Contains("interview-meter"));
        kids.IndexOf(meter).Should().BeLessThan(kids.IndexOf(card), "the meter is a direct child of the phone card, before it");
        card.QuerySelectorAll(".mic-blocked-help").Should().BeEmpty("no recovery panel for a missing mic");
        card.QuerySelector(".interview-miccheck__title")!.TextContent.Should().Be("No microphone found");
        card.QuerySelectorAll(".interview-phone__actions button").Select(b => b.TextContent.Trim())
            .Should().Equal("Try the mic again", "Type my answers");
    }

    [Fact]
    public void A_blocked_mic_keeps_its_meter_rule_off_because_the_recovery_panel_is_inside_the_card()
    {
        var cut = RenderMicCheckAfter("mic-denied: The microphone is blocked for this site.");
        var card = cut.Find(".interview-phone > .interview-miccheck.is-bad");
        card.QuerySelectorAll(".mic-blocked-help").Should().ContainSingle("the rule's :not(:has(.mic-blocked-help)) skips this state");
    }

    // ---- minor 3: desktop no-mic status in the interview ----

    IRenderedComponent<Interview> RenderPausedAfterNoMic()
    {
        JSInterop.SetupVoid("storytimeAcquireMic").SetException(new JSException("NotFoundError: Requested device not found"));
        var cut = RenderSignedIn();
        var acquire = typeof(Interview).GetMethod("AcquireMicrophoneAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        cut.InvokeAsync(async () =>
        {
            Set(cut.Instance, "showTypeReply", true);
            Set(cut.Instance, "conversation", SeedConversation());
            Set(cut.Instance, "phase", "paused");
            (await (Task<bool>)acquire.Invoke(cut.Instance, [true])!).Should().BeFalse();
            Rerender(cut);
        }).GetAwaiter().GetResult();
        return cut;
    }

    [Fact]
    public void With_no_microphone_the_paused_status_matches_the_no_microphone_found_state()
    {
        var cut = RenderPausedAfterNoMic();

        cut.Find(".interview-stage-extras > p.error").TextContent.Should().Contain("No microphone was found on this device");
        cut.Find(".interview-stage-extras .interview-status").TextContent.Trim().Should().Be("Paused — no microphone found");
        cut.Markup.Should().NotContain("Paused — tap Continue talking");
    }

    [Fact]
    public void The_no_microphone_status_also_follows_the_sentence_when_the_raw_error_is_gone()
    {
        var cut = RenderSignedIn();
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "showTypeReply", true);
            Set(cut.Instance, "conversation", SeedConversation());
            Set(cut.Instance, "phase", "paused");
            Set(cut.Instance, "startError", "No microphone was found on this device. Plug one in, or type your reply.");
            Set(cut.Instance, "startErrorIsMic", true);
            Rerender(cut);
        }).GetAwaiter().GetResult();

        cut.Find(".interview-stage-extras .interview-status").TextContent.Trim().Should().Be("Paused — no microphone found");
    }

    [Fact]
    public void Other_paused_states_keep_their_status()
    {
        // No mic problem at all: the plain paused line stays.
        var plain = RenderSignedIn();
        plain.InvokeAsync(() =>
        {
            Set(plain.Instance, "showTypeReply", true);
            Set(plain.Instance, "conversation", SeedConversation());
            Set(plain.Instance, "phase", "paused");
            Rerender(plain);
        }).GetAwaiter().GetResult();
        plain.Find(".interview-stage-extras .interview-status").TextContent.Trim().Should().Be("Paused — tap Continue talking when you’re ready");

        // A blocked mic keeps "Paused — microphone problem" (the recovery panel is up).
        var blocked = RenderSignedIn();
        blocked.InvokeAsync(() =>
        {
            Set(blocked.Instance, "showTypeReply", true);
            Set(blocked.Instance, "conversation", SeedConversation());
            Set(blocked.Instance, "phase", "paused");
            Set(blocked.Instance, "startError", MicBlockedGuide.BlockedMessage);
            Set(blocked.Instance, "startErrorIsMic", true);
            Set(blocked.Instance, "micBlocked", true);
            Rerender(blocked);
        }).GetAwaiter().GetResult();
        blocked.Find(".interview-stage-extras .interview-status").TextContent.Trim().Should().Be("Paused — microphone problem");
    }

    static int Count(string text, string needle)
    {
        var n = 0;
        for (var i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal)) n++;
        return n;
    }
}

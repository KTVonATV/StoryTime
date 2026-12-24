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
/// Follow-up to #181 (QA UX notes, note 13675): three polish fixes on the blocked-mic recovery panel.
/// 1. The blocked sentence showed twice on the mic-check screen (status banner and card). The banner now says
///    "Mic check paused"; the sentence is the card's one role="alert" paragraph.
/// 2. With elder mode on, phones left Try again below the fold. When the panel first appears (or the #167 sheet opens),
///    speech.js storytimeRevealMicHelp brings Try again into view (smooth, instant under reduced motion).
/// 3. The #167 sheet on short landscape phones (844x390) was about 220px tall and scrolled inside. It is now sized to the
///    screen and laid out in two columns, so step 1 and Try again show together. Layout is measured in the offline
///    replica (see the MR); these tests pin the markup, the script contract and the CSS.
/// </summary>
public class MicBlockedPolishTests : BunitContext
{
    static readonly string Root = FindRoot();
    static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "StoryTime.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }
    static string Read(string rel) => File.ReadAllText(Path.Combine(Root, rel)).Replace("\r\n", "\n");

    public MicBlockedPolishTests()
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

    IRenderedComponent<Interview> RenderTypedWithBlockedMic()
    {
        var cut = RenderSignedIn();
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "showTypeReply", true);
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

    // ---- 1. the sentence shows once ----

    [Fact]
    public void A_blocked_mic_check_says_the_sentence_once_and_announces_it_once()
    {
        var cut = RenderMicCheckAfter("mic-denied: The microphone is blocked for this site.");

        Count(cut.Markup, "The microphone is blocked for this site, so Aria").Should().Be(1, "banner and card used to repeat it");
        cut.Find(".interview-stage-extras .interview-status").TextContent.Trim().Should().Be("Mic check paused");
        var alerts = cut.FindAll("[role=alert]");
        alerts.Should().ContainSingle();
        alerts[0].TextContent.Should().Be(MicBlockedGuide.BlockedMessage);
        cut.FindAll(".interview-status [role=alert], .interview-status[role=alert], .interview-status[aria-live=assertive]").Should().BeEmpty();
        cut.Find(".interview-miccheck__title").TextContent.Should().Be("Microphone is blocked");
    }

    [Fact]
    public void An_unusable_mic_check_also_says_its_sentence_once()
    {
        var cut = RenderMicCheckAfter("mic-unavailable: Aria can’t use the microphone right now.");

        Count(cut.Markup, "Aria can’t use the microphone right now. It may be turned off").Should().Be(1);
        cut.Find(".interview-stage-extras .interview-status").TextContent.Trim().Should().Be("Mic check paused");
        cut.FindAll("[role=alert]").Should().ContainSingle();
    }

    [Fact]
    public void Other_mic_check_states_keep_their_status_line()
    {
        var cut = RenderSignedIn();
        // Before any check: the page is not in the mic check at all, so no mic-check wording leaks into the status.
        cut.Markup.Should().NotContain("Mic check paused");
    }

    // ---- 2. Try again is brought into view ----

    [Fact]
    public void The_help_panel_asks_speech_js_to_reveal_it_once_when_it_first_appears()
    {
        var cut = Render<MicBlockedHelp>(p => p.Add(x => x.Platform, "ios-chrome"));
        JSInterop.Invocations.Count(i => i.Identifier == "storytimeRevealMicHelp").Should().Be(1);

        cut.Render(p => p.Add(x => x.ShowReload, true));
        // Reload page appearing asks speech.js to focus it. That call only scrolls when the action group is out of view
        // (QA note 13720); a plain re-render asks for nothing more.
        var calls = JSInterop.Invocations.Where(i => i.Identifier == "storytimeRevealMicHelp").ToList();
        calls.Should().HaveCount(2);
        calls[1].Arguments[1].Should().Be("retry");
        calls[1].Arguments[2].Should().Be(".mic-blocked-help__reload");
        cut.Render(p => p.Add(x => x.ShowReload, true).Add(x => x.Busy, true));
        JSInterop.Invocations.Count(i => i.Identifier == "storytimeRevealMicHelp").Should().Be(2, "a re-render must not scroll the page again");
    }

    [Fact]
    public void The_sheet_copy_does_not_reveal_itself_and_the_sheet_reveals_the_panel_when_it_opens()
    {
        var cut = RenderTypedWithBlockedMic();
        var inSheet = cut.Find("#interview-mic-chip-detail .mic-blocked-help");
        inSheet.Should().NotBeNull();
        var before = JSInterop.Invocations.Count(i => i.Identifier == "storytimeRevealMicHelp");

        cut.Find("button.interview-mic-chip").Click();

        cut.WaitForAssertion(() => JSInterop.Invocations.Count(i => i.Identifier == "storytimeRevealMicHelp").Should().Be(before + 1));
        var last = JSInterop.Invocations.Last(i => i.Identifier == "storytimeRevealMicHelp");
        last.Arguments.Should().ContainSingle("the sheet panel element");
    }

    [Fact]
    public void RevealOnShow_false_keeps_the_help_quiet()
    {
        Render<MicBlockedHelp>(p => p.Add(x => x.Platform, "ios-chrome").Add(x => x.RevealOnShow, false));
        JSInterop.Invocations.Count(i => i.Identifier == "storytimeRevealMicHelp").Should().Be(0);
    }

    [Fact]
    public void Speech_js_reveal_honours_reduced_motion_and_never_fights_the_user()
    {
        var js = Read("src/StoryTime.Web/wwwroot/speech.js");
        var start = js.IndexOf("window.storytimeRevealMicHelp = function storytimeRevealMicHelp(el, mode, focusSelector) {", StringComparison.Ordinal);
        start.Should().BeGreaterThan(0);
        var fn = js.Substring(start, js.IndexOf("window.storytimeMicPermission", start, StringComparison.Ordinal) - start);
        fn.Should().Contain("prefers-reduced-motion: reduce");
        fn.Should().Contain("const behavior = reduce || focusSelector ? \"auto\" : \"smooth\";");
        // A wheel, touch, pointer, mouse or key press stops a smooth scroll that is running (page and sheet: QA note 13693).
        fn.Should().Contain("[\"wheel\", \"touchstart\", \"pointerdown\", \"mousedown\", \"keydown\"]");
        fn.Should().Contain("window.scrollTo({ top: window.scrollY, left: 0, behavior: \"auto\" })");
        fn.Should().Contain("scroller.scrollTo({ top: scroller.scrollTop, left: 0, behavior: \"auto\" })");
        // Nothing moves when Try again is already in view; hidden copies (display: none, closed sheet) are skipped.
        fn.Should().Contain("if (!contents && !shown(root)) return;");
        fn.Should().Contain("if (!shown(retry)) return;");
        // Clears the sticky header (with a margin) and the bottom nav on the page, and the pinned Close button in the sheet.
        fn.Should().Contain("\".rail, ").And.Contain("document.querySelector(\".mobile-bottom-nav\")");
        fn.Should().Contain(".interview-mic-chip__close");
        fn.Should().Contain(".mic-blocked-help__retry").And.Contain(".mic-blocked-help__actions");
    }

    // ---- 3. the short landscape sheet ----

    static string MediaBlock(string css, string head, string marker)
    {
        var from = 0;
        while (true)
        {
            var i = css.IndexOf(head + " {", from, StringComparison.Ordinal);
            if (i < 0) throw new InvalidOperationException($"No {head} block contains {marker}");
            var depth = 0;
            var j = css.IndexOf('{', i);
            for (var k = j; k < css.Length; k++)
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

    static string Rule(string block, string selector)
    {
        var i = block.IndexOf(selector + " {", StringComparison.Ordinal);
        i.Should().BeGreaterThanOrEqualTo(0, $"rule {selector}");
        return block.Substring(i, block.IndexOf('}', i) - i + 1);
    }

    [Fact]
    public void The_short_landscape_sheet_is_sized_to_the_screen_and_laid_out_in_two_columns()
    {
        var css = Read("src/StoryTime.Web/wwwroot/app.css");
        var block = MediaBlock(css, "@media (max-width: 900px) and (max-height: 500px)", ".panel:has(.interview-mic-chip__detail:not([hidden]))");

        // The rise animation's fill leaves a transform that made .panel the containing block (the sheet was ~220px tall).
        Rule(block, ".panel:has(.interview-mic-chip__detail:not([hidden]))").Should().Contain("animation-fill-mode: backwards;");

        var sheet = Rule(block, ".interview-mic-chip__detail");
        sheet.Should().Contain("z-index: 60;", "above the header (40) and the bottom nav (35)");
        sheet.Should().Contain("env(safe-area-inset-top").And.Contain("env(safe-area-inset-bottom");
        sheet.Should().Contain("max-height: calc(100vh - 1rem").And.Contain("max-height: calc(100dvh - 1rem");
        sheet.IndexOf("100vh", StringComparison.Ordinal).Should().BeLessThan(sheet.IndexOf("100dvh", StringComparison.Ordinal), "dvh comes last, vh is the fallback");

        // The grid must not beat [hidden]: a closed sheet stays display: none.
        Rule(block, ".interview-mic-chip__detail:not([hidden]):has(> .mic-blocked-help)").Should().Contain("display: grid;").And.Contain("grid-template-columns");
        block.Should().NotContain(".interview-mic-chip__detail:has(> .mic-blocked-help) {\n        display: grid");
        Rule(block, ".interview-mic-chip__detail > .mic-blocked-help").Should().Contain("display: contents;");
        // Follow-up to #181 (QA note 13746): the buttons column is the shared box of the buttons and the "still blocked" line.
        var side = Rule(block, ".interview-mic-chip__detail > .mic-blocked-help > .mic-blocked-help__side");
        side.Should().Contain("grid-column: 2;").And.Contain("flex-direction: column;").And.Contain("align-items: stretch;");
        Rule(block, ".interview-mic-chip__detail > .mic-blocked-help > .mic-blocked-help__side > .mic-blocked-help__actions")
            .Should().Contain("flex-direction: column;").And.Contain("align-items: stretch;");
        Rule(block, ".interview-mic-chip__detail:has(> .mic-blocked-help) > .interview-mic-chip__close").Should().Contain("grid-column: 2;");
    }

    [Fact]
    public void The_polish_css_sits_above_the_final_171_blocks_which_stay_last()
    {
        var css = Read("src/StoryTime.Web/wwwroot/app.css");
        var mine = css.IndexOf("/* Follow-up to #181 (QA note 13675, item 3)", StringComparison.Ordinal);
        mine.Should().BeGreaterThan(0);
        var firstFinal = css.IndexOf("@media (max-width: 359px) and (min-height: 501px) {\n    html.elder-mode .interview-live--typed form.interview-type-composer > .actions {", StringComparison.Ordinal);
        var lastFinal = css.IndexOf("@media (max-width: 359px) and (min-height: 501px) and (max-height: 640px) {", StringComparison.Ordinal);
        firstFinal.Should().BeGreaterThan(mine);
        lastFinal.Should().BeGreaterThan(firstFinal);
        css.IndexOf("@media (max-width: 359px)", lastFinal + 10, StringComparison.Ordinal).Should().Be(-1, "the two 171 blocks are the last 359px blocks");
        css.TrimEnd().Should().EndWith("}");
        css.Substring(lastFinal).Count(c => c == '{').Should().Be(css.Substring(lastFinal).Count(c => c == '}'));
        (css.Count(c => c == '{') - css.Count(c => c == '}')).Should().Be(0);
    }
}

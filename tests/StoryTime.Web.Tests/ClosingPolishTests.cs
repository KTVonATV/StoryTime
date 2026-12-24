using FluentAssertions;
using Xunit;

namespace StoryTime.Web.Tests;

/// <summary>
/// For #170 (QA nits on #166). Source checks for the CSS / JS / comment parts; the markup parts are bUnit tests in
/// InterviewQuestionLimitTests. Layout is measured in offline replicas, not here.
/// </summary>
public class ClosingPolishTests
{
    static string Razor() => File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));
    static string Css() => File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));
    static string Speech() => File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "speech.js"));

    static string Block(string text, string start)
    {
        var i = text.IndexOf(start, StringComparison.Ordinal);
        i.Should().BeGreaterThan(-1, start);
        var j = text.IndexOf("\n}\n", i, StringComparison.Ordinal);
        return text[i..(j + 3)];
    }

    [Fact]
    public void The_busy_Send_label_is_nowrap_in_the_portrait_composer_and_the_column_may_grow()
    {
        var block = Block(Css(), "/* For #170 (QA on #166): while the closing reply");
        block.Should().Contain("@media (max-width: 900px) and (min-height: 501px) {", "portrait only; landscape keeps its row");
        block.Should().Contain(".actions > .btn[type=\"submit\"]:disabled {").And.Contain("white-space: nowrap;").And.Contain("overflow-wrap: normal;");
        block.Should().Contain(".actions:has(> .btn[type=\"submit\"]:disabled) {").And.Contain("max-width: none;");
    }

    [Fact]
    public void The_interview_complete_notice_has_visual_weight()
    {
        var css = Css();
        var i = css.IndexOf(".interview-complete-notice {", StringComparison.Ordinal);
        i.Should().BeGreaterThan(-1);
        var rule = css[i..(css.IndexOf('}', i) + 1)];
        rule.Should().Contain("font-weight: 600;").And.Contain("border: 1px solid var(--line);")
            .And.Contain("background: var(--surface);").And.Contain("border-radius: var(--radius-sm);");
        Razor().Should().Contain("<p class=\"interview-complete-notice\" role=\"status\">@AriaInterviewPrompt.CompleteNotice</p>");
    }

    [Fact]
    public void The_landscape_voice_photo_is_capped_to_the_viewport_and_brought_into_view_once_when_the_phone_turns()
    {
        var css = Css();
        var block = Block(css, "/* For #170 (QA on #161/!110): in the landscape voice view");
        block.Should().Contain("@media (max-width: 900px) and (max-height: 500px) {");
        block.Should().Contain(".interview-live:not(.interview-live--typed) .interview-photo img,");
        // Follow-up to #170 (QA note 13361): room for the sticky header (top) and the bottom nav (bottom) plus the caption.
        block.Should().Contain("max-height: min(22rem, calc(100vh - 10rem - env(safe-area-inset-top, 0px) - env(safe-area-inset-bottom, 0px)));");
        block.Should().Contain("scroll-margin-top: calc(3.25rem + env(safe-area-inset-top, 0px));");
        block.Should().Contain("scroll-margin-bottom: calc(3.5rem + env(safe-area-inset-bottom, 0px));");

        var js = Speech();
        // Review note 13301: a real landscape turn only, so a portrait phone that only gets shorter (keyboard) does not scroll.
        js.Should().Contain("window.matchMedia(\"(max-width: 900px) and (max-height: 500px) and (orientation: landscape)\")");
        js.Should().Contain("mq.matches && window.innerWidth > window.innerHeight");
        js.Should().Contain(".interview-live:not(.interview-live--typed) .interview-photo");
        js.Should().Contain("const turned = now && !wasLandscape;", "only when the viewport turns landscape, not on every resize");

        // Follow-up to #170 (QA note 13361): "already visible" is between the sticky header's bottom and the nav's top.
        js.Should().Contain("document.querySelector(\".rail\")", "the sticky site header");
        js.Should().Contain("hs.position === \"sticky\"");
        js.Should().Contain("nav.getBoundingClientRect().top", "the photo counts as visible only above the fixed bottom nav");
        js.Should().Contain("if (r.top >= headerBottom && r.bottom <= navTop) return;");
        js.Should().Contain("window.scrollBy({ top: dy, left: 0, behavior: \"auto\" });");
        js.Should().NotContain("fig.scrollIntoView({ behavior: \"auto\", block: \"nearest\" })", "nearest knew only the viewport edges, so the photo top stayed under the header");
    }

    [Fact]
    public void The_finish_card_scroll_clears_the_sticky_header_and_the_bottom_nav()
    {
        var js = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "finish-card.js"));
        var i = js.IndexOf("window.storytimeScrollFinishCardIntoView = () => {", StringComparison.Ordinal);
        i.Should().BeGreaterThan(0);
        var fn = js[i..];
        fn.Should().Contain("chromeEdges()").And.Contain("window.scrollBy({ top: dy, left: 0, behavior: reduce ? \"auto\" : \"smooth\" })");
        fn.Should().NotContain("scrollIntoView", "block: nearest ignored the bottom nav, so Save what we have landed behind it");
        var edges = js[js.IndexOf("function chromeEdges()", StringComparison.Ordinal)..i];
        edges.Should().Contain("(max-width: 900px)", "desktop has a sidebar, not a top bar").And.Contain(".rail").And.Contain(".mobile-bottom-nav")
            .And.Contain("nav.getBoundingClientRect().top");
    }

    [Fact]
    public void The_pause_before_the_finish_card_says_who_decided_it()
    {
        var razor = Razor();
        var i = razor.IndexOf("TimeSpan ClosingNoticeDelay()", StringComparison.Ordinal);
        i.Should().BeGreaterThan(0);
        var comment = razor[(i - 400)..i];
        comment.Should().Contain("Chief of Staff decided this pause");
    }

    [Fact]
    public void Continue_talking_is_hidden_in_both_places_once_the_interview_is_complete()
    {
        var razor = Razor();
        razor.Should().Contain("else if (phase != \"reviewing\" && !interviewComplete)");
        razor.Should().Contain("else if (phase == \"paused\" && !interviewComplete)");
    }

    [Fact]
    public void Hide_is_not_rendered_once_the_interview_is_complete_and_a_stale_tap_changes_nothing()
    {
        var razor = Razor();
        // Follow-up to #170 (QA note 13361, Chief of Staff): like Continue talking, not offered during the closing.
        razor.Should().Contain("@if ((micSessionLive || voiceLoopActive) && !interviewComplete)");
        var i = razor.IndexOf("async Task HideKeyboardAsync()", StringComparison.Ordinal);
        i.Should().BeGreaterThan(0);
        var body = razor[i..razor.IndexOf("\n    }", i, StringComparison.Ordinal)];
        var guard = body.IndexOf("if (interviewComplete) return;", StringComparison.Ordinal);
        var hide = body.IndexOf("showTypeReply = false;", StringComparison.Ordinal);
        var resume = body.IndexOf("await ResumeVoice();", StringComparison.Ordinal);
        guard.Should().BeGreaterThan(0);
        hide.Should().BeGreaterThan(guard, "a stale tap must not switch to the voice layout either");
        resume.Should().BeGreaterThan(guard, "the guard comes before ResumeVoice");
    }
}

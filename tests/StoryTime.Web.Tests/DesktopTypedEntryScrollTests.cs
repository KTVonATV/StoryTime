using FluentAssertions;

namespace StoryTime.Web.Tests;

/// <summary>
/// #180 (QA note 13625 on #179): at 1280x800 with elder mode on, "Type my answers" sits below the fold on the
/// mic-check screen, so the page is scrolled down to tap it (scrollY 254). Switching to typed mode kept that scroll
/// and the "Aria · Seed interview" title row stayed cut off at the top (stage top -29.9) through every reply.
/// The script is a source check (like DesktopTypedNoPageScrollTests); the behavior was measured in headless Chrome
/// against the test site with the branch speech.js served in place of main's (see the MR).
/// </summary>
public class DesktopTypedEntryScrollTests
{
    static string Speech() => File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "speech.js"));

    static string Slice(string s, string from, string to)
    {
        var i = s.IndexOf(from, StringComparison.Ordinal);
        i.Should().BeGreaterThanOrEqualTo(0, $"'{from}' should exist");
        var j = s.IndexOf(to, i + from.Length, StringComparison.Ordinal);
        j.Should().BeGreaterThan(i, $"'{to}' should follow '{from}'");
        return s[i..j];
    }

    [Fact]
    public void The_first_typed_reveal_puts_a_fitting_desktop_page_back_at_the_top()
    {
        var js = Speech();
        var reveal = Slice(js, "window.storytimeRevealTypedComposer = (afterTurn) => {", "if (typedPhoneLayout()) {");
        // Only the first reveal (the composer just appeared), never a follow-up turn.
        reveal.Should().Contain("if (!afterTurn) resetDesktopTypedEntryScroll(composer);");
        var reset = Slice(js, "function resetDesktopTypedEntryScroll(composer) {", "window.storytimeRevealTypedComposer");
        reset.Should().Contain("!typedChatLayout()").And.Contain("desktopTypedStageFitsFromTop(composer)");
        reset.Should().Contain("window.scrollTo({ top: 0, left: 0, behavior: \"auto\" })");
        // The reset is marked as our own scroll so the follow state is not read as the user scrolling up.
        reset.Should().Contain("markProgrammatic();");
    }

    [Fact]
    public void The_entry_reset_only_runs_on_the_desktop_two_column_layout_when_the_stage_fits_from_the_top()
    {
        var js = Speech();
        var fits = Slice(js, "function desktopTypedStageFitsFromTop(composer) {", "function resetDesktopTypedEntryScroll");
        // >= 1024px: phones and the stacked 901-1023px layout keep revealing the composer as before.
        fits.Should().Contain("matchMedia(\"(min-width: 1024px)\")");
        // Measured as if the page were at the top: the stage top is on screen and Send ends above the bottom edge.
        fits.Should().Contain("stage.getBoundingClientRect().top + y");
        fits.Should().Contain("send.getBoundingClientRect().bottom + y");
        fits.Should().Contain("stageTopAtTop >= 0 && sendBottomAtTop <= window.innerHeight - GAP");
        // It only reads the layout.
        fits.Should().NotContain("scrollTo").And.NotContain("scrollBy").And.NotContain("scrollIntoView");
    }

    [Fact]
    public void The_179_reply_guard_and_the_164_pill_are_untouched()
    {
        var js = Speech();
        js.Should().Contain("window.storytimeDesktopComposerInView = () => !isPhone() && typedChatLayout() && composerInView();");
        js.Should().Contain("if (id === \"interview-chat\" && window.storytimeDesktopComposerInView && window.storytimeDesktopComposerInView()) return;");
        Slice(js, "function showLatestFromPill() {", "document.addEventListener(\"click\"")
            .Should().Contain("chat.scrollTo").And.Contain("preventScroll: true").And.NotContain("scrollIntoView");
        // Phones still reveal the composer under the HUD.
        js.Should().Contain("liftComposerAboveNav(composer);");
    }
}

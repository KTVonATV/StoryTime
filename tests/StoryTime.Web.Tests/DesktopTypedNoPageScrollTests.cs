using FluentAssertions;

namespace StoryTime.Web.Tests;

/// <summary>
/// #179 (QA on #165/#178): at 1280x800 the two-column desktop typed interview already shows the title row, the
/// transcript, the composer and "I'm done / Save for later" at scrollY 0, yet after every reply the page scrolled
/// itself down (scrollY 409 with elder mode on, 205-279 off) because Interview.razor's ScrollChatAsync fell
/// through to storytimeScrollToId("interview-chat"), which scrolls the transcript box to the top of the screen.
/// The script and markup are source checks (like the other follow tests); the behavior was measured in a
/// headless-Chrome run against the test site (see the MR).
/// </summary>
public class DesktopTypedNoPageScrollTests
{
    static string Speech() => File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "speech.js"));
    static string Razor() => File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));

    static string Slice(string s, string from, string to)
    {
        var i = s.IndexOf(from, StringComparison.Ordinal);
        i.Should().BeGreaterThanOrEqualTo(0, $"'{from}' should exist");
        var j = s.IndexOf(to, i + from.Length, StringComparison.Ordinal);
        j.Should().BeGreaterThan(i, $"'{to}' should follow '{from}'");
        return s[i..j];
    }

    [Fact]
    public void A_desktop_typed_composer_that_is_fully_in_view_is_reported_to_the_scroll_helper()
    {
        var js = Speech();
        var fn = Slice(js, "window.storytimeDesktopComposerInView = () =>", "function showLatestFromPill()");
        // Desktop widths only (phones keep the reveal), the typed layout only (voice has no composer), and only when
        // Send - the composer's last control - is fully on screen above any bottom nav.
        fn.Should().Contain("!isPhone()").And.Contain("typedChatLayout()").And.Contain("composerInView()");
        // It reads the layout; it never scrolls.
        fn.Should().NotContain("scrollIntoView").And.NotContain("scrollBy").And.NotContain("scrollTo");
    }

    [Fact]
    public void The_scroll_to_chat_helper_leaves_the_page_alone_when_the_desktop_composer_is_in_view()
    {
        var js = Speech();
        var fn = Slice(js, "window.storytimeScrollToId = (id) => {", "};");
        var reading = fn.IndexOf("storytimeChatReadingEarlier()) return;", StringComparison.Ordinal);
        var inView = fn.IndexOf("window.storytimeDesktopComposerInView()) return;", StringComparison.Ordinal);
        var scroll = fn.IndexOf("scrollIntoView({ behavior: \"smooth\", block: \"start\" })", StringComparison.Ordinal);
        reading.Should().BeGreaterThan(0, "the #164 reread guard stays");
        inView.Should().BeGreaterThan(reading);
        scroll.Should().BeGreaterThan(inView, "the page scroll only runs when neither guard returned");
        // Only the interview transcript is guarded; Settings and every other caller still get the plain scroll.
        fn.Should().Contain("if (id === \"interview-chat\" && window.storytimeDesktopComposerInView && window.storytimeDesktopComposerInView()) return;");
    }

    [Fact]
    public void Phones_voice_and_a_composer_below_the_fold_keep_their_page_scroll()
    {
        var js = Speech();
        // Phones: the reveal still scrolls the chat box / lifts the composer above the nav, untouched.
        var reveal = js.IndexOf("window.storytimeRevealTypedComposer = (afterTurn)", StringComparison.Ordinal);
        js.IndexOf("if (typedPhoneLayout()) {", reveal, StringComparison.Ordinal).Should().BeGreaterThan(reveal);
        js[reveal..].Should().Contain("liftComposerAboveNav(composer);").And.Contain("if (!isPhone()) return 0;");
        // The in-view test is a plain "Send fully visible" check, so a stacked (< 1024px) or short-viewport composer
        // that sits below the fold is not in view and still gets the existing scroll to the transcript box.
        Slice(js, "function composerInView() {", "function nearBottom()")
            .Should().Contain("r.top >= 0 && r.bottom <= navLimit()");
        // Desktop voice has no typed composer, so typedChatLayout() is false and the voice follow (#163) keeps scrolling the page as before.
        Slice(js, "function typedChatLayout() {", "}").Should().Contain(".interview-live--typed");
    }

    [Fact]
    public void The_reply_scroll_still_goes_through_the_reveal_then_the_scroll_helper_and_the_pill_is_untouched()
    {
        var razor = Razor();
        var fn = Slice(razor, "async Task ScrollChatAsync()", "/// <summary>Mirrors the markup condition");
        fn.Should().Contain("RevealTypedComposerAsync(afterTurn: true)").And.Contain("Js.InvokeVoidAsync(\"storytimeScrollToId\", \"interview-chat\")");
        // The decision is made in script (it needs the live layout), not by a width guess in C#.
        fn.Should().NotContain("window.scroll").And.NotContain("InnerWidth");
        // #164: the New reply pill and its transcript-only scroll are unchanged.
        var js = Speech();
        Slice(js, "function showLatestFromPill() {", "document.addEventListener(\"click\"")
            .Should().Contain("chat.scrollTo").And.Contain("preventScroll: true").And.NotContain("scrollIntoView");
    }
}

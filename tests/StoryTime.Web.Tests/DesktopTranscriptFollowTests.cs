using FluentAssertions;
using Xunit;

namespace StoryTime.Web.Tests;

/// <summary>
/// #156: on desktop the typed transcript (#interview-chat) is a bounded scroll box (about 288px)
/// inside a scrolling page. The chat-follow in speech.js only ran for the typed phone layout, so
/// after the second typed turn the box stayed at scrollTop 0 and the newest reply was hidden.
/// These are source checks; the behavior is measured live on the test site (see the MR).
/// </summary>
public class DesktopTranscriptFollowTests
{
    static string Speech() => File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "speech.js"));

    static string Slice(string s, string from, string to)
    {
        var a = s.IndexOf(from, StringComparison.Ordinal);
        a.Should().BeGreaterThanOrEqualTo(0, $"expected '{from}'");
        var b = s.IndexOf(to, a, StringComparison.Ordinal);
        b.Should().BeGreaterThan(a, $"expected '{to}' after '{from}'");
        return s[a..b];
    }

    [Fact]
    public void Chat_follow_gate_is_the_typed_layout_at_any_width_not_only_phones()
    {
        var js = Speech();
        js.Should().Contain("function typedChatLayout()");
        var gate = Slice(js, "function typedChatLayout()", "}");
        gate.Should().Contain(".interview-live--typed").And.NotContain("isPhone()");

        // The observers (new bubbles / resizes) and the first-render hook use the width-independent gate.
        // For #163 the observers and the first-render hook use chatFollowLayout() = typedChatLayout() || voice on desktop.
        js.Should().Contain("if (c && chatFollow && chatFollowLayout()) stickChatToBottom(c);");
        js.Should().NotContain("if (c && chatFollow && typedPhoneLayout()) stickChatToBottom(c);");
        Slice(js, "function chatFollowLayout()", "}").Should().Contain("typedChatLayout()");
        Slice(js, "function ensureChatObserver()", "if (typeof MutationObserver")
            .Should().Contain("!chatFollowLayout()").And.NotContain("typedPhoneLayout()");
    }

    [Fact]
    public void Desktop_reveal_sticks_the_chat_only_when_the_user_has_not_scrolled_up()
    {
        var js = Speech();
        var fn = js.IndexOf("window.storytimeRevealTypedComposer = (afterTurn)", StringComparison.Ordinal);
        fn.Should().BeGreaterThan(0);
        var phone = js.IndexOf("if (typedPhoneLayout()) {", fn, StringComparison.Ordinal);
        var desk = js.IndexOf("if (typedChatLayout()) {", fn, StringComparison.Ordinal);
        var old = js.IndexOf("if (afterTurn && !followingBottom && !composerInView())", fn, StringComparison.Ordinal);
        // Phone branch stays first and returns before; the desktop branch runs before the old page logic.
        phone.Should().BeGreaterThan(fn);
        desk.Should().BeGreaterThan(phone);
        old.Should().BeGreaterThan(desk);

        var branch = js[desk..old];
        // Same pattern as phones: first reveal always follows; later turns only while chatFollow is on.
        branch.Should().Contain("if (!afterTurn) chatFollow = true;")
            .And.Contain("if (chatFollow) stickChatToBottom(deskChat);");
        // It scrolls only the chat box: never the page, never the composer lift.
        branch.Should().NotContain("scrollIntoView").And.NotContain("scrollTo(").And.NotContain("scrollBy")
            .And.NotContain("liftComposerAboveNav").And.NotContain("scrollByProgrammatic");
        // The reveal's return codes for desktop are unchanged (0 NotNarrow / 2 Skipped), so C# is untouched.
        js[old..].Should().Contain("if (!isPhone()) return 0;");
    }

    [Fact]
    public void The_user_scrolling_the_chat_up_still_turns_following_off()
    {
        // Existing pattern, now shared with desktop: only the user's own scroll away from the bottom
        // turns following off, and returning to the bottom turns it back on.
        Speech().Should().Contain("chatFollow = chat.scrollHeight - chat.scrollTop - chat.clientHeight < 40;");
    }
}

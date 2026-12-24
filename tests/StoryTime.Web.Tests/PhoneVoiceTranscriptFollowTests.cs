using System.Net;
using System.Reflection;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

/// <summary>
/// #177 (follow-up to #163 / !130): on phones (&lt;= 900px wide, portrait and landscape) the VOICE interview transcript
/// (#interview-chat) is a bounded scroll box too (min(28vh, 12rem): about 190px in portrait, 109px in landscape), and
/// the #163 follow only ran on desktop. From turn 2 the newest Aria / user bubble sat below the visible part of the
/// box (0% visible), because storytimeScrollToId("interview-chat") only moves the page to the box, never inside it.
/// The fix: the follow gate covers voice at every width (same stop-on-scroll-up / resume-at-bottom rule), and on
/// voice phones the box is taller (a bubble in elder mode is taller than the old box) and has a scroll margin so the
/// page does not tuck it under the sticky header. Source checks plus a bUnit render of the voice markup; the behavior
/// is measured in a headless-Chrome replica (see the MR).
/// </summary>
public class PhoneVoiceTranscriptFollowTests : BunitContext
{
    public PhoneVoiceTranscriptFollowTests()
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
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    static string Speech() => File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "speech.js"));
    static string Css() => File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));

    static string Slice(string s, string from, string to)
    {
        var a = s.IndexOf(from, StringComparison.Ordinal);
        a.Should().BeGreaterThanOrEqualTo(0, $"expected '{from}'");
        var b = s.IndexOf(to, a, StringComparison.Ordinal);
        b.Should().BeGreaterThan(a, $"expected '{to}' after '{from}'");
        return s[a..b];
    }

    /// <summary>The block that starts at <paramref name="start"/> and ends at the first "\n}\n" after it.</summary>
    static string Block(string css, string start)
    {
        var a = css.IndexOf(start, StringComparison.Ordinal);
        a.Should().BeGreaterThanOrEqualTo(0, $"expected '{start}'");
        var b = css.IndexOf("\n}\n", a, StringComparison.Ordinal);
        b.Should().BeGreaterThan(a);
        return css[a..b];
    }

    const string VoiceChat = ".interview-live:not(.interview-live--typed) .chat#interview-chat {";
    const string Phone177Portrait = "@media (max-width: 900px) and (min-height: 501px) {\n    " + VoiceChat;
    const string Phone177Landscape = "@media (max-width: 900px) and (max-height: 500px) {\n    " + VoiceChat;

    IRenderedComponent<Interview> Render(Action<Interview> state)
    {
        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", Guid.NewGuid(), Roles: ["User"])).GetAwaiter().GetResult();
        var cut = Render<Interview>();
        cut.InvokeAsync(() =>
        {
            state(cut.Instance);
            var sh = typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
            sh.Invoke(cut.Instance, null);
        }).GetAwaiter().GetResult();
        return cut;
    }

    static void Set(Interview page, string field, object? value) =>
        typeof(Interview).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, value);

    [Fact]
    public void The_voice_follow_gate_no_longer_depends_on_the_viewport_width()
    {
        var js = Speech();
        var gate = Slice(js, "function voiceChatLayout()", "}");
        gate.Should().NotContain("isPhone()").And.NotContain("innerWidth").And.NotContain("matchMedia");
        gate.Should().Contain(".interview-live:not(.interview-live--typed) #interview-chat");

        // The follow gate every observer uses is still "typed, or voice".
        Slice(js, "function chatFollowLayout()", "}").Should().Contain("typedChatLayout()").And.Contain("voiceChatLayout()");
    }

    [Fact]
    public void Phone_voice_uses_the_same_scroll_up_pause_and_bottom_resume_rule_and_never_moves_the_page()
    {
        var js = Speech();
        // One shared scroll handler: only the user moving the box away from the bottom pauses, returning resumes.
        js.Split("chatFollow = chat.scrollHeight - chat.scrollTop - chat.clientHeight < 40;").Length.Should().Be(2, "a single rule for typed and voice");
        // The follow only sets the box's own scrollTop (stickChatToBottom); the gate and observers never scroll the page.
        Slice(js, "function stickChatToBottom(chat)", "}").Should().Contain("chat.scrollTop = chat.scrollHeight;")
            .And.NotContain("scrollIntoView").And.NotContain("window.scroll");
        var observers = Slice(js, "function observeChatGrowth(chat)", "function ensureChatObserver()");
        observers.Should().NotContain("scrollIntoView").And.NotContain("scrollBy").And.NotContain("window.scroll");
        Slice(js, "function voiceChatLayout()", "}").Should().NotContain("scrollIntoView").And.NotContain("scrollTo");
    }

    [Fact]
    public void Phone_voice_gate_does_not_touch_the_typed_phone_reveal_or_the_page_scroll_helper()
    {
        var js = Speech();
        var reveal = js[js.IndexOf("window.storytimeRevealTypedComposer = (afterTurn)", StringComparison.Ordinal)..];
        reveal.Should().NotContain("voiceChatLayout").And.NotContain("chatFollowLayout");
        reveal.Should().Contain("if (typedPhoneLayout()) {").And.Contain("if (!isPhone()) return 0;");
        // storytimeScrollToId stays the plain page scroll that Settings and the voice interview both use.
        Slice(js, "window.storytimeScrollToId = (id) => {", "};").Should().Contain("scrollIntoView({ behavior: \"smooth\", block: \"start\" })");
    }

    [Fact]
    public void Voice_phones_get_a_taller_transcript_box_and_a_scroll_margin_in_portrait()
    {
        var css = Css();
        css.Should().Contain(Phone177Portrait);
        var rule = Block(css, Phone177Portrait);
        // dvh with a vh fallback line first; the box still only grows as far as its content.
        rule.Should().Contain("max-height: min(60vh, 24rem);").And.Contain("max-height: min(60dvh, 24rem);");
        rule.IndexOf("min(60vh, 24rem)", StringComparison.Ordinal).Should().BeLessThan(rule.IndexOf("min(60dvh, 24rem)", StringComparison.Ordinal));
        // Keeps the page from tucking the box under the sticky header (about 70px, 82px with elder mode on).
        rule.Should().Contain("scroll-margin-top: calc(4.75rem + env(safe-area-inset-top, 0px));");
        rule.Should().NotContain("overflow", "the box stays the bounded scroller that the JS follow scrolls");
    }

    [Fact]
    public void Voice_phones_in_landscape_get_the_typed_landscape_box_height_and_a_scroll_margin()
    {
        var css = Css();
        css.Should().Contain(Phone177Landscape);
        var rule = Block(css, Phone177Landscape);
        rule.Should().Contain("max-height: 9rem;").And.Contain("scroll-margin-top: calc(3.25rem + env(safe-area-inset-top, 0px));");
        rule.Should().NotContain("overflow");
    }

    [Fact]
    public void The_phone_voice_rules_only_target_non_typed_sessions_so_typed_and_desktop_layouts_are_unchanged()
    {
        var css = Css();
        // Every #177 rule is scoped to the voice (non-typed) session and sits in a phone media query.
        foreach (var start in new[] { Phone177Portrait, Phone177Landscape })
        {
            var rule = Block(css, start);
            rule.Should().Contain(":not(.interview-live--typed)");
            rule.Split("{").Length.Should().Be(3, "one @media wrapper with exactly one rule");
        }

        // The typed rules this fix sits next to keep their values, and the desktop / default voice box is untouched.
        css.Should().Contain("@media (max-width: 900px) and (min-height: 501px) {\n    .interview-live--typed .chat#interview-chat {\n        max-height: none;");
        Block(css, ".interview-live .chat#interview-chat {").Should().Contain("max-height: min(36vh, 18rem);");
        Block(css, "    .interview-live--typed .chat#interview-chat {\n        max-height: 9rem;").Should().Contain("max-height: 9rem;");
    }

    [Fact]
    public void The_phone_voice_block_comes_before_the_171_follow_up_block_which_stays_last_in_the_file()
    {
        var css = Css();
        var mine = css.IndexOf("/* For #177 (follow-up to #163 / !130)", StringComparison.Ordinal);
        var last171 = css.IndexOf("/* For #171 follow-up (QA note 13392 on main 56036cb4)", StringComparison.Ordinal);
        mine.Should().BeGreaterThan(0);
        last171.Should().BeGreaterThan(mine, "the #171 follow-up block must remain the last block of app.css");
        css.IndexOf(Phone177Landscape, StringComparison.Ordinal).Should().BeLessThan(last171);
        css[last171..].Should().NotContain("/* For #177", "nothing of #177 comes after the #171 follow-up block");
    }

    [Fact]
    public void Voice_session_markup_has_one_transcript_box_inside_a_non_typed_live_section_at_any_viewport()
    {
        // bUnit has no viewport: the selector (and so the gate) must match the voice markup regardless of width.
        var voice = Render(p =>
        {
            Set(p, "inGate", true);
            Set(p, "showTypeReply", false);
        });
        voice.FindAll(".interview-live:not(.interview-live--typed) #interview-chat").Should().ContainSingle();
        voice.FindAll(".interview-live--typed").Should().BeEmpty();
        voice.Find("#interview-chat").ClassList.Should().Contain("chat");

        var typed = Render(p =>
        {
            Set(p, "inGate", true);
            Set(p, "showTypeReply", true);
        });
        typed.FindAll(".interview-live:not(.interview-live--typed) #interview-chat").Should().BeEmpty();
        typed.FindAll(".interview-live--typed #interview-chat").Should().ContainSingle();
    }

    [Fact]
    public void The_interview_still_scrolls_to_the_transcript_box_after_a_voice_turn_so_the_scroll_margin_applies()
    {
        var razor = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));
        razor.Should().Contain("Js.InvokeVoidAsync(\"storytimeScrollToId\", \"interview-chat\")");
    }
}

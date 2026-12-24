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
/// #164 (follow-up to #156/#163): on desktop the transcript box stops following when the user scrolls it up
/// to reread. A reply that arrived then gave no sign, and the page was scrolled to the chat box. Now a
/// "New reply" pill (#interview-new-reply) shows over the bottom of the box only when Aria replies while
/// following is paused, and the page is left where it is. Markup is rendered with bUnit; the script and
/// CSS are source checks. The behavior itself was measured in a headless-Chrome replica (see the MR).
/// </summary>
public class NewReplyPillTests : BunitContext
{
    public NewReplyPillTests()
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

    IRenderedComponent<Interview> RenderTyped(Action<Interview> state)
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

    [Fact]
    public void The_pill_renders_hidden_right_after_the_transcript_box_and_outside_it()
    {
        var cut = RenderTyped(p =>
        {
            Set(p, "inGate", true);
            Set(p, "showTypeReply", true);
        });

        var dock = cut.Find(".interview-dock");
        var kids = dock.Children.Select(c => c.Id ?? c.LocalName).ToList();
        var chatIdx = kids.IndexOf("interview-chat");
        chatIdx.Should().BeGreaterThanOrEqualTo(0);
        kids[chatIdx + 1].Should().Be("interview-new-reply", "the pill is the next sibling of the transcript box, never inside it");

        var pill = cut.Find("#interview-new-reply");
        pill.HasAttribute("hidden").Should().BeTrue("it starts hidden; only speech.js shows it");
        pill.ClassList.Should().Contain("chat-new-reply");
        cut.Find("#interview-chat").QuerySelector("#interview-new-reply").Should().BeNull();

        var btn = pill.QuerySelector("button")!;
        btn.GetAttribute("type").Should().Be("button", "it must never submit the reply form");
        btn.TextContent.Should().Contain("New reply");
        btn.GetAttribute("aria-label").Should().Contain("New reply").And.Contain("latest message");
        // The composer stays after the pill, so tab order goes transcript -> pill -> reply box.
        kids.IndexOf("interview-type-composer").Should().BeGreaterThan(chatIdx + 1);
    }

    [Fact]
    public void The_pill_is_not_rendered_while_the_mic_check_replaces_the_transcript()
    {
        var cut = RenderTyped(p => Set(p, "inMicCheck", true));
        cut.FindAll("#interview-new-reply").Should().BeEmpty();
        cut.FindAll("#interview-chat").Should().BeEmpty();
    }

    [Fact]
    public void The_pill_shows_only_when_following_is_paused_and_Aria_replies_and_hides_otherwise()
    {
        var js = Speech();
        var sync = Slice(js, "function syncNewReplyPill(chat)", "// True while a desktop user");
        // Counts Aria's bubbles only: the user's own bubble must never raise "New reply".
        js.Should().Contain(":scope > .bubble.assistant");
        sync.Should().Contain("if (chatFollow || atBottom || isPhone() || !chatFollowLayout()) { hideNewReplyPill(); return; }");
        sync.Should().Contain("if (n > seen) pill.hidden = false;");
        // A shorter transcript (new session reusing the box) clears it.
        sync.Should().Contain("if (n < seen) { hideNewReplyPill(); return; }");
        // Both observers (new bubbles, resizes) sync the pill after the follow step.
        js.Split("if (c) syncNewReplyPill(c);").Length.Should().Be(3, "mutation observer and resize observer");
        // A transcript box seen for the first time starts clean.
        Slice(js, "function ensureChatObserver()", "if (typeof MutationObserver === \"function\") {")
            .Should().Contain("assistantSeen = countAssistant(chat);").And.Contain("hideNewReplyPill();");
    }

    [Fact]
    public void Scrolling_back_to_the_bottom_dismisses_the_pill_and_resumes_following()
    {
        var js = Speech();
        var track = Slice(js, "function trackChat(chat)", "function stickChatToBottom(chat)");
        track.Should().Contain("chatFollow = chat.scrollHeight - chat.scrollTop - chat.clientHeight < 40;").And.Contain("if (chatFollow) hideNewReplyPill();");
    }

    [Fact]
    public void Activating_the_pill_scrolls_only_the_transcript_box_resumes_following_and_never_moves_the_page()
    {
        var js = Speech();
        var fn = Slice(js, "function showLatestFromPill()", "document.addEventListener(\"click\"");
        fn.Should().Contain("hideNewReplyPill();").And.Contain("chatFollow = true;");
        fn.Should().Contain("chat.scrollTo({ top: chat.scrollHeight, behavior: \"smooth\" });");
        fn.Should().Contain("prefers-reduced-motion: reduce").And.Contain("stickChatToBottom(chat);");
        // The smooth scroll passes through "not at the bottom" positions; they must not turn following off.
        fn.Should().Contain("pillScrollUntil = performance.now() + 900;");
        js.Should().Contain("if (performance.now() < pillScrollUntil && chat.scrollHeight - chat.scrollTop - chat.clientHeight >= 40) return;");
        // A user wheel/touch/key on the box cancels that guard.
        js.Should().Contain("chat.addEventListener(\"wheel\", cancelPillScroll");
        // Keyboard users land in the reply box, and focusing it must not scroll the page.
        fn.Should().Contain("box.focus({ preventScroll: true })");
        fn.Should().NotContain("scrollIntoView").And.NotContain("window.scroll");
        Slice(js, "document.addEventListener(\"click\"", "});").Should().Contain("#interview-new-reply button");
    }

    [Fact]
    public void A_reply_while_the_user_rereads_leaves_the_page_alone_on_desktop_typed_and_voice()
    {
        var js = Speech();
        // The shared "reading earlier messages" test: desktop, a followed layout, paused, and really away from the bottom.
        var reading = Slice(js, "window.storytimeChatReadingEarlier = () => {", "function showLatestFromPill()");
        reading.Should().Contain("!isPhone()").And.Contain("chatFollowLayout()").And.Contain("!chatFollow")
            .And.Contain("chat.scrollHeight - chat.scrollTop - chat.clientHeight >= 40");

        // Typed: the reveal returns Skipped (2), so Interview.razor's ScrollChatAsync returns without scrolling the page.
        var fn = js.IndexOf("window.storytimeRevealTypedComposer = (afterTurn)", StringComparison.Ordinal);
        var desk = js.IndexOf("if (typedChatLayout()) {", fn, StringComparison.Ordinal);
        var old = js.IndexOf("if (afterTurn && !followingBottom && !composerInView())", fn, StringComparison.Ordinal);
        js[desk..old].Should().Contain("if (afterTurn && !isPhone() && window.storytimeChatReadingEarlier()) return 2;");

        // Voice on desktop (#163) has no reveal call: the same rule guards the scroll-to-chat helper.
        Slice(js, "window.storytimeScrollToId = (id) => {", "document.getElementById(id)?.scrollIntoView")
            .Should().Contain("id === \"interview-chat\"").And.Contain("storytimeChatReadingEarlier()) return;");
    }

    [Fact]
    public void Phones_are_left_alone_the_pill_logic_only_acts_on_desktop_widths()
    {
        var js = Speech();
        // The phone branch of the reveal comes before the pill's early return and is untouched.
        var fn = js.IndexOf("window.storytimeRevealTypedComposer = (afterTurn)", StringComparison.Ordinal);
        var phone = js.IndexOf("if (typedPhoneLayout()) {", fn, StringComparison.Ordinal);
        var pillReturn = js.IndexOf("window.storytimeChatReadingEarlier()) return 2;", fn, StringComparison.Ordinal);
        pillReturn.Should().BeGreaterThan(phone);
        // CSS: never rendered at 900px and below (the same breakpoint as isPhone()).
        var css = Css();
        css.Should().Contain(".chat-new-reply { display: none !important; }");
        Slice(css, ".chat-new-reply { display: none !important; }", "/* For #171 follow-up")
            .Should().Contain("@media (min-width: 901px) {");
    }

    [Fact]
    public void The_pill_is_an_overlay_with_a_44px_target_that_takes_no_layout_room()
    {
        var css = Css();
        var block = Slice(css, ".chat-new-reply { display: none !important; }", "/* For #171 follow-up");
        // The wrapper has no height, so showing or hiding it never moves the composer or the page.
        block.Should().Contain("height: 0;").And.Contain("pointer-events: none;");
        block.Should().Contain(".chat-new-reply[hidden] { display: none !important; }");
        // Only the button takes clicks; it is at least 44px tall (48px with elder mode on) with a visible focus ring.
        block.Should().Contain("pointer-events: auto;").And.Contain("min-height: 44px;");
        block.Should().Contain("html.elder-mode .chat-new-reply__btn").And.Contain("min-height: 48px;");
        block.Should().Contain(".chat-new-reply__btn:focus-visible");
        // No horizontal overflow: it never grows past the box.
        block.Should().Contain("max-width: calc(100% - 1rem);");
    }

    static ConversationDto Session() => new(Guid.NewGuid(), "My story", "Active", "Seed", false, null, null, null,
    [
        new ConversationTurnDto(1, "assistant", "What happened next in that scene?", DateTimeOffset.UtcNow),
        new ConversationTurnDto(2, "user", "ok", DateTimeOffset.UtcNow),
        new ConversationTurnDto(3, "assistant", "What happened next in that scene?", DateTimeOffset.UtcNow),
    ]);

    // Follow-up to #164 (QA note 13583): scrolled up with the pill visible, then "I'm done": the pill stayed over the
    // "Nothing to keep yet" finish card, and it lingered through the "Interview complete" closing notice.
    void Rerender(IRenderedComponent<Interview> cut, string field, object? value) =>
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, field, value);
            typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(cut.Instance, null);
        }).GetAwaiter().GetResult();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_pill_is_not_rendered_on_the_Nothing_to_keep_yet_finish_card_though_the_transcript_stays(bool elder)
    {
        var cut = RenderTyped(p =>
        {
            Set(p, "showTypeReply", true);
            Set(p, "elderMode", elder);
            Set(p, "conversation", Session());
        });
        cut.FindAll("#interview-new-reply").Should().HaveCount(1, "active interview: the pill is in the markup, hidden");

        Rerender(cut, "showDiscardCard", true);

        cut.FindAll(".story-saved-card").Should().HaveCount(1);
        cut.FindAll("#interview-chat").Should().HaveCount(1, "the transcript stays on the finish card, which is why the pill lingered");
        cut.FindAll("#interview-new-reply").Should().BeEmpty("the pill must not sit over the finish card");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_pill_is_not_rendered_during_the_Interview_complete_closing_notice(bool elder)
    {
        var cut = RenderTyped(p =>
        {
            Set(p, "showTypeReply", true);
            Set(p, "elderMode", elder);
            Set(p, "conversation", Session());
        });
        cut.FindAll("#interview-new-reply").Should().HaveCount(1);

        Rerender(cut, "interviewComplete", true);

        cut.FindAll(".interview-complete-notice").Should().HaveCount(1);
        cut.FindAll("#interview-new-reply").Should().BeEmpty("the pill must not linger through the closing notice");

        // The closing then moves on to the finish card: still no pill.
        Rerender(cut, "showDiscardCard", true);
        cut.FindAll("#interview-new-reply").Should().BeEmpty();
    }

    [Fact]
    public void An_active_interview_still_renders_the_pill_hidden_right_after_the_transcript()
    {
        var cut = RenderTyped(p =>
        {
            Set(p, "showTypeReply", true);
            Set(p, "conversation", Session());
        });
        Rerender(cut, "interviewComplete", false);
        var pill = cut.Find("#interview-new-reply");
        pill.HasAttribute("hidden").Should().BeTrue();
        pill.PreviousElementSibling!.Id.Should().Be("interview-chat");
    }

    [Fact]
    public void The_script_clears_the_pill_when_the_closing_notice_or_finish_card_appears_or_the_transcript_goes()
    {
        var js = Speech();
        var ended = Slice(js, "function newReplyPillEnded()", "function syncNewReplyPill(chat)");
        ended.Should().Contain(".interview-complete-notice").And.Contain("#finish-card").And.Contain(".interview-stage .story-saved-card");
        // A grown transcript while ended never re-shows the pill.
        Slice(js, "function syncNewReplyPill(chat)", "// True while a desktop user")
            .Should().Contain("if (newReplyPillEnded()) { assistantSeen = countAssistant(chat); hideNewReplyPill(); return; }");
        // The page-wide observer clears it on the transition itself, and when the transcript box is gone.
        var root = js[js.LastIndexOf("new MutationObserver(() => {", StringComparison.Ordinal)..];
        root.Should().Contain("ensureChatObserver();").And.Contain("if (!chat || newReplyPillEnded()) hideNewReplyPill();");
        // A stale activation after the end only hides it.
        Slice(js, "function showLatestFromPill()", "document.addEventListener(\"click\"")
            .Should().Contain("if (newReplyPillEnded()) return;");
    }

    [Fact]
    public void The_stylesheet_hides_the_pill_while_the_closing_notice_or_the_finish_card_is_on_the_stage()
    {
        var css = Css();
        var block = Slice(css, "/* Follow-up to #164 (QA note 13583)", "/* For #171 follow-up");
        block.Should().Contain(".interview-stage:has(.interview-complete-notice) #interview-new-reply,")
            .And.Contain(".interview-stage:has(.story-saved-card) #interview-new-reply { display: none !important; }");
    }

    [Fact]
    public void The_pill_rules_sit_before_the_final_171_block_so_that_block_stays_last()
    {
        var css = Css();
        var pill = css.IndexOf(".chat-new-reply { display: none !important; }", StringComparison.Ordinal);
        var last171 = css.IndexOf("/* For #171 follow-up (QA note 13392", StringComparison.Ordinal);
        pill.Should().BeGreaterThan(0);
        last171.Should().BeGreaterThan(pill);
        css.LastIndexOf("chat-new-reply", StringComparison.Ordinal).Should().BeLessThan(last171);
    }
}

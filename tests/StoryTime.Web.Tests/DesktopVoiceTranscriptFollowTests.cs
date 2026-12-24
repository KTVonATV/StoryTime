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
/// #163 (follow-up to #156 / !109): on desktop (wider than 900px) the VOICE interview transcript
/// (#interview-chat) is a bounded scroll box (about 288px) inside a scrolling page, and nothing kept it
/// stuck to its newest bubble: the chat-follow in speech.js only ran for the typed layout, so after the
/// second turn the box stayed at scrollTop 0 and the latest Aria / user message sat below the visible part.
/// The fix is JS only: the typed follow gate (#156) also covers a voice transcript on desktop, with the same
/// "stop when the user scrolls up, resume at the bottom" rule. Source checks plus a bUnit render of the voice
/// markup the selector depends on; the behavior is measured in a headless-Chrome replica (see the MR).
/// </summary>
public class DesktopVoiceTranscriptFollowTests : BunitContext
{
    public DesktopVoiceTranscriptFollowTests()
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

    // The selector the voice gate uses, applied to the real rendered page (AngleSharp understands :not()).
    const string VoiceChatSelector = ".interview-live:not(.interview-live--typed) #interview-chat";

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
    public void Voice_gate_covers_every_width_and_requires_a_non_typed_interview_session()
    {
        // #177 widened the #163 gate from desktop only (!isPhone()) to every width: phones (<= 900px) have the same
        // bounded transcript box. It is renamed from voiceDesktopChatLayout; the selector is unchanged.
        var js = Speech();
        js.Should().Contain("function voiceChatLayout()").And.NotContain("voiceDesktopChatLayout");
        var gate = Slice(js, "function voiceChatLayout()", "}");
        gate.Should().NotContain("isPhone()", "voice follows at every width since #177")
            .And.Contain(".interview-live:not(.interview-live--typed) #interview-chat");

        // isPhone() is still the 900px breakpoint the CSS uses for the phone layout (the typed phone branches use it).
        Slice(js, "function isPhone()", "}").Should().Contain("(max-width: 900px)");
    }

    [Fact]
    public void Follow_layout_is_typed_at_any_width_or_voice_on_desktop_and_drives_every_observer()
    {
        var js = Speech();
        var all = Slice(js, "function chatFollowLayout()", "}");
        all.Should().Contain("typedChatLayout()").And.Contain("voiceChatLayout()");

        // New-bubble observer, resize observer and the first-render hook all use it (no typed-only gate left).
        js.Split("if (c && chatFollow && chatFollowLayout()) stickChatToBottom(c);").Length.Should().Be(3, "mutation + resize observers");
        js.Should().NotContain("chatFollow && typedChatLayout()");
        Slice(js, "function ensureChatObserver()", "if (typeof MutationObserver")
            .Should().Contain("!chatFollowLayout()");
    }

    [Fact]
    public void A_transcript_box_seen_for_the_first_time_starts_following_at_its_newest_bubble()
    {
        var fn = Slice(Speech(), "function ensureChatObserver()", "if (typeof MutationObserver");
        var set = fn.IndexOf("chatFollow = true;", StringComparison.Ordinal);
        var observe = fn.IndexOf("observeChatGrowth(chat);", StringComparison.Ordinal);
        var stick = fn.IndexOf("if (chatFollow) stickChatToBottom(chat);", StringComparison.Ordinal);
        set.Should().BeGreaterThan(fn.IndexOf("typedFollowObserved = \"1\"", StringComparison.Ordinal), "only for a box that was not observed yet");
        observe.Should().BeGreaterThan(set);
        stick.Should().BeGreaterThan(observe);
    }

    [Fact]
    public void Voice_follow_scrolls_only_the_chat_box_and_keeps_the_scroll_up_pause()
    {
        var js = Speech();
        // Same rule as typed mode (#156): only the user scrolling the chat away from the bottom pauses following,
        // returning to the bottom resumes it. The box scroll handler is shared, so voice inherits it.
        js.Should().Contain("chatFollow = chat.scrollHeight - chat.scrollTop - chat.clientHeight < 40;");
        Slice(js, "function stickChatToBottom(chat)", "}").Should().Contain("chat.scrollTop = chat.scrollHeight;")
            .And.NotContain("scrollIntoView").And.NotContain("window.scroll");

        // The new gate and the observers never move the page, and voice has no composer to lift.
        var gate = Slice(js, "function voiceChatLayout()", "}");
        gate.Should().NotContain("scrollIntoView").And.NotContain("scrollTo").And.NotContain("scrollBy");
        var observers = Slice(js, "function observeChatGrowth(chat)", "function ensureChatObserver()");
        observers.Should().NotContain("scrollIntoView").And.NotContain("scrollBy").And.NotContain("window.scroll");
    }

    [Fact]
    public void Typed_reveal_paths_and_return_codes_are_unchanged_so_C_sharp_and_the_phone_layout_are_untouched()
    {
        var js = Speech();
        var fn = js.IndexOf("window.storytimeRevealTypedComposer = (afterTurn)", StringComparison.Ordinal);
        fn.Should().BeGreaterThan(0);
        var reveal = js[fn..];
        // The reveal still keys on the typed layouts only: the phone branch first, then the desktop typed branch.
        reveal.Should().Contain("if (typedPhoneLayout()) {").And.Contain("if (typedChatLayout()) {");
        reveal.Should().NotContain("voiceChatLayout").And.NotContain("chatFollowLayout");
        reveal.Should().Contain("if (!isPhone()) return 0;");
        Slice(js, "function typedPhoneLayout()", "}").Should().Contain("isPhone()").And.Contain(".interview-live--typed");
        Slice(js, "function typedChatLayout()", "}").Should().NotContain("isPhone()");
    }

    [Fact]
    public void Voice_session_markup_matches_the_voice_selector_and_typed_markup_does_not()
    {
        var voice = Render(p =>
        {
            Set(p, "inGate", true);
            Set(p, "showTypeReply", false);
        });
        voice.FindAll(VoiceChatSelector).Should().ContainSingle("a voice session has exactly one #interview-chat inside a non-typed .interview-live");
        voice.FindAll(".interview-live--typed").Should().BeEmpty();

        var typed = Render(p =>
        {
            Set(p, "inGate", true);
            Set(p, "showTypeReply", true);
        });
        typed.FindAll(VoiceChatSelector).Should().BeEmpty("the typed layout is handled by typedChatLayout(), not the voice gate");
        typed.FindAll(".interview-live--typed #interview-chat").Should().ContainSingle();
    }

    [Fact]
    public void Styles_are_untouched_the_chat_box_is_still_the_bounded_scroller_and_the_171_block_is_last()
    {
        var css = Css();
        // The desktop/voice transcript is a bounded scroll box: the JS follow is what keeps its newest bubble in view.
        var rule = Slice(css, ".interview-live .chat#interview-chat {", "}");
        rule.Should().Contain("overflow-y: auto;").And.Contain("max-height: min(36vh, 18rem);");
        // Typed phone portrait lets the chat flow in the page; voice phones keep the bounded box (#177 sizes it, see PhoneVoiceTranscriptFollowTests).
        css.Should().Contain("@media (max-width: 900px) and (min-height: 501px) {\n    .interview-live--typed .chat#interview-chat {");
    }
}

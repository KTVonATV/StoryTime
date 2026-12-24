using System.Net;
using System.Reflection;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Services;
using Xunit;

namespace StoryTime.Web.Tests;

/// <summary>
/// For #157 (QA notes 12900, 12940, 12978 on #27): with the mic allowed, sending a typed reply
/// switched the session back to voice, and a stale mic prompt stayed on screen after typed replies.
/// The Interview page is rendered with bUnit and a live mic (micSessionLive) in the typed state; the
/// landscape layout rules are source-checked (the layout itself is measured live, see the MR).
/// </summary>
public class TypedReplyStaysTypedTests : BunitContext
{
    static readonly BindingFlags Inst = BindingFlags.Instance | BindingFlags.NonPublic;

    public TypedReplyStaysTypedTests()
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

    static T Get<T>(Interview page, string field) => (T)typeof(Interview).GetField(field, Inst)!.GetValue(page)!;
    static void Set(Interview page, string field, object? value) => typeof(Interview).GetField(field, Inst)!.SetValue(page, value);

    IRenderedComponent<Interview> RenderTypedWithLiveMic()
    {
        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", Guid.NewGuid(), Roles: ["User"])).GetAwaiter().GetResult();
        var cut = Render<Interview>();
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "inGate", true);
            Set(cut.Instance, "showTypeReply", true);
            Set(cut.Instance, "micSessionLive", true);
            Set(cut.Instance, "preferredMode", "talk");
            cut.Instance.GetType().GetMethod("SetMicError", Inst)!.Invoke(cut.Instance, ["Tap Continue talking so Aria can hear you."]);
            typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", Inst)!.Invoke(cut.Instance, null);
        }).GetAwaiter().GetResult();
        return cut;
    }

    static async Task SendAsync(IRenderedComponent<Interview> cut, string text)
    {
        await cut.InvokeAsync(() => Set(cut.Instance, "reply", text));
        await cut.InvokeAsync(async () =>
            await (Task)typeof(Interview).GetMethod("SendTyped", Inst)!.Invoke(cut.Instance, null)!);
    }

    [Fact]
    public async Task A_typed_reply_with_a_live_mic_keeps_the_composer_and_does_not_start_voice()
    {
        var cut = RenderTypedWithLiveMic();
        cut.FindAll("#interview-type-composer").Should().HaveCount(1);
        cut.Find(".interview-hide-keyboard").Should().NotBeNull("a live mic shows Hide next to Send");

        await SendAsync(cut, "We moved to a house by the lake.");

        Get<bool>(cut.Instance, "typedSticky").Should().BeTrue();
        Get<bool>(cut.Instance, "showTypeReply").Should().BeTrue("a typed session stays typed until the user switches");
        Get<bool>(cut.Instance, "voiceLoopActive").Should().BeFalse("no voice loop is started after a typed reply");
        cut.WaitForAssertion(() => cut.FindAll("#interview-type-composer").Should().HaveCount(1));
    }

    [Fact]
    public async Task An_accepted_typed_reply_clears_a_stale_mic_prompt_but_not_a_save_error()
    {
        var cut = RenderTypedWithLiveMic();
        Get<string?>(cut.Instance, "startError").Should().Contain("Continue talking");

        await SendAsync(cut, "Hello Aria.");
        Get<string?>(cut.Instance, "startError").Should().BeNull("the mic prompt is stale once typing works");

        var cut2 = RenderTypedWithLiveMic();
        await cut2.InvokeAsync(() =>
        {
            Set(cut2.Instance, "startError", "Could not save that story. Try again.");
            Set(cut2.Instance, "startErrorIsMic", false);
        });
        await SendAsync(cut2, "Hello again.");
        Get<string?>(cut2.Instance, "startError").Should().Contain("Could not save");
    }

    [Fact]
    public async Task Hide_keyboard_hands_the_session_back_to_voice()
    {
        var cut = RenderTypedWithLiveMic();
        await SendAsync(cut, "Typing first.");
        Get<bool>(cut.Instance, "typedSticky").Should().BeTrue();

        await cut.InvokeAsync(async () =>
            await (Task)typeof(Interview).GetMethod("HideKeyboardAsync", Inst)!.Invoke(cut.Instance, null)!);
        Get<bool>(cut.Instance, "typedSticky").Should().BeFalse("the user switched away from typing");
    }

    static string Razor() => File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));

    static string Method(string razor, string signature, string nextSignature)
    {
        var start = razor.IndexOf(signature, StringComparison.Ordinal);
        start.Should().BeGreaterThan(0, signature);
        var end = razor.IndexOf(nextSignature, start, StringComparison.Ordinal);
        end.Should().BeGreaterThan(start, nextSignature);
        return razor[start..end];
    }

    [Fact]
    public void SendTyped_never_hands_a_typed_session_back_to_the_voice_loops()
    {
        var send = Method(Razor(), "async Task SendTyped()", "async Task Complete()");
        send.Should().Contain("typedSticky = true");
        send.Should().NotContain("RunVoiceLoopAsync");
        send.Should().NotContain("RunGateLoopAsync");
        send.Should().NotContain("micSessionLive", "a live mic must not decide the surface after a typed reply");
    }

    [Fact]
    public void After_speaking_a_typed_session_pauses_on_the_keyboard_instead_of_joining_voice()
    {
        var speak = Method(Razor(), "async Task SpeakThenPauseTypedAsync", "void ClearSavedCard()");
        var stay = speak.IndexOf("if (typedSticky ||", StringComparison.Ordinal);
        var join = speak.IndexOf("MicIsLiveAsync()", StringComparison.Ordinal);
        stay.Should().BeGreaterThan(0);
        join.Should().BeGreaterThan(stay, "the typed check comes before auto-joining a live mic");
        Razor().Should().Contain("bool StayTyped => typedSticky ||");
    }

    [Fact]
    public void Only_the_users_switch_back_to_voice_clears_the_typed_choice()
    {
        var razor = Razor();
        Method(razor, "async Task HideKeyboardAsync()", "async Task PauseVoice()").Should().Contain("typedSticky = false");
        Method(razor, "async Task ResumeVoice()", "async Task RunVoiceLoopAsync()").Should().Contain("typedSticky = false");
        Method(razor, "async Task PreferTypeAsync()", "async Task HideKeyboardAsync()").Should().Contain("typedSticky = true");
    }

    // ---- landscape (max-height 500px) layout, For #157 ----

    static string Css() => File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));

    static string LandscapeBlock()
    {
        var css = Css();
        var idx = css.IndexOf("/* For #157 (QA notes 12900", StringComparison.Ordinal);
        idx.Should().BeGreaterThan(0);
        var block = css[idx..];
        // The gate / title / composer follow-up (GateTypedLandscapeTests) is appended after these rules.
        var follow = block.IndexOf("/* For #157 follow-up", StringComparison.Ordinal);
        if (follow > 0) block = block[..follow];
        block.Should().Contain("@media (max-width: 900px) and (max-height: 500px) {");
        return block;
    }

    [Fact]
    public void Landscape_bubbles_put_the_speaker_label_inline_so_it_is_not_clipped_alone()
    {
        var block = LandscapeBlock();
        block.Should().Contain(".interview-live--typed #interview-chat .bubble {");
        block.Should().Contain("display: flex");
        block.Should().Contain(".interview-live--typed #interview-chat .bubble > strong {");
        block.Should().Contain("margin-bottom: 0");
    }

    [Fact]
    public void Landscape_error_column_gives_the_chat_more_room_and_the_prefs_row_height()
    {
        var block = LandscapeBlock();
        block.Should().Contain("grid-template-columns: minmax(0, 0.8fr) minmax(0, 1.2fr)");
        block.Should().Contain("grid-row: 2 / 4");
        block.Should().Contain(".interview-live--typed .interview-stage-extras > .error {");
        // The finish card layout is not touched by these rules.
        block.Should().Contain(":not(:has(.interview-stage-extras > .story-saved-card))");
    }

    [Fact]
    public void Landscape_rules_do_not_touch_portrait_or_desktop()
    {
        var block = LandscapeBlock();
        block.Should().NotContain("min-height: 501px");
        block.Split("@media").Length.Should().Be(2, "one landscape-only media block");
    }
}

using System.Net;
using System.Reflection;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using StoryTime.Application.DTOs;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

/// <summary>
/// Follow-up to #181 (Stories Reviewer note 13704 on !142): when Try again's pointerdown warm-up had already made the
/// mic live, AcquireMicrophoneAsync returned through its MicIsLiveAsync() branch without resetting micBlocked,
/// micUnavailable or micBlockedRetries. After a failed retry the count stayed above 0, so the next blocked error
/// showed Reload page straight away. That branch now resets the same state as a successful acquire.
/// </summary>
public class MicRetryResetTests : BunitContext
{
    public MicRetryResetTests()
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

    const string Denied = "mic-denied: The microphone is blocked for this site.";

    static void Set(Interview page, string field, object? value) =>
        typeof(Interview).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, value);

    static T Get<T>(Interview page, string field) =>
        (T)typeof(Interview).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

    static void Rerender(IRenderedComponent<Interview> cut) =>
        typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(cut.Instance, null);

    IRenderedComponent<Interview> RenderSignedIn()
    {
        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "test@storytime.local", "Test", Guid.NewGuid(), Roles: ["User"])).GetAwaiter().GetResult();
        return Render<Interview>();
    }

    void MicDenied() => JSInterop.SetupVoid("storytimeAcquireMic").SetException(new JSException(Denied));
    void MicLive(bool live) => JSInterop.Setup<bool>("storytimeSpeechIsMicLive").SetResult(live);

    void Invoke(IRenderedComponent<Interview> cut, string method, params object?[] args) =>
        cut.InvokeAsync(async () =>
        {
            await (Task)typeof(Interview).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(cut.Instance, args)!;
            Rerender(cut);
        }).GetAwaiter().GetResult();

    static ConversationDto SeedConversation() =>
        new(Guid.NewGuid(), "Seed interview", "Active", "Seed", false, null, null, null,
            [new ConversationTurnDto(1, "assistant", "Where did you grow up?", DateTimeOffset.UtcNow)]);

    static void AssertReset(IRenderedComponent<Interview> cut)
    {
        Get<bool>(cut.Instance, "micBlocked").Should().BeFalse("the mic is live again");
        Get<bool>(cut.Instance, "micUnavailable").Should().BeFalse();
        Get<int>(cut.Instance, "micBlockedRetries").Should().Be(0, "a later blocked error must start as a first failure");
        Get<string?>(cut.Instance, "startError").Should().BeNull();
    }

    // ---- mic-check screen ----

    [Fact]
    public void Mic_check_try_again_with_the_mic_already_live_resets_the_blocked_state()
    {
        MicDenied();
        MicLive(false);
        var cut = RenderSignedIn();
        Invoke(cut, "StartTalkAsync", true);
        cut.Find(".interview-miccheck button.mic-blocked-help__retry").Should().NotBeNull();

        // A failed retry, so Reload page is offered.
        cut.Find(".interview-miccheck button.mic-blocked-help__retry").Click();
        cut.WaitForAssertion(() => cut.Find(".interview-miccheck .mic-blocked-help__reload"));
        Get<int>(cut.Instance, "micBlockedRetries").Should().Be(1);

        // The warm-up made the mic live before Try again's acquire ran.
        MicLive(true);
        cut.Find(".interview-miccheck button.mic-blocked-help__retry").Click();
        cut.WaitForAssertion(() => cut.Find(".interview-miccheck.is-ok"));
        cut.FindAll(".mic-blocked-help").Should().BeEmpty();
        AssertReset(cut);
    }

    [Fact]
    public void Mic_check_a_later_blocked_error_shows_the_first_failure_panel_with_try_again()
    {
        MicDenied();
        MicLive(false);
        var cut = RenderSignedIn();
        Invoke(cut, "StartTalkAsync", true);
        cut.Find(".interview-miccheck button.mic-blocked-help__retry").Click();
        cut.WaitForAssertion(() => cut.Find(".interview-miccheck .mic-blocked-help__reload"));

        MicLive(true);
        cut.Find(".interview-miccheck button.mic-blocked-help__retry").Click();
        cut.WaitForAssertion(() => cut.Find(".interview-miccheck.is-ok"));

        // Later the mic is refused again.
        MicLive(false);
        Invoke(cut, "StartTalkAsync", true);

        var card = cut.Find(".interview-miccheck.is-bad");
        card.QuerySelector("button.mic-blocked-help__retry")!.TextContent.Should().Be("Try again");
        card.QuerySelectorAll(".mic-blocked-help__reload").Should().BeEmpty("this is a first failure again");
        card.QuerySelectorAll(".mic-blocked-help__still").Should().BeEmpty();
        Get<int>(cut.Instance, "micBlockedRetries").Should().Be(0);
    }

    // ---- in the interview (#167 sheet) ----

    IRenderedComponent<Interview> RenderTypedWithBlockedMic()
    {
        var cut = RenderSignedIn();
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "showTypeReply", true);
            Set(cut.Instance, "conversation", SeedConversation());
            Set(cut.Instance, "startError", MicBlockedGuide.BlockedMessage);
            Set(cut.Instance, "startErrorIsMic", true);
            Set(cut.Instance, "micBlocked", true);
            Rerender(cut);
        }).GetAwaiter().GetResult();
        cut.Find("button.interview-mic-chip").Click();
        return cut;
    }

    [Fact]
    public void Sheet_try_again_with_the_mic_already_live_resets_the_blocked_state_and_a_later_block_is_a_first_failure()
    {
        MicDenied();
        MicLive(false);
        var cut = RenderTypedWithBlockedMic();

        cut.Find("#interview-mic-chip-detail button.mic-blocked-help__retry").Click();
        cut.WaitForAssertion(() => cut.Find("#interview-mic-chip-detail button.mic-blocked-help__reload"));
        Get<int>(cut.Instance, "micBlockedRetries").Should().Be(1);

        MicLive(true);
        cut.Find("#interview-mic-chip-detail button.mic-blocked-help__retry").Click();
        cut.WaitForAssertion(() => Get<bool>(cut.Instance, "micSessionLive").Should().BeTrue());
        cut.FindAll(".mic-blocked-help").Should().BeEmpty();
        AssertReset(cut);

        // Later the mic is refused again (Continue talking re-acquires).
        MicLive(false);
        Invoke(cut, "ResumeVoice");

        Get<bool>(cut.Instance, "micBlocked").Should().BeTrue();
        Get<int>(cut.Instance, "micBlockedRetries").Should().Be(0);
        var inline = cut.Find(".interview-stage-extras > .interview-mic-blocked-inline");
        inline.QuerySelector("button.mic-blocked-help__retry").Should().NotBeNull();
        cut.FindAll(".mic-blocked-help__reload").Should().BeEmpty("this is a first failure again");
    }
}

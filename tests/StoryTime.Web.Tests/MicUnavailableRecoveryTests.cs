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
/// Follow-up to #181 (audit of main ea4a77a, Stories Reviewer note 13658 on !139): the recovery panel only answered a
/// refused mic (mic-denied). On iPad Chrome the Settings switch can go off after access was allowed, and then the browser
/// reports a readable permission but fails with something else, or hands back a track that ends or stays muted. Those
/// now reach the same panel (steps, Try again, Type my answers instead) with cause-neutral copy, on the mic-check
/// screen and inside the interview, instead of the "Tap Continue talking" / "Mic was released" loop.
/// </summary>
public class MicUnavailableRecoveryTests : BunitContext
{
    static readonly string Root = FindRoot();
    static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "StoryTime.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }
    static string Read(string rel) => File.ReadAllText(Path.Combine(Root, rel)).Replace("\r\n", "\n");

    public MicUnavailableRecoveryTests()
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

    static ConversationDto SeedConversation() =>
        new(Guid.NewGuid(), "Seed interview", "Active", "Seed", false, null, null, null,
            [new ConversationTurnDto(1, "assistant", "Where did you grow up?", DateTimeOffset.UtcNow)]);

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

    // ---- classification ----

    [Theory]
    [InlineData("mic-unavailable: Aria can’t use the microphone right now.", true, true)]
    [InlineData("NotReadableError: Could not start audio source", true, true)]
    [InlineData("TrackStartError", true, true)]
    [InlineData("AbortError: Starting audio failed", true, true)]
    [InlineData("mic-denied: The microphone is blocked for this site.", true, false)]
    [InlineData("NotAllowedError: Permission denied", true, false)]
    [InlineData("mic-needs-gesture: Tap Continue talking so Aria can hear you.", false, false)]
    [InlineData("mic-timeout: Still waiting for the browser mic prompt.", false, false)]
    [InlineData("NotFoundError: Requested device not found", false, false)]
    [InlineData(null, false, false)]
    public void An_unusable_mic_reaches_the_recovery_panel_like_a_refused_one(string? message, bool blocked, bool unavailable)
    {
        MicBlockedGuide.IsBlockedError(message).Should().Be(blocked);
        MicBlockedGuide.IsUnavailableError(message).Should().Be(unavailable);
    }

    [Fact]
    public void An_unusable_mic_is_worded_without_claiming_a_cause()
    {
        var friendly = typeof(Interview).GetMethod("FriendlySpeechError", BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (var raw in new[] { "mic-unavailable: x", "NotReadableError: Could not start audio source", "AbortError" })
            ((string)friendly.Invoke(null, [raw])!).Should().Be(MicBlockedGuide.UnavailableMessage);
        MicBlockedGuide.UnavailableMessage.Should().Contain("Try again").And.Contain("type your answers")
            .And.NotContain("blocked for this site").And.NotContain("lock icon");
    }

    // ---- mic-check screen ----

    [Theory]
    [InlineData("mic-unavailable: Aria can’t use the microphone right now.")]
    [InlineData("NotReadableError: Could not start audio source")]
    public void A_mic_that_opens_but_is_unusable_shows_the_panel_on_the_mic_check_screen(string jsError)
    {
        var cut = RenderMicCheckAfter(jsError);

        var card = cut.Find(".interview-miccheck.is-bad");
        card.QuerySelector(".interview-miccheck__title")!.TextContent.Should().Be("Microphone isn’t working");
        var err = card.QuerySelector("p.interview-miccheck__error")!;
        err.GetAttribute("role").Should().Be("alert");
        err.TextContent.Should().Be(MicBlockedGuide.UnavailableMessage);
        card.QuerySelector(".mic-blocked-help")!.Should().NotBeNull();
        card.QuerySelector("button.mic-blocked-help__retry")!.TextContent.Should().Be("Try again");
        card.QuerySelector("button.mic-blocked-help__type")!.TextContent.Should().Be("Type my answers instead");
        cut.Markup.Should().NotContain("Try the mic again").And.NotContain("Allow microphone");
    }

    [Fact]
    public void A_refused_mic_keeps_its_own_title_on_the_mic_check_screen()
    {
        var cut = RenderMicCheckAfter("mic-denied: The microphone is blocked for this site.");
        cut.Find(".interview-miccheck__title").TextContent.Should().Be("Microphone is blocked");
    }

    [Fact]
    public void Try_again_recovers_in_place_after_an_unusable_mic()
    {
        var cut = RenderMicCheckAfter("mic-unavailable: x");
        JSInterop.SetupVoid("storytimeAcquireMic").SetVoidResult();

        cut.Find("button.mic-blocked-help__retry").Click();

        cut.WaitForAssertion(() => cut.Find(".interview-miccheck.is-ok"));
        cut.FindAll(".mic-blocked-help").Should().BeEmpty();
        Get<bool>(cut.Instance, "micBlocked").Should().BeFalse();
        Get<bool>(cut.Instance, "micUnavailable").Should().BeFalse();
    }

    [Fact]
    public void A_retry_that_is_still_unusable_offers_reload_page()
    {
        var cut = RenderMicCheckAfter("mic-unavailable: x");

        cut.Find("button.mic-blocked-help__retry").Click();

        cut.WaitForAssertion(() => cut.Find(".interview-miccheck .mic-blocked-help__reload"));
        cut.Find(".interview-miccheck button.mic-blocked-help__type").Should().NotBeNull();
    }

    // ---- in the interview ----

    [Fact]
    public void A_listen_turn_that_fails_with_an_unusable_mic_shows_the_panel_not_only_a_status_line()
    {
        var cut = RenderSignedIn();
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "showTypeReply", true);
            Set(cut.Instance, "conversation", SeedConversation());
            Set(cut.Instance, "speechStatus", "old status");
            typeof(Interview).GetMethod("ReportVoiceError", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(cut.Instance, ["mic-unavailable: Aria can’t use the microphone right now."]);
            Rerender(cut);
        }).GetAwaiter().GetResult();

        Get<bool>(cut.Instance, "micBlocked").Should().BeTrue();
        Get<bool>(cut.Instance, "micUnavailable").Should().BeTrue();
        Get<string?>(cut.Instance, "speechStatus").Should().BeNull();
        cut.Find(".interview-stage-extras > p.error").GetAttribute("role").Should().Be("alert");
        var sheet = cut.Find("#interview-mic-chip-detail");
        sheet.QuerySelector(".interview-mic-chip__text")!.TextContent.Should().Be(MicBlockedGuide.UnavailableMessage);
        sheet.QuerySelector(".mic-blocked-help button.mic-blocked-help__retry")!.TextContent.Should().Be("Try again");
        cut.Find("form.interview-type-composer").Should().NotBeNull("typing stays available");
    }

    [Fact]
    public void A_listen_turn_that_fails_for_another_reason_keeps_the_status_line()
    {
        var cut = RenderSignedIn();
        cut.InvokeAsync(() =>
        {
            typeof(Interview).GetMethod("ReportVoiceError", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(cut.Instance, ["network error"]);
        }).GetAwaiter().GetResult();

        Get<bool>(cut.Instance, "micBlocked").Should().BeFalse();
        Get<string?>(cut.Instance, "speechStatus").Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void A_mic_the_browser_ended_shows_the_panel_instead_of_mic_was_released()
    {
        JSInterop.Setup<bool>("storytimeSpeechMicLost").SetResult(true);
        JSInterop.Setup<bool>("storytimeSpeechIsMicLive").SetResult(false);
        var cut = RenderSignedIn();
        var loop = typeof(Interview).GetMethod("RunVoiceLoopAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        cut.InvokeAsync(async () =>
        {
            Set(cut.Instance, "conversation", SeedConversation());
            await (Task)loop.Invoke(cut.Instance, null)!;
            Rerender(cut);
        }).GetAwaiter().GetResult();

        Get<bool>(cut.Instance, "micBlocked").Should().BeTrue();
        Get<bool>(cut.Instance, "micUnavailable").Should().BeTrue();
        Get<string?>(cut.Instance, "speechStatus").Should().BeNull();
        Get<string>(cut.Instance, "phase").Should().Be("paused");
        cut.Find("#interview-mic-chip-detail .mic-blocked-help button.mic-blocked-help__retry").Should().NotBeNull();
        cut.Markup.Should().NotContain("Mic was released");
    }

    [Fact]
    public void A_mic_released_by_the_page_keeps_the_continue_talking_prompt()
    {
        JSInterop.Setup<bool>("storytimeSpeechMicLost").SetResult(false);
        JSInterop.Setup<bool>("storytimeSpeechIsMicLive").SetResult(false);
        var cut = RenderSignedIn();
        var loop = typeof(Interview).GetMethod("RunVoiceLoopAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        cut.InvokeAsync(async () =>
        {
            Set(cut.Instance, "conversation", SeedConversation());
            await (Task)loop.Invoke(cut.Instance, null)!;
            Rerender(cut);
        }).GetAwaiter().GetResult();

        Get<bool>(cut.Instance, "micBlocked").Should().BeFalse();
        Get<string?>(cut.Instance, "speechStatus").Should().Contain("Mic was released");
    }

    // ---- speech.js ----

    [Fact]
    public void Speech_js_routes_every_unusable_mic_failure_to_the_recovery_state()
    {
        var js = Read("src/StoryTime.Web/wwwroot/speech.js");
        // gUM failures other than a refusal
        js.Should().Contain("const MIC_UNAVAILABLE_NAMES = [\"NotReadableError\", \"TrackStartError\", \"AbortError\"];");
        js.Should().Contain("const MIC_NO_DEVICE_NAMES = [\"NotFoundError\", \"DevicesNotFoundError\", \"OverconstrainedError\", \"ConstraintNotSatisfiedError\"];");
        js.Should().Contain("(MIC_NO_DEVICE_NAMES.indexOf(name) >= 0 && micIsIos())");
        // a granted permission no longer sends a tap-bound refusal to the gesture loop
        js.Should().Contain("if (permission === \"granted\" && tapAgeMs > MIC_TAP_WINDOW_MS)");
        js.Should().NotContain("if (permission === \"granted\") {\n            throw new Error(\"mic-needs-gesture");
        // a dismissed prompt is soft, not "blocked"
        js.Should().Contain("/dismiss/i.test(detail) && permission !== \"granted\"");
        // a stream whose track ends or stays muted is rejected before it becomes the session mic
        js.Should().Contain("if (!(await micTrackIsUsable(stream)))");
        js.Should().Contain("track.readyState === \"ended\" || track.muted");
        // an "ended" track (browser / OS) fails a listen in progress and is remembered for the next turn
        js.Should().Contain("listenAbort({ error: new Error(MIC_UNAVAILABLE_MESSAGE) })");
        js.Should().Contain("window.storytimeSpeechMicLost = function");
        js.Should().Contain("takeMicLost()");
    }
}


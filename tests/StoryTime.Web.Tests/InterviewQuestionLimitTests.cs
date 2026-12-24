using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application;
using StoryTime.Application.DTOs;
using StoryTime.Web.Components.Pages;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

/// <summary>
/// For #166: when the question limit (8, or 5 with cognitive support) is reached, the last typed
/// answer used to jump straight to the finish card with no reply. Now Aria adds a short closing
/// turn and an "Interview complete" notice shows before the finish card. Renders the real
/// Interview page with bUnit and a fake API; the save call is held open so the moment between
/// the last answer and the finish card can be inspected.
/// </summary>
public class InterviewQuestionLimitTests : BunitContext
{
    static readonly Guid ArchiveId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000166");
    static readonly Guid ConversationId = Guid.Parse("cccccccc-0000-0000-0000-000000000166");

    sealed class FakeApi : HttpMessageHandler
    {
        public List<(string Role, string Content)> Added { get; } = [];
        public List<string> Paths { get; } = [];
        public TaskCompletionSource ReleaseSave { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SaveStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<ConversationTurnDto> Turns { get; } = [];
        public bool Support { get; set; }

        ConversationDto Dto() => new(ConversationId, "t", "Active", "Spine", Support, null, null, null, Turns.ToList());

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            Paths.Add(path);
            if (path.EndsWith("/turns"))
            {
                var body = await request.Content!.ReadFromJsonAsync<AddTurnRequest>(cancellationToken: ct);
                Added.Add((body!.Role, body.Content));
                Turns.Add(new ConversationTurnDto(Turns.Count + 1, body.Role, body.Content, DateTimeOffset.UtcNow));
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(Dto()) };
            }
            if (path.EndsWith("/next-question"))
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new NextInterviewQuestionDto("Who else was there that day?"))
                };
            if (path.EndsWith("/save-story"))
            {
                SaveStarted.TrySetResult();
                await ReleaseSave.Task.WaitAsync(ct);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new SaveSessionStoryResult(false, false, null))
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    readonly FakeApi _api = new();

    public InterviewQuestionLimitTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddDataProtection();
        Services.AddScoped<ProtectedSessionStorage>();
        Services.AddScoped<ProtectedLocalStorage>();
        Services.AddScoped<AuthState>();
        Services.AddScoped(sp => new ApiClient(
            new HttpClient(_api) { BaseAddress = new Uri("http://localhost/") },
            sp.GetRequiredService<AuthState>()));
    }

    static void Set(Interview page, string field, object? value) =>
        typeof(Interview).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(page, value);

    /// <summary>Renders a typed session that already has <paramref name="answered"/> user answers and an open question.</summary>
    IRenderedComponent<Interview> RenderTypedSession(int answered, bool support = false)
    {
        _api.Support = support;
        for (var i = 0; i < answered; i++)
        {
            _api.Turns.Add(new ConversationTurnDto(_api.Turns.Count + 1, "assistant", $"Question {i + 1}?", DateTimeOffset.UtcNow));
            _api.Turns.Add(new ConversationTurnDto(_api.Turns.Count + 1, "user", $"I remember the old kitchen, answer number {i + 1}.", DateTimeOffset.UtcNow));
        }
        _api.Turns.Add(new ConversationTurnDto(_api.Turns.Count + 1, "assistant", "One more question?", DateTimeOffset.UtcNow));

        var auth = Services.GetRequiredService<AuthState>();
        auth.SetAsync(new AuthResponse("test-token", "jordan@storytime.local", "Jordan", ArchiveId, Roles: ["User"])).GetAwaiter().GetResult();
        var cut = Render<Interview>();
        cut.InvokeAsync(() =>
        {
            var dto = new ConversationDto(ConversationId, "t", "Active", "Spine", support, null, null, null, _api.Turns.ToList());
            Set(cut.Instance, "conversation", dto);
            Set(cut.Instance, "cognitiveSupport", support);
            Set(cut.Instance, "showTypeReply", true);
            Set(cut.Instance, "typedSticky", true);
            Set(cut.Instance, "phase", "paused");
            Set(cut.Instance, "reply", "ok");
            typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(cut.Instance, null);
        }).GetAwaiter().GetResult();
        return cut;
    }

    Task SendTypedAsync(IRenderedComponent<Interview> cut) =>
        cut.InvokeAsync(() => (Task)typeof(Interview).GetMethod("SendTyped", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cut.Instance, null)!);

    [Theory]
    [InlineData(7, false)]
    [InlineData(4, true)]
    public async Task The_last_answer_gets_a_closing_reply_and_an_Interview_complete_notice_before_the_finish_card(int answeredBefore, bool support)
    {
        var cut = RenderTypedSession(answeredBefore, support);

        var send = SendTypedAsync(cut);
        await _api.SaveStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // The finish card has not appeared yet: the closing turn and the notice are on screen.
        cut.FindAll(".story-saved-card").Should().BeEmpty();
        var notice = cut.Find("p.interview-complete-notice");
        notice.TextContent.Should().Be(AriaInterviewPrompt.CompleteNotice);
        notice.GetAttribute("role").Should().Be("status");
        _api.Added.Should().Equal(("user", "ok"), ("assistant", AriaInterviewPrompt.ClosingReply));
        cut.Find("#interview-chat").TextContent.Should().Contain(AriaInterviewPrompt.ClosingReply);
        // The limit means no further question was requested from Aria.
        _api.Paths.Should().NotContain(p => p.EndsWith("/next-question"));

        _api.ReleaseSave.SetResult();
        await send;
        // Nothing worth saving in the fake result: the finish card replaces the notice.
        cut.WaitForAssertion(() => cut.FindAll("p.interview-complete-notice").Should().BeEmpty());
    }

    [Theory]
    [InlineData(6, false)]
    [InlineData(3, true)]
    public async Task An_answer_before_the_limit_still_gets_the_next_question_and_no_notice(int answeredBefore, bool support)
    {
        var cut = RenderTypedSession(answeredBefore, support);

        await SendTypedAsync(cut);

        _api.Added.Should().Equal(("user", "ok"), ("assistant", "Who else was there that day?"));
        _api.Paths.Should().NotContain(p => p.EndsWith("/save-story"));
        cut.FindAll("p.interview-complete-notice").Should().BeEmpty();
    }

    [Fact]
    public async Task Saying_done_before_the_limit_does_not_add_a_closing_reply()
    {
        var cut = RenderTypedSession(2);
        await cut.InvokeAsync(() => Set(cut.Instance, "reply", "I'm done"));

        var send = SendTypedAsync(cut);
        await _api.SaveStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        _api.ReleaseSave.SetResult();
        await send;

        _api.Added.Should().Equal(("user", "I'm done"));
        cut.FindAll("p.interview-complete-notice").Should().BeEmpty();
    }

    static Task InvokeAsync(IRenderedComponent<Interview> cut, string method, params object?[] args) =>
        cut.InvokeAsync(() =>
        {
            var m = typeof(Interview).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
                .Single(x => x.Name == method && x.GetParameters().Length == args.Length);
            return m.Invoke(cut.Instance, args) as Task ?? Task.CompletedTask;
        });

    static object? Get(Interview page, string field) =>
        typeof(Interview).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page);

    int SaveCalls => _api.Paths.Count(p => p.EndsWith("/save-story"));
    int ClosingTurns => _api.Added.Count(a => a.Role == "assistant" && a.Content == AriaInterviewPrompt.ClosingReply);

    [Fact]
    public async Task Tapping_Im_done_during_the_typed_closing_saves_once()
    {
        var cut = RenderTypedSession(7);
        var send = SendTypedAsync(cut);
        cut.WaitForAssertion(() => ClosingTurns.Should().Be(1));
        cut.Find("p.interview-complete-notice").Should().NotBeNull();

        // Header "I'm done" during the closing window.
        var done = InvokeAsync(cut, "Complete");
        await _api.SaveStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        _api.ReleaseSave.SetResult();
        await done;
        await send.WaitAsync(TimeSpan.FromSeconds(10));

        SaveCalls.Should().Be(1);
        ClosingTurns.Should().Be(1);
    }

    [Fact]
    public async Task Disposing_the_page_cancels_the_typed_closing_without_saving()
    {
        var cut = RenderTypedSession(7);
        var send = SendTypedAsync(cut);
        cut.WaitForAssertion(() => ClosingTurns.Should().Be(1));

        await cut.Instance.DisposeAsync();
        await send.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(300);

        SaveCalls.Should().Be(0);
    }

    [Fact]
    public async Task Save_for_later_during_the_typed_closing_does_not_save_afterwards()
    {
        var cut = RenderTypedSession(7);
        var send = SendTypedAsync(cut);
        cut.WaitForAssertion(() => ClosingTurns.Should().Be(1));

        await InvokeAsync(cut, "SaveForLaterAsync");
        await send.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(300);

        SaveCalls.Should().Be(0);
    }

    [Fact]
    public async Task Voice_pause_during_the_closing_finishes_instead_of_leaving_the_notice_stuck()
    {
        var cut = RenderTypedSession(7);
        using var loop = new CancellationTokenSource();
        var closing = cut.InvokeAsync(() => (Task)typeof(Interview)
            .GetMethod("CloseAtQuestionLimitAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(cut.Instance, [ArchiveId, loop.Token])!);
        cut.WaitForAssertion(() => ClosingTurns.Should().Be(1));
        cut.Find("p.interview-complete-notice").Should().NotBeNull();

        // PauseVoice -> StopVoiceLoopAsync cancels loopCts.
        loop.Cancel();
        await _api.SaveStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        _api.ReleaseSave.SetResult();
        await closing.WaitAsync(TimeSpan.FromSeconds(10));

        SaveCalls.Should().Be(1);
        cut.WaitForAssertion(() => cut.FindAll("p.interview-complete-notice").Should().BeEmpty());
    }

    [Fact]
    public async Task A_later_answer_at_the_cap_when_the_closing_line_is_already_the_last_turn_adds_no_second_closing_turn()
    {
        var cut = RenderTypedSession(8);
        await cut.InvokeAsync(() =>
        {
            _api.Turns.Add(new ConversationTurnDto(_api.Turns.Count + 1, "assistant", AriaInterviewPrompt.ClosingReply, DateTimeOffset.UtcNow));
            var dto = new ConversationDto(ConversationId, "t", "Active", "Spine", false, null, null, null, _api.Turns.ToList());
            Set(cut.Instance, "conversation", dto);
        });

        var send = SendTypedAsync(cut);
        await _api.SaveStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        _api.ReleaseSave.SetResult();
        await send;

        _api.Added.Should().Equal(("user", "ok"));
        SaveCalls.Should().Be(1);
    }

    [Theory]
    [InlineData(false, false, true, 1500)]
    [InlineData(true, false, true, 3000)]
    [InlineData(false, true, true, 3000)]
    [InlineData(false, false, false, 3000)]
    public async Task The_pause_before_the_finish_card_is_3s_for_support_elder_or_read_aloud_off_else_1_5s(bool support, bool elder, bool readAloud, int expectedMs)
    {
        var cut = RenderTypedSession(0);
        await cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "cognitiveSupport", support);
            Set(cut.Instance, "elderMode", elder);
            Set(cut.Instance, "readAloudEnabled", readAloud);
        });
        var delay = (TimeSpan)typeof(Interview).GetMethod("ClosingNoticeDelay", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cut.Instance, null)!;
        delay.TotalMilliseconds.Should().Be(expectedMs);
    }

    [Fact]
    public void The_notice_is_in_the_dock_not_the_extras_area_and_Another_picture_is_hidden_during_the_closing()
    {
        var cut = RenderTypedSession(7);
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "interviewComplete", true);
            Set(cut.Instance, "currentPhoto", new MediaAssetDto(Guid.NewGuid(), "Local", "x", "Cottage", null, null, null, true));
            typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cut.Instance, null);
        }).GetAwaiter().GetResult();

        cut.Find("#interview-dock p.interview-complete-notice").Should().NotBeNull();
        cut.Find(".interview-stage-extras").QuerySelector("p.interview-complete-notice").Should().BeNull();
        cut.Find(".interview-stage-head").TextContent.Should().NotContain("Another picture");
    }

    // --- For #170 (QA nits on #166) ---

    static bool HasContinueTalking(IRenderedComponent<Interview> cut) =>
        cut.FindAll("button").Any(b => b.TextContent.Trim() == "Continue talking");

    [Fact]
    public async Task Continue_talking_is_not_offered_while_the_interview_complete_notice_shows_but_is_before_the_limit()
    {
        var before = RenderTypedSession(3);
        HasContinueTalking(before).Should().BeTrue("a paused typed session offers Continue talking before the limit");

        var cut = RenderTypedSession(7);
        var send = SendTypedAsync(cut);
        await _api.SaveStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cut.Find("p.interview-complete-notice").Should().NotBeNull();
        HasContinueTalking(cut).Should().BeFalse("it could re-speak the closing and listen for an extra answer");
        cut.Find(".interview-stage-head").TextContent.Should().Contain("Save for later");

        _api.ReleaseSave.SetResult();
        await send;
    }

    [Fact]
    public void Continue_talking_is_not_offered_in_the_voice_paused_panel_once_the_interview_is_complete()
    {
        var cut = RenderTypedSession(7);
        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "showTypeReply", false);
            Set(cut.Instance, "typedSticky", false);
            Set(cut.Instance, "phase", "paused");
            typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cut.Instance, null);
        }).GetAwaiter().GetResult();
        HasContinueTalking(cut).Should().BeTrue("a paused voice session still offers it before the interview is complete");
        cut.FindAll(".interview-phone__hint").Should().NotBeEmpty();

        cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "interviewComplete", true);
            typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cut.Instance, null);
        }).GetAwaiter().GetResult();
        HasContinueTalking(cut).Should().BeFalse();
        cut.FindAll(".interview-phone__hint").Should().BeEmpty("the hint points at the button that is no longer shown");
    }

    [Fact]
    public async Task The_notice_is_a_status_with_its_own_class_and_the_busy_Send_label_stays_Sending()
    {
        var cut = RenderTypedSession(7);
        var send = SendTypedAsync(cut);
        await _api.SaveStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var notice = cut.Find("p.interview-complete-notice");
        notice.GetAttribute("role").Should().Be("status");
        var submit = cut.Find("#interview-type-composer button[type=submit]");
        submit.TextContent.Should().Be("Sending…");
        submit.HasAttribute("disabled").Should().BeTrue("the CSS keeps the busy (disabled) Send label on one line");
        _api.ReleaseSave.SetResult();
        await send;
    }

    // --- Review note 13301 on !120 (For #170), reworked by Follow-up to #170 (QA note 13361) ---

    static bool GetBool(Interview page, string field) => (bool)Get(page, field)!;

    [Fact]
    public async Task Hide_is_not_rendered_during_the_typed_closing_once_the_interview_is_complete()
    {
        var cut = RenderTypedSession(7);
        await cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "micSessionLive", true);
            typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cut.Instance, null);
        });
        cut.FindAll("#interview-type-composer .interview-hide-keyboard").Should().HaveCount(1, "a live mic still shows Hide next to Send before the closing");
        var send = SendTypedAsync(cut);
        await _api.SaveStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cut.Find("p.interview-complete-notice").Should().NotBeNull();

        cut.FindAll(".interview-hide-keyboard").Should().BeEmpty("Chief of Staff: no way back to voice once the interview is complete, like Continue talking");
        cut.Find("#interview-type-composer button[type=submit]").Should().NotBeNull("Send stays");
        JSInterop.Invocations.Select(i => i.Identifier).Should().NotContain("storytimeAcquireMic").And.NotContain("storytimeSpeechListen");
        ClosingTurns.Should().Be(1);

        _api.ReleaseSave.SetResult();
        await send;
    }

    [Fact]
    public async Task Hide_is_not_rendered_while_the_notice_is_stuck_after_a_failed_save()
    {
        var cut = RenderTypedSession(7);
        await cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "micSessionLive", true);
            Set(cut.Instance, "interviewComplete", true);
            Set(cut.Instance, "phase", "paused");
            typeof(Microsoft.AspNetCore.Components.ComponentBase).GetMethod("StateHasChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cut.Instance, null);
        });

        cut.Find("p.interview-complete-notice").Should().NotBeNull();
        cut.FindAll(".interview-hide-keyboard").Should().BeEmpty();
        cut.Find("#interview-type-composer button[type=submit]").Should().NotBeNull();
    }

    [Fact]
    public async Task A_stale_Hide_tap_after_the_interview_is_complete_changes_nothing()
    {
        var cut = RenderTypedSession(7);
        await cut.InvokeAsync(() =>
        {
            Set(cut.Instance, "micSessionLive", true);
            Set(cut.Instance, "interviewComplete", true);
            Set(cut.Instance, "phase", "paused");
        });

        await cut.InvokeAsync(() => (Task)typeof(Interview).GetMethod("HideKeyboardAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(cut.Instance, null)!);

        GetBool(cut.Instance, "showTypeReply").Should().BeTrue("no switch to the voice layout, so no jump to the top");
        GetBool(cut.Instance, "voiceLoopActive").Should().BeFalse("voice must not restart during the closing");
        JSInterop.Invocations.Select(i => i.Identifier).Should().NotContain("storytimeAcquireMic").And.NotContain("storytimeSpeechListen");
    }

}

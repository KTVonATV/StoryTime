using FluentAssertions;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

public class InterviewRecordingHudTests
{
    static readonly DateTimeOffset T0 = new(2026, 9, 3, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Mic_check_has_obvious_grant_and_deny_states()
    {
        var hud = new InterviewRecordingHud();
        hud.MicCheck.Should().Be(MicCheckStatus.Idle);
        hud.CanStartSession.Should().BeFalse();

        hud.BeginMicCheck();
        hud.MicCheck.Should().Be(MicCheckStatus.Checking);
        hud.MicCheckMessage.Should().Contain("Checking");

        hud.MicGranted();
        hud.MicCheck.Should().Be(MicCheckStatus.Granted);
        hud.CanStartSession.Should().BeTrue();
        hud.MicCheckMessage.Should().Contain("ready");

        hud.MicDenied("blocked from the microphone");
        hud.MicCheck.Should().Be(MicCheckStatus.Denied);
        hud.CanStartSession.Should().BeFalse();
        hud.MicCheckMessage.Should().Contain("blocked");

        hud.MicNeedsGesture();
        hud.MicCheck.Should().Be(MicCheckStatus.NeedGesture);
        hud.CanStartSession.Should().BeFalse();
        hud.MicCheckMessage.Should().Contain("Allow microphone");
    }


    [Fact]
    public void Mic_prompt_timeout_leaves_retry_and_type_path_not_stuck_checking()
    {
        var hud = new InterviewRecordingHud();
        hud.BeginMicCheck();
        hud.MicCheck.Should().Be(MicCheckStatus.Checking);

        hud.MicPromptTimedOut();
        hud.MicCheck.Should().Be(MicCheckStatus.NeedGesture);
        hud.CanStartSession.Should().BeFalse();
        hud.MicCheckMessage.Should().Contain("Allow microphone");
        hud.MicCheckMessage.Should().Contain("type");
    }

    [Fact]
    public void Pause_freezes_answer_timer_and_resume_continues_the_same_session()
    {
        var hud = new InterviewRecordingHud();
        hud.StartSessionClock(T0);
        hud.BeginAnswer(T0);
        hud.Tick(T0.AddSeconds(8));
        hud.AnswerElapsed(T0.AddSeconds(8)).Should().Be(TimeSpan.FromSeconds(8));

        hud.Pause(T0.AddSeconds(8));
        hud.SessionPaused.Should().BeTrue();
        hud.AnswerElapsed(T0.AddSeconds(30)).Should().Be(TimeSpan.FromSeconds(8));
        hud.SessionElapsed(T0.AddSeconds(30)).Should().Be(TimeSpan.FromSeconds(30));
        hud.HasSessionClock.Should().BeTrue();

        hud.Resume(T0.AddSeconds(30));
        hud.SessionPaused.Should().BeFalse();
        hud.Review.Should().Be(AnswerReviewStatus.Listening);
        hud.AnswerElapsed(T0.AddSeconds(34)).Should().Be(TimeSpan.FromSeconds(12));
        hud.FormatAnswerTimer(T0.AddSeconds(34)).Should().Be("0:12");
        hud.FormatSessionTimer(T0.AddMinutes(2)).Should().Be("2:00");
    }

    [Fact]
    public void Live_transcript_updates_while_listening_then_correction_is_what_Aria_uses()
    {
        var hud = new InterviewRecordingHud();
        hud.BeginAnswer(T0);
        hud.SetPartialTranscript("we lived on");
        hud.LiveTranscript.Should().Be("we lived on");
        hud.SetPartialTranscript("we lived on Clear Lake");
        hud.LiveTranscript.Should().Be("we lived on Clear Lake");

        hud.HearingFinished("we lived on Clear Fake");
        hud.Review.Should().Be(AnswerReviewStatus.Reviewing);
        hud.AsrTranscript.Should().Be("we lived on Clear Fake");
        hud.DraftAnswer.Should().Be("we lived on Clear Fake");
        hud.CanConfirm.Should().BeTrue();

        hud.StartEditing();
        hud.Editing.Should().BeTrue();
        hud.UpdateDraft("We lived on Clear Lake.");
        var confirmed = hud.ConfirmAnswer();
        confirmed.Outcome.Should().Be(ReviewOutcome.Confirmed);
        confirmed.Text.Should().Be("We lived on Clear Lake.");
        confirmed.Text.Should().NotBe(hud.AsrTranscript);

        InterviewRecordingHud.TextForAria("we lived on Clear Fake", "We lived on Clear Lake.")
            .Should().Be("We lived on Clear Lake.");
        InterviewRecordingHud.TextForAria("we lived on Clear Fake", "  ")
            .Should().Be("we lived on Clear Fake");
    }

    [Fact]
    public void Rerecord_discards_uncorrected_asr_and_does_not_confirm_it()
    {
        var hud = new InterviewRecordingHud();
        hud.StartSessionClock(T0);
        hud.BeginAnswer(T0);
        hud.HearingFinished("wrong words entirely");
        var again = hud.Rerecord();
        again.Outcome.Should().Be(ReviewOutcome.Rerecord);
        again.Text.Should().BeNull();
        hud.AsrTranscript.Should().BeEmpty();
        hud.DraftAnswer.Should().BeEmpty();
        hud.IsReviewing.Should().BeFalse();
        hud.HasSessionClock.Should().BeTrue();
    }

    [Fact]
    public void Empty_confirm_is_rejected_so_uncorrected_asr_is_not_forced_through()
    {
        var hud = new InterviewRecordingHud();
        hud.HearingFinished("something");
        hud.UpdateDraft("   ");
        hud.CanConfirm.Should().BeFalse();
        hud.ConfirmAnswer().Outcome.Should().Be(ReviewOutcome.Cancelled);
    }


    [Fact]
    public void Empty_STT_keeps_live_transcript_for_review()
    {
        var hud = new InterviewRecordingHud();
        hud.BeginAnswer(T0);
        hud.SetPartialTranscript("we lived on Clear Lake");
        hud.HearingFinished("  ");
        hud.Review.Should().Be(AnswerReviewStatus.Reviewing);
        hud.DraftAnswer.Should().Be("we lived on Clear Lake");
        hud.AsrTranscript.Should().Be("we lived on Clear Lake");
        hud.CanConfirm.Should().BeTrue();
    }

    [Fact]
    public void FormatClock_is_minute_second_for_the_HUD()
    {
        InterviewRecordingHud.FormatClock(TimeSpan.FromSeconds(0)).Should().Be("0:00");
        InterviewRecordingHud.FormatClock(TimeSpan.FromSeconds(9)).Should().Be("0:09");
        InterviewRecordingHud.FormatClock(TimeSpan.FromSeconds(75)).Should().Be("1:15");
        InterviewRecordingHud.FormatClock(TimeSpan.FromMinutes(12.5)).Should().Be("12:30");
    }
}

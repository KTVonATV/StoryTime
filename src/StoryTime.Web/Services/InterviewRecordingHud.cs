namespace StoryTime.Web.Services;

public enum MicCheckStatus
{
    Idle,
    Checking,
    Granted,
    Denied,
    NeedGesture
}

public enum AnswerReviewStatus
{
    Idle,
    Listening,
    Reviewing
}

public enum ReviewOutcome
{
    Confirmed,
    Rerecord,
    Cancelled
}

public readonly record struct ReviewResult(ReviewOutcome Outcome, string? Text);

/// <summary>
/// Visible recording HUD + live transcript + inline correction for Aria.
/// The draft (possibly edited) is the only text that should be persisted
/// as the user turn Aria and claim extraction read.
/// </summary>
public sealed class InterviewRecordingHud
{
    DateTimeOffset? sessionStartedAt;
    DateTimeOffset? answerStartedAt;
    DateTimeOffset? answerPausedAt;
    TimeSpan answerAccrued;

    public MicCheckStatus MicCheck { get; private set; } = MicCheckStatus.Idle;
    public string? MicCheckMessage { get; private set; }
    public bool SessionPaused { get; private set; }
    public AnswerReviewStatus Review { get; private set; } = AnswerReviewStatus.Idle;
    public string LiveTranscript { get; private set; } = "";
    public string AsrTranscript { get; private set; } = "";
    public string DraftAnswer { get; private set; } = "";
    public bool Editing { get; private set; }
    public DateTimeOffset? LastTick { get; private set; }

    public bool CanStartSession => MicCheck == MicCheckStatus.Granted;
    public bool CanConfirm => Review == AnswerReviewStatus.Reviewing && !string.IsNullOrWhiteSpace(DraftAnswer);
    public bool HasSessionClock => sessionStartedAt is not null;
    public bool IsReviewing => Review == AnswerReviewStatus.Reviewing;

    public void BeginMicCheck()
    {
        MicCheck = MicCheckStatus.Checking;
        MicCheckMessage = "Checking the microphone…";
    }

    public void MicGranted()
    {
        MicCheck = MicCheckStatus.Granted;
        MicCheckMessage = "Microphone is ready.";
    }

    public void MicDenied(string? message = null)
    {
        MicCheck = MicCheckStatus.Denied;
        MicCheckMessage = string.IsNullOrWhiteSpace(message)
            ? "This site is blocked from the microphone. You can type instead, or allow the mic and try again."
            : message.Trim();
    }

    public void MicNeedsGesture(string? message = null)
    {
        MicCheck = MicCheckStatus.NeedGesture;
        MicCheckMessage = string.IsNullOrWhiteSpace(message)
            ? "Tap Allow microphone so the browser can ask for the mic."
            : message.Trim();
    }

    /// <summary>
    /// Soft timeout while still Checking — never leave elders stuck on
    /// "Waiting for the browser mic prompt…" with no retry or Type path.
    /// </summary>
    public void MicPromptTimedOut(string? message = null)
    {
        MicNeedsGesture(string.IsNullOrWhiteSpace(message)
            ? "Still waiting for the browser mic prompt. Tap Allow microphone to try again, or type your answers."
            : message.Trim());
    }

    public void ResetMicCheck()
    {
        MicCheck = MicCheckStatus.Idle;
        MicCheckMessage = null;
    }

    public void StartSessionClock(DateTimeOffset now)
    {
        sessionStartedAt ??= now;
        SessionPaused = false;
        LastTick = now;
    }

    public void BeginAnswer(DateTimeOffset now)
    {
        Review = AnswerReviewStatus.Listening;
        LiveTranscript = "";
        AsrTranscript = "";
        DraftAnswer = "";
        Editing = false;
        answerStartedAt = now;
        answerPausedAt = null;
        answerAccrued = TimeSpan.Zero;
        SessionPaused = false;
        LastTick = now;
    }

    public void SetPartialTranscript(string? text)
    {
        if (Review != AnswerReviewStatus.Listening)
            return;
        LiveTranscript = (text ?? "").Trim();
    }

    public void HearingFinished(string asrText)
    {
        var asr = (asrText ?? "").Trim();
        // Prefer keeping HUD live text when STT/heard is empty (MediaRecorder path).
        if (string.IsNullOrWhiteSpace(asr) && !string.IsNullOrWhiteSpace(LiveTranscript))
            asr = LiveTranscript.Trim();
        AsrTranscript = asr;
        DraftAnswer = asr;
        LiveTranscript = asr;
        Editing = false;
        Review = AnswerReviewStatus.Reviewing;
        FreezeAnswerClock();
    }

    public void StartEditing()
    {
        if (Review != AnswerReviewStatus.Reviewing)
            return;
        Editing = true;
        if (string.IsNullOrWhiteSpace(DraftAnswer))
            DraftAnswer = AsrTranscript;
    }

    public void UpdateDraft(string? text)
    {
        if (Review != AnswerReviewStatus.Reviewing)
            return;
        DraftAnswer = text ?? "";
        Editing = true;
    }

    /// <summary>
    /// Confirmed text is what Aria and claim extraction must use — never the
    /// uncorrected ASR if the user edited it.
    /// </summary>
    public ReviewResult ConfirmAnswer()
    {
        if (Review != AnswerReviewStatus.Reviewing)
            return new ReviewResult(ReviewOutcome.Cancelled, null);
        var text = DraftAnswer.Trim();
        if (string.IsNullOrWhiteSpace(text))
            return new ReviewResult(ReviewOutcome.Cancelled, null);
        ClearAnswer();
        return new ReviewResult(ReviewOutcome.Confirmed, text);
    }

    public ReviewResult Rerecord()
    {
        ClearAnswer();
        Review = AnswerReviewStatus.Idle;
        return new ReviewResult(ReviewOutcome.Rerecord, null);
    }

    public ReviewResult CancelReview()
    {
        var wasReviewing = Review == AnswerReviewStatus.Reviewing;
        if (wasReviewing)
            FreezeAnswerClock();
        Review = AnswerReviewStatus.Idle;
        return new ReviewResult(ReviewOutcome.Cancelled, wasReviewing ? DraftAnswer : null);
    }

    public void Pause(DateTimeOffset now)
    {
        LastTick = now;
        if (!SessionPaused)
        {
            FreezeAnswerClock();
            SessionPaused = true;
        }
    }

    public void Resume(DateTimeOffset now)
    {
        LastTick = now;
        if (!SessionPaused)
            return;
        SessionPaused = false;
        if (Review == AnswerReviewStatus.Reviewing)
            return;
        if (answerStartedAt is not null || answerAccrued > TimeSpan.Zero)
            answerStartedAt = now;
        answerPausedAt = null;
        if (Review == AnswerReviewStatus.Idle)
            Review = AnswerReviewStatus.Listening;
    }

    public void Tick(DateTimeOffset now)
    {
        LastTick = now;
    }

    public void ResetSession()
    {
        MicCheck = MicCheckStatus.Idle;
        MicCheckMessage = null;
        SessionPaused = false;
        sessionStartedAt = null;
        ClearAnswer();
        LastTick = null;
    }

    public TimeSpan SessionElapsed(DateTimeOffset now)
    {
        if (sessionStartedAt is null)
            return TimeSpan.Zero;
        var end = now;
        if (end < sessionStartedAt)
            return TimeSpan.Zero;
        return end - sessionStartedAt.Value;
    }

    public TimeSpan AnswerElapsed(DateTimeOffset now)
    {
        var extra = TimeSpan.Zero;
        if (answerStartedAt is not null && !SessionPaused && Review != AnswerReviewStatus.Reviewing)
        {
            var end = now;
            if (end > answerStartedAt)
                extra = end - answerStartedAt.Value;
        }
        return answerAccrued + extra;
    }

    public string FormatAnswerTimer(DateTimeOffset now) => FormatClock(AnswerElapsed(now));

    public string FormatSessionTimer(DateTimeOffset now) => FormatClock(SessionElapsed(now));

    public static string FormatClock(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
            elapsed = TimeSpan.Zero;
        var total = (int)Math.Floor(elapsed.TotalSeconds);
        var minutes = total / 60;
        var seconds = total % 60;
        return $"{minutes}:{seconds:00}";
    }

    /// <summary>
    /// Persist this — not <see cref="AsrTranscript"/> — as the conversation turn.
    /// </summary>
    public static string TextForAria(string? asr, string? corrected)
    {
        var edit = (corrected ?? "").Trim();
        if (!string.IsNullOrWhiteSpace(edit))
            return edit;
        return (asr ?? "").Trim();
    }

    void FreezeAnswerClock()
    {
        if (answerStartedAt is null || SessionPaused)
            return;
        var now = LastTick ?? DateTimeOffset.UtcNow;
        if (now > answerStartedAt)
            answerAccrued += now - answerStartedAt.Value;
        answerStartedAt = null;
        answerPausedAt = now;
    }

    void ClearAnswer()
    {
        Review = AnswerReviewStatus.Idle;
        LiveTranscript = "";
        AsrTranscript = "";
        DraftAnswer = "";
        Editing = false;
        answerStartedAt = null;
        answerPausedAt = null;
        answerAccrued = TimeSpan.Zero;
    }
}

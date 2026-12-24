using System.Text.RegularExpressions;
using FluentAssertions;

namespace StoryTime.Web.Tests;

public class InterviewVoiceTests
{
    [Fact]
    public void Interview_Transcribes_Without_Applying_A_Duplicate_Turn()
    {
        var razor = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));
        razor.Should().Contain("TranscribeAsync(archiveId, conversationId: null");
        razor.Should().NotContain("TranscribeAsync(archiveId, conversationId,");
        razor.Should().Contain("OnSpeechStatus");
        razor.Should().Contain("transcribeUrl = \"/bff/transcribe\"");
        razor.Should().Contain("QuestionBank()");
        razor.Should().Contain("AriaInterviewPrompt.PassQuestions");
        razor.Should().Contain("AskAriaNextAsync");
        razor.Should().Contain("AriaInterviewPrompt.FallbackQuestion");
        razor.Should().Contain("AriaInterviewPrompt.MaxQuestions");
        razor.Should().Contain("Switch Interview back to Local (Ollama)");
        razor.Should().Contain("Another picture");
        razor.Should().Contain("SkipPhotoAsync");
        razor.Should().Contain("PhotoInterviewLanguage.IsSkipPhrase");
        razor.Should().Contain("interview-photo");
        razor.Should().Contain("skippedThisSession");
        razor.Should().NotContain("Whose voice do you still hear when you need advice?");
        razor.Should().Contain("phase == \"listening\" && voiceLoopActive");
        razor.Should().Contain("StartFreshInterview");
        razor.Should().Contain("BeginGateAsync");
        razor.Should().Contain("allowBrowserPrompt");
        razor.Should().Contain("storytimeHasRecentMicGesture");
        razor.Should().Contain("Talk with Aria");
        var login = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Login.razor"));
        login.Should().Contain("Remember me");
        login.Should().Contain("rememberMe");
        var authState = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Services", "AuthState.cs"));
        authState.Should().Contain("ProtectedLocalStorage");
        authState.Should().Contain("localStorage.setItem");
        razor.Should().Contain("AriaSessionIntent");
        razor.Should().Contain("InterviewSessionChooser");
        razor.Should().Contain("FindResumable");
        razor.Should().NotContain("IsOpenPass");
        razor.Should().Contain("OperationCanceledException");
        razor.Should().Contain("skipSpeakOnce");
        razor.Should().Contain("storytimeSpeechIsMicLive");
        razor.Should().Contain("SaveForLaterAsync");
        razor.Should().Contain("Save for later");
        var saveForLater = razor[razor.IndexOf("async Task SaveForLaterAsync()")..razor.IndexOf("async Task PreferTypeAsync()")];
        saveForLater.Should().NotContain("showDiscardCard");
        saveForLater.Should().Contain("LoadRecent");
        saveForLater.Should().NotContain("IsWorthSaving");
        razor.Should().Contain("HasUserAnswer");
        razor.Should().Contain("AbandonConversationAsync");
        razor.Should().Contain("showTypeReply = true");
        var chooser = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Services", "InterviewSessionChooser.cs"));
        chooser.Should().Contain("PickRecent");
        chooser.Should().Contain("latestOpenByPass");
        chooser.Should().Contain("IsFinishedStatus");
        chooser.Should().Contain("HasUserTurns");
        chooser.Should().Contain("FindResumable");
        razor.Should().Contain("Your session ended. Sign in to keep talking.");
        razor.Should().Contain("requireExistingMic = true");
        razor.Should().Contain("unauthorized");
        var speech = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "speech.js"));
        speech.Should().Contain("addEventListener(\"ended\"");
        speech.Should().Contain("unauthorized: true");
        speech.Should().Contain("requireExistingMic");
        speech.Should().Contain("createGain");
        speech.Should().Contain("mute.connect(ctx.destination)");
        speech.Should().Contain("resumePlaybackIfInterrupted");
        speech.Should().Contain("audio.muted = false");
        speech.Should().NotContain("audio.muted = true");
        speech.Should().Contain("Promise.resolve(api.ensureMic())");
        speech.Should().NotContain(".then(() => api.ensureMic())");
        speech.Should().Contain("Promise.resolve(ensureMic())");
        speech.Should().Contain("queryMicPermission");
        speech.Should().Contain("storytimeMicPermission");
        speech.Should().Contain("storytime.micGestureAt");
        speech.Should().Contain("storytimeHasRecentMicGesture");
        speech.Should().Contain("mic-denied");
        speech.Should().Contain("mic-needs-gesture");
        speech.Should().NotContain("Allow the mic, then tap");
        razor.Should().NotContain("Allow the mic, then tap");
        razor.Should().Contain("Tap Continue talking so Aria can hear you.");
        speech.Should().Contain("api.warmup()");
        speech.Should().Contain("startRecorder");
        speech.Should().Contain("new SpeechSynthesisUtterance(\" \")");
        speech.Should().Contain("audio/mp4");
        speech.Should().Contain("waitCanPlay");
        speech.Should().Contain("addEventListener(\"canplay\"");
        speech.Should().Contain("stopRecorder");
        speech.Should().Contain("hardwareUnlocked");
        speech.Should().Contain("setTimeout(queueSpeak, 60)");
        speech.Should().Contain("now - lastLevelAt < 200");
        speech.Should().Contain("ensureAudioCtxRunning");
        speech.Should().Contain("latencyHint: \"interactive\"");
        speech.Should().Contain("isAppleBrowser() ? 450");
        speech.Should().Contain("if (!blob.size)");
        speech.Should().Contain("VAD_ECHO_TAIL_MS_APPLE");
        speech.Should().Contain("pastEcho");
        speech.Should().Contain("not a valid MPEG-4 file");
        speech.Should().Contain("!isAppleBrowser() && typeof rec.requestData");
        speech.Should().Contain("addEventListener(\"loadeddata\"");
        speech.Should().Contain("setTimeout(done, 2500)");
        speech.Should().Contain("permanently silences");
        speech.Should().Contain("resolve(\"timeout\"), 2500");
        razor.Should().Contain("onpointerdown");
        razor.Should().Contain("FromMinutes(3)");
        razor.Should().Contain("FromMinutes(2)");
        var app = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "App.razor"));
        app.Should().Contain("class=\"storytime-playback\"");
        app.Should().NotContain("preload=\"auto\" hidden>");
        var apiClient = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Services", "ApiClient.cs"));
        apiClient.Should().Contain("speech/synthesize");
        apiClient.Should().Contain("FromSeconds(15)");
        var permissions = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "permissions.js"));
        permissions.Should().Contain("Promise.race");
        permissions.Should().Contain("navigator.serviceWorker.ready");
        permissions.Should().NotContain("navigator.serviceWorker.controller");
        razor.Should().Contain("interview-phone");
        razor.Should().Contain("StartTalkAsync");
        razor.Should().Contain("OnPartialTranscript");
        razor.Should().Contain("ConfirmHeardAsync");
        razor.Should().Contain("InterviewRecordingHud.TextForAria");
        razor.Should().Contain("That’s not what I said");
        razor.Should().Contain("Re-record this answer");
        razor.Should().Contain("interview-correction");
        razor.Should().Contain("correctionBox.FocusAsync");
        razor.Should().Contain("heard = InterviewRecordingHud.TextForAria");
        razor.Should().Contain("AddTurnRequest(\"user\", heard)");
        razor.Should().Contain("Can't hear Aria?");
        razor.Should().Contain("aria-label=\"Tap if you can’t hear Aria\"");
        razor.Should().Contain("Begin session");
        razor.Should().Contain("Allow microphone");
        razor.Should().Contain("Check your microphone");
        razor.Should().Contain("MicPromptTimedOut");
        razor.Should().Contain("Type my answers");
        razor.Should().Contain("micCheckAttempt");
        speech.Should().Contain("mic-timeout");
        speech.Should().Contain("invalidateInFlightSession");
        speech.Should().Contain("storytimeInvalidateMicSession");
        razor.Should().Contain("storytimeInvalidateMicSession");
        // Retry/Allow after soft-timeout must not join a nearly-expired ensureMic race.
        speech.Should().Contain("if (!liveTracks(mediaStream).length)");
        speech.Should().Contain("invalidateInFlightSession()");

        razor.Should().Contain("storytimeSpeechMonitorLevel");
        speech.Should().Contain("OnPartialTranscript");
        speech.Should().Contain("startLiveTranscript");
        speech.Should().Contain("monitorLevel");
        speech.Should().Contain("stopMonitor");
        speech.Should().Contain("disconnectVad");
        speech.Should().Contain("now - lastLevelAt < 200");
        razor.Should().Contain("HeardOrLiveTranscript");
        razor.Should().Contain("Your story is saved");
        razor.Should().Contain("ApplySavedCard");
        razor.Should().Contain("Open in Archive");
        var sendTyped = razor[razor.IndexOf("async Task SendTyped()")..razor.IndexOf("async Task Complete()")];
        sendTyped.Should().Contain("MarkWrappingUp()");
        sendTyped.Should().Contain("await Complete()");
        // Typed Send must visibly clear/submit/advance (not hang silent on AskAria).
        sendTyped.Should().Contain("busyTyped");
        sendTyped.Should().Contain("phase = \"thinking\"");
        sendTyped.Should().Contain("InvokeAsync(StateHasChanged)");
        sendTyped.Should().Contain("ScrollChatAsync()");
        sendTyped.Should().Contain("reply = \"\"");
        razor.Should().Contain("busyTyped ? \"Sending…\" : \"Send\"");
        razor.Should().Contain("disabled=\"@busyTyped\"");
        var saveStory = razor[razor.IndexOf("async Task SaveStoryAsync(bool force)")..razor.IndexOf("async Task DiscardSessionAsync()")];
        saveStory.Should().Contain("ApplySavedCard(outcome.Story)");
        saveStory.Should().Contain("InvokeAsync(StateHasChanged)");
        saveStory.Should().Contain("TryRecoverSavedCardAsync");
        saveStory.Should().Contain("PersistSavedCardAsync");
        razor.Should().Contain("TryRestoreSavedCardAsync");
        razor.Should().Contain("@if (savedStory is not null)");
        razor.Should().Contain("else if (conversation is null && !inGate && !inMicCheck)");
        var speakPause = razor[razor.IndexOf("async Task SpeakThenPauseTypedAsync")..razor.IndexOf("void ClearSavedCard()")];
        speakPause.Should().Contain("savedStory is not null");
        speakPause.Should().Contain("phase is \"complete\"");
        speakPause.Should().Contain("preferredMode");
        speakPause.Should().Contain("showTypeReply");
        var startType = razor[razor.IndexOf("async Task StartTypeModeAsync()")..razor.IndexOf("async Task StartPhotoWithSelectionAsync()")];
        startType.Should().Contain("StartInterviewCore(AriaStoryMode.Interview)");
        startType.Should().NotContain("BeginGateAsync");
        startType.Should().Contain("preferredMode = \"type\"");
        var startCore = razor[razor.IndexOf("async Task StartInterviewCore(AriaStoryMode mode)")..razor.IndexOf("async Task ApplyModeQueryAsync()")];
        startCore.Should().Contain("forceTyped");
        startCore.Should().Contain("!forceTyped && (micSessionLive");
        // Type / non-photo must drop the photo plan so Aria does not ask about a missing picture.
        startCore.Should().Contain("plan = null");
        startCore.Should().Contain("Type / non-photo");
        razor.Should().Contain("PhotoPlanActive");
        razor.Should().Contain("!PhotoPlanActive || plan?.Questions is not { Count: > 0 }");
        saveForLater.Should().NotContain("ApplySavedCard");
        saveForLater.Should().NotContain("SaveStoryAsync");
        saveForLater.Should().Contain("NewInterview");
        razor.Should().Contain("Resume saved session");
        razor.Should().Contain("interview-resume-preview");
        razor.Should().Contain("Continue last session");
        razor.Should().Contain("Start a new one");
        razor.Should().Contain("GateContinueSessionAsync");
        razor.Should().Contain("LooksLikeStoryStart");
        var beginGate = razor[razor.IndexOf("async Task BeginGateAsync")..razor.IndexOf("void AppendGateTurn")];
        beginGate.Should().Contain("preferredMode");
        beginGate.Should().Contain("StartInterviewCore(AriaStoryMode.Interview)");
        var skipMic = razor[razor.IndexOf("async Task SkipMicAndTypeAsync()")..razor.IndexOf("void StartHudClock()")];
        skipMic.Should().Contain("preferredMode = \"type\"");
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));
        css.Should().Contain(".interview-phone");
        css.Should().Contain(".interview-wave");
        // Typed composer must stay reachable under the HUD (not buried below the fold) (#27).
        razor.Should().Contain("interview-type-composer");
        razor.Should().Contain("interview-live--typed");
        razor.Should().Contain("interview-stage--typed");
        // Classes must land on the live HUD session (phone + composer), not the saved-story card.
        var phoneIdx = razor.IndexOf("class=\"interview-phone\"", StringComparison.Ordinal);
        phoneIdx.Should().BeGreaterThan(0);
        var liveSectionStart = razor.LastIndexOf("<section class=\"interview-live", phoneIdx);
        liveSectionStart.Should().BeGreaterThan(0);
        var liveSectionHead = razor.Substring(liveSectionStart, Math.Min(280, razor.Length - liveSectionStart));
        liveSectionHead.Should().Contain("interview-live--typed");
        liveSectionHead.Should().Contain("interview-stage--typed");
        // End marker instead of a fixed 20,000-character window: the window kept overflowing as markup
        // was added. The composer must be inside the live section, after its start and before the
        // section closes.
        var composerIdx = razor.IndexOf("interview-type-composer", liveSectionStart, StringComparison.Ordinal);
        composerIdx.Should().BeGreaterThan(liveSectionStart);
        var liveSectionEnd = razor.IndexOf("</section>", liveSectionStart, StringComparison.Ordinal);
        liveSectionEnd.Should().BeGreaterThan(composerIdx, "the composer is inside the live section");
        // Saved-story card must not carry the typed HUD modifiers.
        var savedCardIdx = razor.IndexOf("story-saved-card", StringComparison.Ordinal);
        savedCardIdx.Should().BeGreaterThan(0);
        var savedSectionStart = razor.LastIndexOf("<section class=\"interview-live", savedCardIdx);
        savedSectionStart.Should().BeGreaterThan(0);
        var savedSectionHead = razor.Substring(savedSectionStart, Math.Min(220, razor.Length - savedSectionStart));
        savedSectionHead.Should().NotContain("interview-live--typed");
        savedSectionHead.Should().NotContain("interview-stage--typed");
        css.Should().Contain(".interview-type-composer");
        // Composer is never pinned over content (#27 follow-up): base rule is position: static.
        RuleIn(css, "\n.interview-type-composer {").Should().Contain("position: static").And.NotContain("position: sticky");
        css.Should().Contain(".interview-live--typed .interview-wave");
        css.Should().Contain("max-height: min(36vh, 18rem)");
        css.Should().Contain("calc(4.25rem + env(safe-area-inset-bottom");
        css.Should().Contain("calc(3.35rem + env(safe-area-inset-bottom");
        (css.Count('{') - css.Count('}')).Should().Be(0);
        var hud = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Services", "InterviewRecordingHud.cs"));
        hud.Should().Contain("TextForAria");
        hud.Should().Contain("MicCheckStatus.Granted");
    }
    /// <summary>
    /// #27 QA 11-06 (after !69/!70): on ~844×390 landscape the sticky composer overlapped the
    /// session subtitle, the textbox sat under the bottom nav and Send was off-screen; on
    /// portrait it floated under the session title instead of under the HUD.
    /// </summary>
    [Fact]
    public void Typed_composer_sits_in_flow_under_the_hud_on_phones_and_is_revealed_above_the_bottom_nav()
    {
        var razor = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));
        var speech = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "speech.js"));
        var reveal = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Services", "TypedComposerReveal.cs"));

        // Markup: one dock holds HUD → chat → Type a reply composer, in that order.
        var dockIdx = razor.IndexOf("<div class=\"interview-dock\" id=\"interview-dock\">", StringComparison.Ordinal);
        dockIdx.Should().BeGreaterThan(0);
        var phoneIdx = razor.IndexOf("<div class=\"interview-phone\"", StringComparison.Ordinal);
        var chatIdx = razor.IndexOf("id=\"interview-chat\"", StringComparison.Ordinal);
        var composerIdx = razor.IndexOf("<form class=\"grid interview-type-composer\" id=\"interview-type-composer\"", StringComparison.Ordinal);
        phoneIdx.Should().BeGreaterThan(dockIdx);
        chatIdx.Should().BeGreaterThan(phoneIdx);
        composerIdx.Should().BeGreaterThan(chatIdx);
        // Review note 12885: the "Nothing to keep yet" card moved above the dock, into the
        // .interview-stage-extras scroll area, so on typed phones it keeps its natural height.
        var discardIdx = razor.IndexOf("@if (showDiscardCard)", StringComparison.Ordinal);
        discardIdx.Should().BeGreaterThan(0);
        discardIdx.Should().BeLessThan(dockIdx);
        // The dock closes after the composer (balanced divs inside).
        // Walk divs from the dock opening to its matching close; the composer must be inside.
        var depth = 0;
        var dockEnd = -1;
        foreach (Match m in Regex.Matches(razor[dockIdx..], @"<div\b|</div>"))
        {
            depth += m.Value == "</div>" ? -1 : 1;
            if (depth == 0) { dockEnd = dockIdx + m.Index; break; }
        }
        dockEnd.Should().BeGreaterThan(composerIdx);

        // Code: reveal on first typed render and instead of the chat scroll in type mode.
        razor.Should().Contain("storytimeRevealTypedComposer");
        var afterRender = razor[razor.IndexOf("protected override async Task OnAfterRenderAsync", StringComparison.Ordinal)..];
        afterRender.Should().Contain("TypedComposerVisible");
        afterRender.Should().Contain("RevealTypedComposerAsync()");
        var scrollChat = razor[razor.IndexOf("async Task ScrollChatAsync()", StringComparison.Ordinal)..razor.IndexOf("bool TypedComposerVisible", StringComparison.Ordinal)];
        scrollChat.Should().Contain("TypedComposerReveal.Revealed");
        scrollChat.Should().Contain("\"interview-chat\"");

        // JS contract matches the enum, is phone-only, and clears the fixed bottom nav.
        reveal.Should().Contain("Missing = -1");
        reveal.Should().Contain("NotNarrow = 0");
        reveal.Should().Contain("Revealed = 1");
        var fnIdx = speech.IndexOf("window.storytimeRevealTypedComposer = (afterTurn)", StringComparison.Ordinal);
        fnIdx.Should().BeGreaterThanOrEqualTo(0);
        // Include the helpers above the entry point (phone check, nav limit, lift).
        var fn = speech[..speech.IndexOf("\n})();", fnIdx, StringComparison.Ordinal)];
        fn.Should().Contain("matchMedia(\"(max-width: 900px)\")");
        fn.Should().Contain("return -1");
        fn.Should().Contain("return 0");
        fn.Should().Contain("return 1");
        fn.Should().Contain("interview-dock");
        fn.Should().Contain(".mobile-bottom-nav");
        fn.Should().Contain("scrollBy");

        // CSS ≤900px: composer is no longer a sticky overlay; dock is a column under the header.
        var phoneBlock = MediaBlockContaining(css, "@media (max-width: 900px) {", ".interview-live--typed .interview-dock");
        var composerRule = RuleIn(phoneBlock, "    .interview-type-composer {");
        composerRule.Should().Contain("position: static");
        composerRule.Should().NotContain("position: sticky");
        composerRule.Should().NotContain("bottom: calc(");
        RuleIn(phoneBlock, "    .interview-live--typed .interview-dock {").Should().Contain("scroll-margin-top");

        // CSS landscape: composer beside the compact HUD so Send fits in ~300px of content.
        var landscape = MediaBlockContaining(css, "@media (max-width: 900px) and (max-height: 500px) {", ".interview-live--typed .interview-dock");
        RuleIn(landscape, "    .interview-live--typed .interview-dock {").Should().Contain("grid-template-columns");
        var side = RuleIn(landscape, "    .interview-live--typed .interview-dock > .interview-type-composer {");
        side.Should().Contain("grid-column: 2");
        side.Should().Contain("grid-row: 1 / span 4");
        landscape.Should().NotContain("bottom: calc(3.35rem");

        // Desktop: dock is layout-transparent.
        RuleIn(css, "\n.interview-dock {").Should().Contain("display: contents");
        (css.Count('{') - css.Count('}')).Should().Be(0);
    }

    static int CountOf(string haystack, string needle)
    {
        var n = 0;
        for (var i = haystack.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = haystack.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
            n++;
        return n;
    }

    static string MediaBlockContaining(string css, string mediaHead, string marker)
    {
        for (var start = css.IndexOf(mediaHead, StringComparison.Ordinal); start >= 0; start = css.IndexOf(mediaHead, start + 1, StringComparison.Ordinal))
        {
            var depth = 0;
            for (var i = css.IndexOf('{', start); i < css.Length; i++)
            {
                if (css[i] == '{') depth++;
                else if (css[i] == '}' && --depth == 0)
                {
                    var block = css[start..(i + 1)];
                    if (block.Contains(marker, StringComparison.Ordinal)) return block;
                    break;
                }
            }
        }
        throw new InvalidOperationException($"No {mediaHead} block contains {marker}");
    }

    static string RuleIn(string css, string selectorHead)
    {
        var idx = css.IndexOf(selectorHead, StringComparison.Ordinal);
        idx.Should().BeGreaterThanOrEqualTo(0, $"expected rule {selectorHead.Trim()}");
        return css[idx..(css.IndexOf('}', idx) + 1)];
    }
    /// <summary>
    /// #27 follow-up: at 1280×800 the pinned (sticky) Type a reply box floated over the HUD
    /// and chat. Reviewer note on !80: each typed turn pulled the page back down to the
    /// composer even when the user had scrolled up to reread.
    /// </summary>
    [Fact]
    public void Typed_composer_is_not_pinned_on_desktop_and_turns_do_not_yank_a_user_who_scrolled_up()
    {
        var razor = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));
        var speech = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "speech.js"));
        var reveal = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Services", "TypedComposerReveal.cs"));

        // No sticky/bottom-pinned composer rule anywhere (desktop base rule included).
        var idx = 0;
        var rules = 0;
        while ((idx = css.IndexOf(".interview-type-composer {", idx, StringComparison.Ordinal)) >= 0)
        {
            var rule = css[idx..(css.IndexOf('}', idx) + 1)];
            rule.Should().NotContain("position: sticky");
            rule.Should().NotContain("bottom: calc(");
            rules++;
            idx += 10;
        }
        rules.Should().BeGreaterThanOrEqualTo(2);

        // Turn scrolls are conditional on where the user is.
        reveal.Should().Contain("Skipped = 2");
        razor.Should().Contain("RevealTypedComposerAsync(afterTurn: true)");
        razor.Should().Contain("TypedComposerReveal.Skipped");
        razor.Should().Contain("\"storytimeRevealTypedComposer\", afterTurn");
        var onRender = razor[razor.IndexOf("protected override async Task OnAfterRenderAsync", StringComparison.Ordinal)..];
        onRender.Should().Contain("RevealTypedComposerAsync()");
        onRender.Should().NotContain("afterTurn: true");

        var fnIdx = speech.IndexOf("window.storytimeRevealTypedComposer = (afterTurn)", StringComparison.Ordinal);
        fnIdx.Should().BeGreaterThan(0);
        var head = speech[..fnIdx];
        head.Should().Contain("addEventListener(\"scroll\"");
        head.Should().Contain("(nearBottom() || composerInView())");
        head.Should().Contain("const movedUp = window.scrollY < lastScrollY - 2;");
        var fn = speech[fnIdx..speech.IndexOf("\n    };\n})();", fnIdx, StringComparison.Ordinal)];
        fn.Should().Contain("if (afterTurn && !followingBottom && !composerInView())");
        // The skip check comes before any scrolling.
        fn.IndexOf("return 2;", StringComparison.Ordinal).Should().BeLessThan(fn.IndexOf("scrollIntoView", StringComparison.Ordinal));
        fn.IndexOf("return 2;", StringComparison.Ordinal).Should().BeLessThan(fn.IndexOf("scrollTop", StringComparison.Ordinal));
        (css.Count('{') - css.Count('}')).Should().Be(0);
    }

    [Fact]
    public void First_reveal_keeps_watching_layout_so_late_growth_cannot_push_Send_under_the_bottom_nav()
    {
        var speech = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "speech.js"));
        // #27 QA 12-09: on first load the reveal ran once; content that grew afterwards pushed
        // Send under the fixed bottom nav (elder ON: Send at y≈921, nav top ≈778).
        speech.Should().Contain("function liftComposerAboveNav(composer)");
        speech.Should().Contain("composer.getBoundingClientRect().bottom - (navLimit() - GAP)");
        speech.Should().Contain("function watchSettling(composer)");
        speech.Should().Contain("new ResizeObserver(recheck)");
        // Follow-up to #27 (QA 12-09): the watch now also runs after follow-up turns.
        speech.Should().Contain("        watchSettling(composer);");
        speech.Should().NotContain("if (!afterTurn) watchSettling(composer);");
        speech.Should().Contain("window.addEventListener(\"touchmove\", onUserScroll");
    }

    [Fact]
    public void Follow_up_turns_keep_watching_and_a_user_who_scrolled_up_is_not_pulled_down()
    {
        var speech = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "speech.js"));
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));

        // The layout watch is (re)started after every reveal, not only the first one, and has no
        // 3.5 s cut-off, so growth after a typed turn still lifts the composer above the nav.
        var revealIdx = speech.IndexOf("window.storytimeRevealTypedComposer = (afterTurn)", StringComparison.Ordinal);
        var reveal = speech[revealIdx..speech.IndexOf("\n    };\n})();", revealIdx, StringComparison.Ordinal)];
        reveal.Should().Contain("watchSettling(composer);");
        speech.Should().NotContain("setTimeout(stop, 3500)");
        speech.Should().Contain("visualViewport.addEventListener(\"resize\", recheck)");

        // Skipped follow-up (user scrolled up) stops the watch.
        var skipIdx = reveal.IndexOf("if (afterTurn && !followingBottom && !composerInView())", StringComparison.Ordinal);
        skipIdx.Should().BeGreaterThan(0);
        reveal[skipIdx..reveal.IndexOf("return 2;", skipIdx, StringComparison.Ordinal)].Should().Contain("settleStop()");

        // "In view" means Send itself is fully above the nav, not a sliver of the composer.
        speech.Should().Contain("button[type=\"submit\"]");
        speech.Should().Contain("return r.top >= 0 && r.bottom <= navLimit();");

        // The page only moves when the composer is under the nav.
        reveal.Should().Contain("if (composer.getBoundingClientRect().bottom > navLimit() - GAP)");

        // User scrolls are distinguished from the script's own scrolls.
        speech.Should().Contain("if (performance.now() < programmaticUntil) { lastScrollY = window.scrollY; return; }");

        // Typed phone sessions: the transcript flows in the page instead of a nested scroll box.
        var rule = css.IndexOf("@media (max-width: 900px) and (min-height: 501px) {\n    .interview-live--typed .chat#interview-chat {\n        max-height: none;", StringComparison.Ordinal);
        rule.Should().BeGreaterThan(0);
        css[rule..css.IndexOf("}\n}", rule, StringComparison.Ordinal)].Should().Contain("overflow-y: visible");

        // Review note 12772: the unbounded rule must not apply to phone landscape, which keeps
        // the bounded 9rem chat so the newest reply stays visible.
        css.Should().NotContain("@media (max-width: 900px) {\n    .interview-live--typed .chat#interview-chat {\n        max-height: none;");
        var land = MediaBlockContaining(css, "@media (max-width: 900px) and (max-height: 500px) {", ".interview-live--typed .chat#interview-chat");
        RuleIn(land, "    .interview-live--typed .chat#interview-chat {").Should().Contain("max-height: 9rem");
        land.Should().NotContain("max-height: none");
    }

    /// <summary>
    /// #27 round 4 (QA note 12844): typed phones, portrait AND landscape, are a fixed-height
    /// flex column sized to the dynamic viewport. The page itself doesn't scroll; the chat is
    /// the single scroller; the composer stays in flow at the bottom of the column above the
    /// bottom nav. A small chat-only follow keeps the newest bubble in view unless the user
    /// scrolled the chat up, and never moves the page.
    /// </summary>
    [Fact]
    public void Typed_phone_interview_is_a_viewport_height_column_with_the_chat_as_its_only_scroller()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));
        var speech = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "speech.js"));

        var r4 = css.IndexOf("/* #27 round 4 (QA note 12844)", StringComparison.Ordinal);
        r4.Should().BeGreaterThan(0);
        var block = css[r4..];

        // Both orientations: one (max-width: 900px) media block, no min-height split.
        block.Should().Contain("@media (max-width: 900px) {");

        // The page is locked to the dynamic viewport; header and bottom nav keep their space.
        RuleIn(block, "    .shell:has(.interview-live--typed) {").Should()
            .Contain("height: 100dvh;").And.Contain("overflow: hidden;")
            .And.Contain("padding-bottom: calc(4.25rem + env(safe-area-inset-bottom, 0px));");
        block.Should().Contain("html:has(.interview-live--typed),");

        // Column chain down to the dock.
        RuleIn(block, "    .stage:has(.interview-live--typed) {").Should().Contain("display: flex;").And.Contain("flex-direction: column;");
        RuleIn(block, "    .interview-live--typed .interview-dock {").Should().Contain("display: flex;").And.Contain("min-height: 0;");

        // The chat is the single scroller.
        RuleIn(block, "    .interview-live--typed .chat#interview-chat {").Should()
            .Contain("flex: 1 1 auto;").And.Contain("min-height: 0;").And.Contain("max-height: none;").And.Contain("overflow-y: auto;");

        // The composer stays in normal flow (not fixed/sticky) under the chat.
        var composer = RuleIn(block, "    .interview-live--typed .interview-type-composer {");
        composer.Should().Contain("position: static;");
        composer.Should().NotContain("position: fixed").And.NotContain("position: sticky");

        // Scoped to typed sessions, so voice sessions and desktop are untouched.
        block.Should().NotContain(".interview-live {");

        // Chief of Staff on !102: the Elder / Captions / Read aloud toggle row stays on typed
        // phones as a compact, fixed-height flex item; the transcript stays the only scroller.
        // Review note 12877: targeted hides only (status + captions); no hide-all of stage children.
        block.Should().Contain(".interview-live--typed .interview-stage > .interview-status,");
        block.Should().Contain(".interview-live--typed .interview-stage > .interview-captions {");
        block.Should().NotContain(":not(.interview-dock)");
        RuleIn(block, "    .interview-live--typed .interview-stage > .interview-live-prefs {").Should()
            .Contain("flex: 0 0 auto;").And.Contain("flex-wrap: nowrap;");

        // Chat-only follow: typed phones return before the old page reveal/lift runs.
        var fn = speech.IndexOf("window.storytimeRevealTypedComposer = (afterTurn)", StringComparison.Ordinal);
        var early = speech.IndexOf("if (typedPhoneLayout()) {", fn, StringComparison.Ordinal);
        var old = speech.IndexOf("if (afterTurn && !followingBottom && !composerInView())", fn, StringComparison.Ordinal);
        early.Should().BeGreaterThan(fn);
        early.Should().BeLessThan(old);
        var branch = speech[early..speech.IndexOf("return 1;", early, StringComparison.Ordinal)];
        branch.Should().Contain("stickChatToBottom(chat)").And.NotContain("scrollTo").And.NotContain("scrollIntoView").And.NotContain("liftComposerAboveNav");

        // The user's own chat scroll decides whether new bubbles keep following.
        speech.Should().Contain("chatFollow = chat.scrollHeight - chat.scrollTop - chat.clientHeight < 40;");
    }

    /// <summary>
    /// Review note 12877 on !102: the typed-phone rule that hid every other direct child of
    /// .interview-stage also hid the "Nothing to keep yet" finish card (Discard / Save what we
    /// have), the photo and photo panel, "Saving your story…" and save errors. Only the voice
    /// HUD, the status line and captions may be hidden on typed phones.
    /// </summary>
    [Fact]
    public void Typed_phone_hides_only_voice_hud_status_and_captions_not_finish_card_photo_or_errors()
    {
        var razor = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));

        // Markup: these are direct children of the live stage.
        razor.Should().Contain("<div class=\"story-saved-card\" role=\"status\">");
        razor.Should().Contain("<figure class=\"interview-photo\">");
        razor.Should().Contain("<PhotoInferencePanel ");
        razor.Should().Contain("<PaneProgress Label=\"Saving your story…\" />");
        razor.Should().Contain("<p class=\"error\">@startError</p>");

        // CSS: no rule inside the typed-phone block may hide them, and no :not() hide-all.
        var r4 = css.IndexOf("/* #27 round 4 (QA note 12844)", StringComparison.Ordinal);
        r4.Should().BeGreaterThan(0);
        var block = Regex.Replace(css[r4..], @"/\*.*?\*/", "", RegexOptions.Singleline);
        block.Should().NotContain(":not(.interview-dock)");

        var hidden = new List<string>();
        foreach (Match m in Regex.Matches(block, @"([^{}]+)\{[^{}]*display:\s*none[^{}]*\}"))
        {
            foreach (var sel in m.Groups[1].Value.Split(','))
            {
                var t = sel.Trim();
                if (t.Length > 0 && !t.StartsWith("@") && !t.StartsWith("/*")) hidden.Add(t);
            }
        }
        hidden.Should().NotBeEmpty();
        foreach (var keep in new[] { "story-saved-card", "interview-photo", "photo-inference-panel", "pane-progress", "\"error\"", ".error" })
        {
            // Ignore :has(...) conditions: they test whether a block is present, they don't hide it.
            // Exception (follow-up to #27, QA 12900): the photo and its suggestions collapse only while
            // the finish card shows, so the card is in view.
            hidden.Where(h => !(h.Contains(":has(> .story-saved-card)", StringComparison.Ordinal)
                                && (keep == "interview-photo" || keep == "photo-inference-panel")))
                .Where(h => Regex.Replace(h, @":has\([^)]*\)", "").Contains(keep.Trim('"'), StringComparison.Ordinal))
                .Should().BeEmpty($"typed-phone rules must not hide {keep}");
        }

        // The targeted hides are present: status line, captions, voice HUD.
        hidden.Should().Contain(h => h.EndsWith(".interview-status", StringComparison.Ordinal));
        hidden.Should().Contain(h => h.EndsWith(".interview-captions", StringComparison.Ordinal));
        hidden.Should().Contain(h => h.Contains(".interview-dock > .interview-phone", StringComparison.Ordinal));
    }

    /// <summary>
    /// Review note 12885 on !102: the under-365px grid put the dock, photo, photo panel, finish
    /// card, error and progress bar in one grid row (overlap), and the photo/panel/progress/error/
    /// finish card could shrink to slivers while the dock held 45%. Now those blocks sit in
    /// .interview-stage-extras, a scrollable column between the prefs row and the dock, keep
    /// their natural height, and the chat gives up space. Layout can't be computed in a unit
    /// test (no browser in CI), so this checks the markup structure and the sizing rules.
    /// </summary>
    [Fact]
    public void Typed_phone_status_and_action_blocks_share_a_scrollable_extras_area_and_keep_natural_height()
    {
        var razor = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));
        var css = Regex.Replace(File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css")), @"/\*.*?\*/", "", RegexOptions.Singleline);

        // Markup: one wrapper starts after the prefs row and ends after the finish card, before the dock.
        var prefs = razor.IndexOf("<div class=\"interview-live-prefs\"", StringComparison.Ordinal);
        var extras = razor.IndexOf("<div class=\"interview-stage-extras\">", StringComparison.Ordinal);
        var photo = razor.IndexOf("<figure class=\"interview-photo\">", StringComparison.Ordinal);
        var panel = razor.IndexOf("<PhotoInferencePanel ", StringComparison.Ordinal);
        var progress = razor.IndexOf("<PaneProgress Label=\"Saving your story…\" />", StringComparison.Ordinal);
        var card = razor.IndexOf("<h3>Nothing to keep yet</h3>", StringComparison.Ordinal);
        var dock = razor.IndexOf("<div class=\"interview-dock\" id=\"interview-dock\">", StringComparison.Ordinal);
        extras.Should().BeGreaterThan(prefs);
        foreach (var inside in new[] { photo, panel, progress, card })
        {
            inside.Should().BeGreaterThan(extras);
            inside.Should().BeLessThan(dock);
        }

        // CSS: no grid on the typed stage (no shared grid rows), no 45% dock minimum.
        css.Should().NotContain("min-height: 45%");
        foreach (Match m in Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}"))
        {
            var sel = m.Groups[1].Value;
            // No catch-all placement that drops several stage children into one grid cell.
            if (sel.Contains(".interview-stage > :not(", StringComparison.Ordinal))
                m.Groups[2].Value.Should().NotContain("grid-row");
        }

        // The extras area scrolls; its children keep natural height.
        var extrasRule = RuleIn(css, "    .interview-live--typed .interview-stage > .interview-stage-extras {");
        extrasRule.Should().Contain("overflow-y: auto;").And.Contain("flex: 0 1 auto;").And.Contain("min-height: 0;");
        RuleIn(css, "    .interview-live--typed .interview-stage-extras > * {").Should()
            .Contain("flex: 0 0 auto;").And.Contain("min-height: min-content;");

        // The dock yields (flex-basis 0) but keeps a fixed floor, so the composer and some transcript stay.
        var dockRule = RuleIn(css, "    .interview-live--typed .interview-stage > .interview-dock {");
        dockRule.Should().Contain("flex: 1 1 0;").And.Contain("min-height: max(9.5rem, 30dvh);");

        // Landscape grid: extras (left) and dock (right) are side by side in row 3; head row 1, prefs row 2.
        RuleIn(css, "    .interview-live--typed .interview-stage > .interview-stage-extras {\n        grid-column: 1;").Should().Contain("grid-row: 3;");
        RuleIn(css, "    .interview-live--typed .interview-stage > .interview-dock {\n        grid-column: 2;").Should().Contain("grid-row: 3;");
        RuleIn(css, "    .interview-live--typed .interview-stage > .interview-live-prefs {\n        grid-column: 1 / -1;").Should().Contain("grid-row: 2;");

        // Outside typed phones the wrapper is layout-transparent.
        RuleIn(css, ".interview-stage-extras {").Should().Contain("display: contents;");
    }
}

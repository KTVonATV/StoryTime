using FluentAssertions;
using Xunit;

namespace StoryTime.Web.Tests;

/// <summary>
/// Follow-up to #157 (Reviewer note 13023, non-blocking items 1 and 2): two more paths that could
/// hand a typed session back to voice when a mic is live.
/// 1. The gate's mode prompt: ApplyGateReplyAsync -> StartInterviewCore decided typed-or-voice from
///    preferredMode only, not typedSticky.
/// 2. "Another picture": SkipPhotoCoreAsync checked typedSticky only, not StayTyped, so the chooser's
///    Type (preferredMode == "type") before the first typed reply went to voice.
/// Source checks of Interview.razor. Driving these two paths end to end in bUnit is not reliable:
/// the voice loop is fire-and-forget and, with the loose JS runtime, ends at once and resets
/// voiceLoopActive / showTypeReply in its finally block, so both outcomes look the same afterwards.
/// </summary>
public class TypedStickyPathsTests
{
    static string Razor() => File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));

    static string Method(string signature, string nextSignature)
    {
        var razor = Razor();
        var start = razor.IndexOf(signature, StringComparison.Ordinal);
        start.Should().BeGreaterThan(0, signature);
        var end = razor.IndexOf(nextSignature, start + signature.Length, StringComparison.Ordinal);
        end.Should().BeGreaterThan(start, nextSignature);
        return razor[start..end];
    }

    [Fact]
    public void StartInterviewCore_decides_typed_or_voice_from_StayTyped_not_only_preferredMode()
    {
        var core = Method("async Task StartInterviewCore(AriaStoryMode mode)", "async Task ");
        core.Should().Contain("if (typedSticky)\n                hasMic = false;");
        core.Should().Contain("var hasMic = !forceTyped && (micSessionLive || await AcquireMicrophoneAsync());");
        core.Should().Contain("if (forceTyped || typedSticky)\n                showTypeReply = true;");
        Razor().Should().Contain("bool StayTyped => typedSticky || string.Equals(preferredMode, \"type\", StringComparison.OrdinalIgnoreCase);");
    }

    [Fact]
    public void StartInterviewCore_keeps_photo_led_tied_to_preferredMode()
    {
        var core = Method("async Task StartInterviewCore(AriaStoryMode mode)", "async Task ");
        core.Should().Contain("var photoLed = !forceTyped && (mode is AriaStoryMode.Photo");
    }

    [Fact]
    public void The_gates_mode_prompt_starts_the_interview_through_StartInterviewCore()
    {
        var gate = Method("async Task ApplyGateReplyAsync(string heard)", "async Task CarryGateNarrativeIntoInterviewAsync");
        gate.Should().Contain("await StartInterviewCore(mode);");
    }

    [Fact]
    public void Another_picture_uses_StayTyped()
    {
        var skip = Method("async Task SkipPhotoCoreAsync(bool speakNext)", "\n    async Task ");
        skip.Should().Contain("showTypeReply = StayTyped || !micSessionLive;");
        skip.Should().NotContain("showTypeReply = typedSticky || !micSessionLive;");
    }

    [Fact]
    public void The_stale_mic_prompt_is_still_cleared_after_an_accepted_typed_reply()
    {
        var send = Method("async Task SendTyped()", "async Task Complete()");
        send.Should().Contain("ClearMicErrorForFinishCard();");
    }
}

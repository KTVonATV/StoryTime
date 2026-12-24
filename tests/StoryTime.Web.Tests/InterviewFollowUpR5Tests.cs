using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace StoryTime.Web.Tests;

/// <summary>
/// Follow-up to #27 (QA note 12900): CSS/JS source checks for the four phone fixes. Layout itself is
/// measured live on the test site (see the MR description).
/// </summary>
public class InterviewFollowUpR5Tests
{
    static string Css() => File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));
    static string Speech() => File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "speech.js"));

    static string RuleIn(string css, string selectorHead)
    {
        var idx = css.IndexOf(selectorHead, StringComparison.Ordinal);
        idx.Should().BeGreaterThanOrEqualTo(0, $"expected rule {selectorHead.Trim()}");
        return css[idx..(css.IndexOf('}', idx) + 1)];
    }

    [Fact]
    public void Finish_card_collapses_the_photo_and_photo_suggestions_on_typed_phones()
    {
        var css = Css();
        var phone = css[css.IndexOf("#27 r5 (QA 12900): the finish card sat", StringComparison.Ordinal)..];
        var rule = RuleIn(phone, ".interview-live--typed .interview-stage-extras:has(> .story-saved-card) > .interview-photo,");
        rule.Should().Contain(".interview-stage-extras:has(> .story-saved-card) > .photo-inference-panel")
            .And.Contain("display: none");
        // The rule sits in the phone query: desktop keeps showing the photo next to the card.
        var before = css[..css.IndexOf("#27 r5 (QA 12900): the finish card sat", StringComparison.Ordinal)];
        before.LastIndexOf("@media (max-width: 900px) {", StringComparison.Ordinal)
            .Should().BeGreaterThan(before.LastIndexOf("\n}\n", StringComparison.Ordinal) - 1,
                "the rule must still be inside the phone media block");
    }

    [Fact]
    public void Typed_composer_reply_box_flexes_to_fill_and_the_buttons_stack()
    {
        var css = Css();
        RuleIn(css, "    .interview-live--typed form.interview-type-composer > label {")
            .Should().Contain("flex: 1 1 60%").And.Contain("min-width: 0");
        RuleIn(css, "    .interview-live--typed form.interview-type-composer > label textarea {")
            .Should().Contain("width: 100%").And.Contain("min-width: 0");
        var actions = RuleIn(css, "    .interview-live--typed form.interview-type-composer > .actions {");
        actions.Should().Contain("flex-direction: column").And.Contain("max-width: 33%").And.Contain("flex: 0 1 auto");
        RuleIn(css, "    .interview-live--typed form.interview-type-composer > .actions .btn {")
            .Should().Contain("min-width: 0").And.Contain("white-space: normal");
    }

    [Fact]
    public void Chat_keeps_following_the_bottom_when_the_chat_box_itself_resizes()
    {
        var js = Speech();
        // The chat element is observed, not just its bubbles: the mic error showing/clearing or the
        // keyboard resizes the box and the newest reply must stay in view.
        js.Should().Contain("chatResizes.observe(chat);");
        // A scroll that arrives together with a height change is layout, not the user scrolling up.
        var scroll = js[js.IndexOf("function trackChat(chat)", StringComparison.Ordinal)..];
        scroll = scroll[..scroll.IndexOf("function stickChatToBottom", StringComparison.Ordinal)];
        scroll.Should().Contain("chat.clientHeight !== chatHeightSeen").And.Contain("return;");
        js[js.IndexOf("function stickChatToBottom", StringComparison.Ordinal)..]
            .Should().Contain("chatHeightSeen = chat.clientHeight;");
    }

    [Fact]
    public void Short_portrait_viewports_with_a_keyboard_compact_the_stage_so_send_clears_the_nav()
    {
        var css = Css();
        var idx = css.IndexOf("@media (max-width: 900px) and (min-height: 501px) and (max-height: 640px) {", StringComparison.Ordinal);
        idx.Should().BeGreaterThan(0);
        var block = css[idx..];
        RuleIn(block, "    .interview-live--typed .interview-stage > .interview-dock {")
            .Should().Contain("min-height: 8rem");
        RuleIn(block, "    .interview-live--typed .interview-stage-head h2 {").Should().Contain("display: none");
        RuleIn(block, "    .stage:has(.interview-live--typed) {").Should().Contain("padding-bottom: 0");
        RuleIn(block, "    .interview-live--typed .interview-type-composer textarea {").Should().Contain("height: 2.5rem");
    }

    [Fact]
    public void Landscape_finish_card_comes_first_and_no_rule_hides_errors_while_it_shows()
    {
        var css = Css();
        var idx = css.IndexOf("#27 r5 follow-up: in landscape with elder text", StringComparison.Ordinal);
        idx.Should().BeGreaterThan(0);
        var block = css[idx..];
        block.Should().Contain("@media (max-width: 900px) and (max-height: 500px)");
        RuleIn(block, "    .interview-live--typed .interview-stage-extras > .story-saved-card {").Should().Contain("order: -3");
        // Reviewer note 12922: no CSS may hide p.error (a save failure uses it); the mic error is
        // cleared in the markup instead.
        css.Should().NotContain(".interview-stage-extras:has(> .story-saved-card) > .error");
    }

    [Fact]
    public void Finish_card_clears_only_the_mic_error_in_the_markup()
    {
        var razor = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));
        razor.Should().Contain("void ClearMicErrorForFinishCard()");
        // QA note 12940: the kind of status is recorded where it is assigned, not matched by text.
        razor.Should().Contain("if (startErrorIsMic) startError = null;");
        razor.Should().Contain("SetMicError(FriendlySpeechError(ex.Message));");
        razor.Should().NotContain("static bool IsMicError(string? message)");
        // Called where the card appears, before showDiscardCard = true.
        var calls = Regex.Matches(razor, @"ClearMicErrorForFinishCard\(\);\s*showDiscardCard = true;").Count;
        calls.Should().Be(2);
    }

    [Fact]
    public void Chat_scroll_handler_records_the_new_height_before_returning()
    {
        var js = Speech();
        var scroll = js[js.IndexOf("function trackChat(chat)", StringComparison.Ordinal)..];
        scroll = scroll[..scroll.IndexOf("function stickChatToBottom", StringComparison.Ordinal)];
        var branch = scroll[scroll.IndexOf("if (chat.clientHeight !== chatHeightSeen)", StringComparison.Ordinal)..];
        branch = branch[..branch.IndexOf("return;", StringComparison.Ordinal)];
        branch.Should().Contain("chatHeightSeen = chat.clientHeight;");
    }

    [Fact]
    public void Landscape_composer_buttons_stay_in_one_row()
    {
        var css = Css();
        var idx = css.IndexOf("Reviewer note 12922 on !103: the stacked Send", StringComparison.Ordinal);
        idx.Should().BeGreaterThan(0);
        var block = css[idx..];
        block.Should().Contain("@media (max-width: 900px) and (max-height: 500px)");
        RuleIn(block, "    .interview-live--typed form.interview-type-composer > .actions {")
            .Should().Contain("flex-direction: row").And.Contain("max-width: none")
            .And.Contain("flex-wrap: nowrap").And.Contain("flex: 0 0 auto");
        // Portrait keeps the stacked column.
        RuleIn(css, "    .interview-live--typed form.interview-type-composer > .actions {")
            .Should().Contain("flex-direction: column");
    }

    [Fact]
    public void Save_error_is_shown_inside_the_finish_card_above_its_buttons()
    {
        var razor = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));
        var card = razor[razor.IndexOf("<h3>Nothing to keep yet</h3>", StringComparison.Ordinal)..];
        card = card[..card.IndexOf("</div>\n", StringComparison.Ordinal)];
        var err = card.IndexOf("story-saved-card__error", StringComparison.Ordinal);
        var actions = card.IndexOf("<div class=\"actions finish-card-actions\"", StringComparison.Ordinal);
        err.Should().BeGreaterThan(0);
        actions.Should().BeGreaterThan(err, "the save error sits above Discard / Save what we have");
        // The extras-area error is not rendered twice while the card shows.
        razor.Should().Contain("!inMicCheck && !showDiscardCard)");
    }

    [Fact]
    public void Save_errors_reset_the_mic_status_flag_and_the_mic_acquire_failure_sets_it()
    {
        var razor = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));
        // Every plain assignment to startError that is not the mic one marks it as not-mic,
        // so a save error that appears later on the finish card is kept.
        var assigns = Regex.Matches(razor, @"^\s*startError = (?!message;)[^\r\n]*;\r?\n\s*startErrorIsMic = false;", RegexOptions.Multiline).Count;
        var all = Regex.Matches(razor, @"^\s*startError = (?!message;)[^\r\n]*;", RegexOptions.Multiline).Count;
        assigns.Should().Be(all).And.BeGreaterThan(5);
        // One-line blocks such as `if (file is null) { startError = "No photo selected."; startErrorIsMic = false; return; }`
        var inline = Regex.Matches(razor, @"\{ startError = [^\r\n]*;").Cast<Match>().ToList();
        inline.Should().HaveCountGreaterThan(3);
        inline.Where(m => !m.Value.Contains("startErrorIsMic = false;")).Should().BeEmpty();
        var ternary = razor.IndexOf("Your session ended. Sign in to keep talking.", StringComparison.Ordinal);
        razor[ternary..(ternary + 120)].Should().Contain("startErrorIsMic = false;");
        razor.Should().Contain("SetMicError(FriendlySpeechError(ex.Message));");
    }

    [Fact]
    public void Hide_keyboard_button_has_a_short_label_and_keeps_its_accessible_name()
    {
        var razor = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));
        razor.Should().Contain("aria-label=\"Hide keyboard\" title=\"Hide keyboard\" @onclick=\"HideKeyboardAsync\">Hide</button>");
        var css = Css();
        RuleIn(css, "    .interview-live--typed form.interview-type-composer .interview-hide-keyboard {").Should().Contain("white-space: nowrap");
        RuleIn(css, "    .interview-live--typed form.interview-type-composer > .actions {").Should().NotBeNull();
    }

    [Fact]
    public void Narrow_portrait_header_buttons_get_smaller_text_so_continue_talking_is_not_clipped()
    {
        var css = Css();
        var idx = css.IndexOf("@media (max-width: 380px) and (min-height: 501px) {", StringComparison.Ordinal);
        idx.Should().BeGreaterThan(0);
        RuleIn(css[idx..], "    .interview-live--typed .interview-stage-head .actions .btn {").Should().Contain("font-size: 0.8rem");
    }


    [Fact]
    public void Stacked_portrait_hide_button_is_a_44px_touch_target_and_a_lone_send_does_not_stretch()
    {
        var css = Css();
        var idx = css.IndexOf("/* Reviewer note 12951 on !104", StringComparison.Ordinal);
        idx.Should().BeGreaterThan(0);
        var block = css[idx..];
        block.Should().Contain("@media (max-width: 900px) and (min-height: 501px) {");
        RuleIn(block, "    .interview-live--typed form.interview-type-composer .interview-hide-keyboard {").Should().Contain("min-height: 44px");
        RuleIn(block, "    .interview-live--typed form.interview-type-composer > .actions:not(:has(> .interview-hide-keyboard)) > .btn {").Should().Contain("flex: 0 1 auto");
    }
}

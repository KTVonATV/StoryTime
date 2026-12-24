using FluentAssertions;
using Xunit;

namespace StoryTime.Web.Tests;

/// <summary>
/// Follow-up to #27 (QA note 12959): CSS source checks for the landscape touch targets and the
/// landscape finish card. Layout itself is measured live on the test site (see the MR description).
/// </summary>
public class InterviewFollowUpR7Tests
{
    static string Css() => File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));

    static string RuleIn(string css, string selectorHead)
    {
        var idx = css.IndexOf(selectorHead, StringComparison.Ordinal);
        idx.Should().BeGreaterThanOrEqualTo(0, $"expected rule {selectorHead.Trim()}");
        return css[idx..(css.IndexOf('}', idx) + 1)];
    }

    static string LandscapeBlock()
    {
        var css = Css();
        var idx = css.IndexOf("/* QA note 12959 on #27 (landscape touch targets).", StringComparison.Ordinal);
        idx.Should().BeGreaterThan(0);
        var block = css[idx..];
        // The gate / title / composer follow-up (GateTypedLandscapeTests) is appended after these rules.
        var follow = block.IndexOf("/* For #157 follow-up", StringComparison.Ordinal);
        if (follow > 0) block = block[..follow];
        block.Should().Contain("@media (max-width: 900px) and (max-height: 500px) {");
        return block;
    }

    [Fact]
    public void Landscape_hide_button_is_a_44px_touch_target_and_stays_in_the_row()
    {
        var block = LandscapeBlock();
        RuleIn(block, "    .interview-live--typed form.interview-type-composer .interview-hide-keyboard {")
            .Should().Contain("min-height: 44px");
        // The landscape row itself is not changed by this block (no direction/wrap override).
        block.Should().NotContain("flex-direction");
        block.Should().NotContain("flex-wrap");
    }

    [Fact]
    public void Landscape_session_head_buttons_are_at_least_44px_tall()
    {
        var block = LandscapeBlock();
        RuleIn(block, "    .interview-live--typed .interview-stage-head .actions .btn {")
            .Should().Contain("min-height: 44px");
    }

    [Fact]
    public void Landscape_finish_card_has_no_top_margin_so_its_bottom_border_is_not_cut_off()
    {
        var block = LandscapeBlock();
        RuleIn(block, "    .interview-live--typed .interview-stage-extras > .story-saved-card {")
            .Should().Contain("margin-top: 0");
    }

    [Fact]
    public void Portrait_touch_target_rules_from_the_previous_round_are_still_portrait_only()
    {
        var css = Css();
        var idx = css.IndexOf("/* Reviewer note 12951 on !104", StringComparison.Ordinal);
        idx.Should().BeGreaterThan(0);
        css[idx..].Should().Contain("@media (max-width: 900px) and (min-height: 501px) {");
    }
}

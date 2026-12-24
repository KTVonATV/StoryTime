using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace StoryTime.Web.Tests;

/// <summary>
/// Follow-up to #169 (QA note 13364 on main 17f31570): in portrait with elder mode ON the "Nothing to keep yet" card was
/// about 275px tall and cut off the top of the previous Aria bubble (49% visible at 390x844, 75% for the YOU bubble at
/// 360x740). The card is compacted only there. Source checks only: the bubble visibility itself is measured in offline
/// replicas (real app.css, real finish-card.js, the real sticky header and bottom nav), not here.
/// </summary>
public class FinishCardPortraitElderTests
{
    static string Css() => File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));
    static string Razor() => File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));

    const string Media = "@media (max-width: 600px) and (min-height: 501px) {";
    const string Card = "html.elder-mode .interview-live--typed .interview-stage-extras > .story-saved-card";

    /// <summary>The portrait elder-ON block: from its leading comment's media query to the next top-level closing brace.</summary>
    static string Block()
    {
        var css = Css();
        var note = css.IndexOf("Follow-up to #169 (QA note 13364", StringComparison.Ordinal);
        note.Should().BeGreaterThan(0, "the portrait elder-ON finish-card block exists");
        var start = css.IndexOf(Media, note, StringComparison.Ordinal);
        start.Should().BeGreaterThan(note);
        var end = css.IndexOf("\n}\n", start, StringComparison.Ordinal);
        end.Should().BeGreaterThan(start);
        return css[start..(end + 3)];
    }

    static string Rule(string block, string selector)
    {
        var i = block.IndexOf(selector + " {", StringComparison.Ordinal);
        i.Should().BeGreaterThan(-1, $"rule for {selector}");
        var j = block.IndexOf('}', i);
        return block[i..(j + 1)];
    }

    [Fact]
    public void Compacting_is_scoped_to_portrait_phones_with_elder_mode_on_so_elder_off_landscape_and_desktop_keep_their_rules()
    {
        var block = Block();
        block.Should().StartWith(Media, "portrait phones only: landscape is max-height 500px, tablets and desktop are wider than 600px");
        var selectors = Regex.Matches(block, @"^    ([^\s/@}][^{]*)\{", RegexOptions.Multiline)
            .SelectMany(m => m.Groups[1].Value.Split(','))
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToList();
        selectors.Should().NotBeEmpty();
        selectors.Should().OnlyContain(s => s.StartsWith("html.elder-mode .interview-live--typed .interview-stage-extras > .story-saved-card"),
            "every rule needs elder mode and the typed finish card, so elder OFF and the voice card are untouched");
    }

    [Fact]
    public void Card_is_compacted_with_44px_buttons_and_the_actions_margin_overrides_the_inline_style()
    {
        var block = Block();
        Rule(block, Card).Should().Contain("padding: 0.4rem 0.8rem 0.45rem;");
        var actions = Rule(block, Card + " > .finish-card-actions");
        actions.Should().Contain("margin-top: 0.3rem !important;", "the markup carries an inline margin-top:1rem");
        Razor().Should().Contain("class=\"actions finish-card-actions\" style=\"margin-top:1rem\"", "why the override needs !important");
        var btn = Rule(block, Card + " > .finish-card-actions .btn");
        btn.Should().Contain("min-height: 44px;");
        btn.Should().NotContain("min-height: 55px");
    }

    [Fact]
    public void Explanatory_line_is_visually_hidden_not_removed_so_the_live_region_and_screen_readers_still_have_it()
    {
        var block = Block();
        var lede = Rule(block, Card + " > .finish-card-lede");
        lede.Should().Contain("position: absolute;").And.Contain("clip: rect(0 0 0 0);").And.Contain("clip-path: inset(50%);")
            .And.Contain("width: 1px;").And.Contain("height: 1px;").And.Contain("overflow: hidden;");
        lede.Should().NotContain("display: none", "display: none would drop it from the accessibility tree");
        lede.Should().NotContain("visibility: hidden");
        Razor().Should().Contain("<p class=\"finish-card-lede\">We didn’t catch a story this time. Discard this session, or save what we have.</p>");
    }

    [Fact]
    public void Offline_note_and_back_online_cue_stay_readable_and_visible_at_a_compact_size()
    {
        var block = Block();
        var note = Rule(block, Card + " > .story-saved-card__error,\n    " + Card + " > .story-saved-card__online");
        note.Should().Contain("font-size: 0.95rem;");
        note.Should().NotContain("display: none").And.NotContain("clip");
    }

    [Fact]
    public void Block_sits_next_to_the_finish_card_rules_after_the_offline_cue_rules_and_not_at_the_end_of_app_css()
    {
        var css = Css();
        var cue = css.IndexOf("body.storytime-back-online .finish-card-lede { display: none; }", StringComparison.Ordinal);
        var save = css.IndexOf(".finish-card-save[aria-disabled=\"true\"] {", StringComparison.Ordinal);
        var block = css.IndexOf("Follow-up to #169 (QA note 13364", StringComparison.Ordinal);
        cue.Should().BeGreaterThan(0);
        save.Should().BeGreaterThan(cue);
        block.Should().BeGreaterThan(save, "after the #169 offline rules, so the cascade is the same as before");
        css.Length.Should().BeGreaterThan(block + 3000, "not appended at the very end of the file");
    }

    [Fact]
    public void Finish_card_script_still_pins_the_chat_and_is_unchanged_by_the_portrait_compaction()
    {
        var js = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "finish-card.js"));
        js.Should().Contain("function keepChatPinned(change)");
        js.Should().Contain("save.disabled = true");
        js.Should().Contain("BACK_ONLINE_MS = 4000");
    }
}

using FluentAssertions;

namespace StoryTime.Web.Tests;

/// <summary>
/// For #122: many touch targets were under 44px (footer, brand, breadcrumbs, .linkish buttons, chips, tabs,
/// the /memories "Shared with" revoke x, form fields), and landscape phones shrank nav items to 40px.
/// </summary>
public class TouchTargetTests
{
    private const string Marker = "/* For #122: many touch targets";

    [Fact]
    public void Css_defines_a_shared_44px_target_minimum()
    {
        Css().Should().Contain("--target-min: 44px;");
    }

    [Theory]
    [InlineData(".site-footer a")]
    [InlineData(".brand")]
    [InlineData(".rail-archive a")]
    [InlineData(".rail-foot button")]
    [InlineData(".page-trail a")]
    [InlineData(".page-flow a")]
    [InlineData(".linkish")]
    [InlineData(".search-chip")]
    [InlineData(".feed-tabs button")]
    [InlineData(".settings-toc a")]
    [InlineData(".rail-nav a")]
    [InlineData("summary")]
    public void Standalone_controls_get_the_44px_minimum(string selector)
    {
        var rule = RuleContaining(Block(Css(), Marker), selector, "min-height: var(--target-min);");
        rule.Should().Contain("min-width: var(--target-min);");
    }

    [Fact]
    public void Memories_shared_with_revoke_button_is_a_44px_target()
    {
        var block = Block(Css(), Marker);
        var rule = RuleContaining(block, ".audience-chip > button.linkish", "min-width: var(--target-min);");
        rule.Should().Contain("min-height: var(--target-min);");
        RuleContaining(block, ".audience-chip", "min-height: var(--target-min);");
    }

    [Fact]
    public void Memories_shared_with_revoke_button_stays_inside_its_chip_without_overlap()
    {
        // Review note 15890 on !154: negative margins pulled the 44px revoke x outside its 44px chip, so stacked
        // rows of "Shared with" chips overlapped and a tap could revoke the neighbouring family's share.
        var block = Block(Css(), Marker);
        var rule = RuleContaining(block, ".audience-chip > button.linkish", "min-width: var(--target-min);");
        rule.Should().Contain("min-height: var(--target-min);");
        rule.Should().NotMatchRegex(@"margin[a-z-]*:\s*[^;]*-", "the revoke button must not use negative margins to overhang its chip");
        rule.Should().NotMatchRegex(@"(top|right|bottom|left|inset)\s*:\s*-", "the revoke button must not be offset outside its chip");
        rule.Should().NotContain("position: absolute");

        var chip = RuleContaining(block, ".audience-chip", "min-height: var(--target-min);");
        chip.Should().NotMatchRegex(@"margin[a-z-]*:\s*[^;]*-");
        chip.Should().NotContain("overflow: hidden", "clipping would hide part of the 44px target instead of containing it");

        // The chip list is a wrapping flex row with a gap, so stacked and side-by-side chips never touch.
        var list = RuleContaining(block, "div:has(> .audience-chip)", "display: flex;");
        list.Should().Contain("flex-wrap: wrap;");
        list.Should().MatchRegex(@"gap:\s*0\.[1-9]");
    }

    [Fact]
    public void Form_fields_are_16px_and_44px_tall()
    {
        var block = Block(Css(), Marker);
        var rule = RuleContaining(block, "textarea", "font-size: max(16px, 1em);");
        rule.Should().Contain("min-height: var(--target-min);");
        block.Should().Contain("input:not([type=\"checkbox\"]):not([type=\"radio\"]):not([type=\"file\"])");
        block.Should().Contain("\nselect,\n");
    }

    [Fact]
    public void Checkboxes_are_larger_and_their_label_row_is_44px()
    {
        // Covers the small-checkbox complaint in #67.
        var block = Block(Css(), Marker);
        var box = RuleContaining(block, "input[type=\"checkbox\"],", "width: 1.5rem;");
        box.Should().Contain("height: 1.5rem;");
        RuleContaining(block, "label:has(> input[type=\"checkbox\"]),", "min-height: var(--target-min);");
    }

    [Fact]
    public void Landscape_nav_items_stay_44px_instead_of_40px()
    {
        var css = Css();
        css.Should().NotContain("min-height: 40px;");
        var media = css.IndexOf("@media (max-width: 900px) and (max-height: 500px) {\n    .shell:not(.landing)", StringComparison.Ordinal);
        media.Should().BeGreaterThan(-1);
        var end = css.IndexOf("\n}\n", media, StringComparison.Ordinal);
        var landscape = css[media..end];
        landscape.Should().Contain(".rail-nav a");
        landscape.Should().Contain(".mobile-bottom-nav button");
        System.Text.RegularExpressions.Regex.Matches(landscape, @"min-height: var\(--target-min\);").Count.Should().Be(3);
    }

    [Fact]
    public void Touch_target_rules_sit_above_the_final_171_blocks()
    {
        var css = Css();
        var marker = css.IndexOf(Marker, StringComparison.Ordinal);
        marker.Should().BeGreaterThan(-1);
        marker.Should().BeLessThan(css.LastIndexOf("/* For #171 follow-up", StringComparison.Ordinal));
        var lastMedia = css.LastIndexOf("@media", StringComparison.Ordinal);
        css[lastMedia..].Should().StartWith("@media (max-width: 359px)");
    }

    private static string Css() =>
        File.ReadAllText(Path.Combine(WebContentRoot.Find(), "wwwroot", "app.css"));

    /// <summary>The #122 section, from its comment up to the #171 follow-up comment.</summary>
    private static string Block(string css, string marker)
    {
        var start = css.IndexOf(marker, StringComparison.Ordinal);
        start.Should().BeGreaterThan(-1, "the #122 touch target section should exist");
        var end = css.IndexOf("/* For #171 follow-up", start, StringComparison.Ordinal);
        end.Should().BeGreaterThan(start);
        return css[start..end];
    }

    /// <summary>Returns the declaration body of a rule in the section whose selector list contains the selector and whose body has the declaration.</summary>
    private static string RuleContaining(string block, string selector, string declaration)
    {
        var rules = block.Split('}');
        foreach (var rule in rules)
        {
            var open = rule.IndexOf('{');
            if (open < 0) continue;
            var selectors = rule[..open].Replace("{", "").Split('\n').Select(l => l.Trim().TrimEnd(',')).ToList();
            var hit = selectors.Any(s => s == selector || s == selector.TrimEnd(',') || s.StartsWith(selector, StringComparison.Ordinal) && selector.EndsWith('{'));
            if (hit && rule[(open + 1)..].Contains(declaration, StringComparison.Ordinal))
                return rule[(open + 1)..];
        }
        throw new Xunit.Sdk.XunitException($"No rule with selector '{selector}' containing '{declaration}' in the #122 section.");
    }
}

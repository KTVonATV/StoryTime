using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace StoryTime.Web.Tests;

/// <summary>
/// Follow-up to #157 round 2 (QA note 13123): landscape typed phones (max-height 500px), mostly elder ON.
/// The title must not break mid-word and keeps a title column, "Read aloud" must not sit under the transcript
/// when the photo / mic error column shows, and elder ON gets a compact header, composer and bubbles so the
/// last YOU bubble fits. CSS source checks; layout was measured on an offline replica (see the MR).
/// </summary>
public class ElderLandscapeRound2Tests
{
    static string Css() => Regex.Replace(File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css")), @"/\*.*?\*/", "", RegexOptions.Singleline);

    static string Rule(string css, string selector, int from = 0)
    {
        var at = css.IndexOf(selector + " {", from, StringComparison.Ordinal);
        at.Should().BeGreaterThan(0, $"rule {selector} exists");
        var body = css[at..];
        return body[..(body.IndexOf('}', StringComparison.Ordinal) + 1)];
    }

    /// <summary>Only the round-2 block: from its own landscape media query to the end of its own
    /// max-height 340px block, so CSS appended later by other MRs is not part of the slice.</summary>
    static string Round2(string css)
    {
        var at = css.IndexOf(".interview-live--typed .interview-stage > .interview-stage-head > div:first-child {", StringComparison.Ordinal);
        at.Should().BeGreaterThan(0);
        var media = css.LastIndexOf("@media (max-width: 900px) and (max-height: 500px) {", at, StringComparison.Ordinal);
        media.Should().BeGreaterThan(0);

        var shortAt = css.IndexOf("html.elder-mode .interview-live--typed .interview-stage > .interview-stage-head > .actions .btn {", at, StringComparison.Ordinal);
        shortAt.Should().BeGreaterThan(at);
        var shortMedia = css.LastIndexOf("@media (max-width: 900px) and (max-height: 340px) {", shortAt, StringComparison.Ordinal);
        shortMedia.Should().BeGreaterThan(at);
        // Close the 340px media block: its opening brace, then matching close at column 0.
        var end = css.IndexOf("\n}", shortMedia, StringComparison.Ordinal);
        end.Should().BeGreaterThan(shortAt);
        return css[media..(end + 2)];
    }

    [Fact]
    public void Title_wraps_only_between_words_and_keeps_a_title_column()
    {
        var block = Round2(Css());
        Rule(block, ".interview-live--typed .interview-stage > .interview-stage-head > div:first-child")
            .Should().Contain("min-width: 7.5rem;").And.Contain("flex: 1 0 7.5rem;");
        var h2 = Rule(block, ".interview-live--typed .interview-stage-head h2");
        h2.Should().Contain("overflow-wrap: normal;").And.Contain("word-break: normal;").And.NotContain("anywhere");
        var btn = Rule(block, ".interview-live--typed .interview-stage > .interview-stage-head > .actions .btn");
        btn.Should().Contain("min-height: 44px;").And.Contain("white-space: normal;");
        Rule(block, ".interview-live--typed .interview-stage > .interview-stage-head > .actions").Should().Contain("flex-wrap: nowrap;");
    }

    [Fact]
    public void Prefs_row_stays_in_the_extras_column_when_photo_or_error_shows()
    {
        var block = Round2(Css());
        Rule(block, ".interview-live--typed .interview-stage:not(:has(.interview-stage-extras > .story-saved-card)):has(> .interview-stage-extras > :not(.interview-status):not(.interview-captions)) > .interview-live-prefs")
            .Should().Contain("grid-column: 1;").And.Contain("flex-wrap: wrap;");
    }

    [Fact]
    public void Round2_slice_stops_at_the_end_of_its_own_block()
    {
        var block = Round2(Css());
        block.Should().StartWith("@media (max-width: 900px) and (max-height: 500px) {");
        block.TrimEnd().Should().EndWith("padding-right: 0.35rem;\n    }\n}");
        // A later block that redefines a round-2 selector is outside the slice.
        var later = Css() + "\n@media (max-width: 900px) and (max-height: 500px) {\n    .interview-live--typed .interview-stage-head h2 { overflow-wrap: anywhere; }\n}\n";
        Round2(later).Should().Be(block);
    }

    [Fact]
    public void Prefs_row_column_rule_skips_the_finish_card_so_the_card_keeps_the_chips_in_column_2()
    {
        // Reviewer note 13167 on !116: without the exclusion the card (a child of the extras) matched the
        // :has(), and this 6-class rule beat the very short landscape finish-card rule (grid-column: 2), so a
        // long title ran under Elder / Captions / Read aloud at 568-740.
        var css = Css();
        var block = Round2(css);
        const string sel = ".interview-live--typed .interview-stage:not(:has(.interview-stage-extras > .story-saved-card)):has(> .interview-stage-extras > :not(.interview-status):not(.interview-captions)) > .interview-live-prefs";
        Rule(block, sel).Should().Contain("grid-column: 1;");
        block.Should().NotContain(".interview-live--typed .interview-stage:has(> .interview-stage-extras > :not(.interview-status):not(.interview-captions)) > .interview-live-prefs");
        // The existing very short landscape finish-card rule still puts the prefs row in column 2.
        Rule(css, ".interview-live--typed .interview-stage:has(.interview-stage-extras > .story-saved-card) > .interview-live-prefs")
            .Should().Contain("grid-column: 2;");
    }

    [Fact]
    public void Elder_landscape_bubble_size_does_not_go_below_the_elder_root_size()
    {
        // CoS: 20.4px -> 18.9px (the 118% elder root size) is accepted in short landscape, but not lower.
        var css = Css();
        Rule(css, "html.elder-mode").Should().Contain("font-size: 118%;");
        var bubble = Rule(Round2(css), "html.elder-mode .interview-live--typed .chat#interview-chat > .bubble");
        bubble.Should().Contain("font-size: 1em;");
        var m = Regex.Match(bubble, @"font-size:\s*([^;]+);");
        m.Groups[1].Value.Trim().Should().Be("1em");
        (16 * 1.18).Should().BeGreaterThanOrEqualTo(18.88);
    }

    [Fact]
    public void Elder_on_short_landscape_compacts_spacing_send_and_bubbles_but_keeps_44px_targets()
    {
        var block = Round2(Css());
        var elder = block[block.IndexOf("html.elder-mode .stage:has(.interview-live--typed) {", StringComparison.Ordinal)..];
        elder.Should().NotBeNull();
        Rule(elder, "html.elder-mode .interview-live--typed .chat#interview-chat > .bubble").Should().Contain("font-size: 1em;");
        Rule(elder, "html.elder-mode .interview-live--typed .chat#interview-chat").Should().Contain("gap: 0.3rem;");
        var send = Rule(elder, "html.elder-mode .interview-live--typed form.interview-type-composer .btn");
        send.Should().Contain("min-height: 44px;");
        // Scoped to short landscape: the elder bubble step outside it is unchanged.
        var css = Css();
        Rule(css, "html.elder-mode .bubble").Should().Contain("font-size: 1.08em;");
        var media = css.LastIndexOf("@media", css.IndexOf("html.elder-mode .interview-live--typed .chat#interview-chat > .bubble {", StringComparison.Ordinal), StringComparison.Ordinal);
        css.Substring(media, 51).Should().Be("@media (max-width: 900px) and (max-height: 500px) {");
    }
}

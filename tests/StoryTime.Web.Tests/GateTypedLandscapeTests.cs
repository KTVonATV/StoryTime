using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace StoryTime.Web.Tests;

/// <summary>
/// Follow-up to #157 (QA note 13053): landscape typed phones, elder ON. (1) At the gate (typed, after
/// Pause) the "Continue last session / Start a new one" buttons in the dock left the transcript 8-27px
/// tall until the first typed reply; (2) the session title ended in an ellipsis at 667x375; (3) the last
/// YOU bubble was cut at the top of the chat. CSS/markup source checks; layout is measured live (see the MR).
/// </summary>
public class GateTypedLandscapeTests
{
    static string Razor() => File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));

    static string LandscapeBlock()
    {
        var css = Regex.Replace(File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css")), @"/\*.*?\*/", "", RegexOptions.Singleline);
        var at = css.LastIndexOf("\n.interview-dock > .interview-gate-actions {", StringComparison.Ordinal);
        at.Should().BeGreaterThan(0);
        return css[at..];
    }

    [Fact]
    public void Gate_buttons_have_a_class_instead_of_an_inline_margin_and_the_title_has_a_title_attribute()
    {
        var razor = Razor();
        razor.Should().Contain("class=\"actions interview-gate-actions\" role=\"group\" aria-label=\"Continue or start a new session\"");
        razor.Should().NotContain("style=\"margin-top:1rem\" role=\"group\" aria-label=\"Continue or start a new session\"");
        // Still in the dock (desktop, portrait and voice keep their place between transcript and composer).
        var dock = razor.IndexOf("<div class=\"interview-dock\" id=\"interview-dock\">", StringComparison.Ordinal);
        var gate = razor.IndexOf("interview-gate-actions", StringComparison.Ordinal);
        var composer = razor.IndexOf("id=\"interview-type-composer\"", StringComparison.Ordinal);
        gate.Should().BeGreaterThan(dock);
        gate.Should().BeLessThan(composer);
        razor.Should().Contain("<h2 title=\"@LiveTitle\">@LiveTitle</h2>");
    }

    [Fact]
    public void Gate_buttons_keep_their_old_top_margin_everywhere_and_only_landscape_moves_them_to_the_left_column()
    {
        var css = Regex.Replace(File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css")), @"/\*.*?\*/", "", RegexOptions.Singleline);
        css.Should().Contain(".interview-dock > .interview-gate-actions {\n    margin-top: 1rem;\n}");

        var block = LandscapeBlock();
        block = block[block.IndexOf("@media (max-width: 900px) and (max-height: 500px) {", StringComparison.Ordinal)..];
        block.Should().Contain(".interview-live--typed .interview-stage:has(> .interview-dock > .interview-gate-actions) > .interview-dock { display: contents; }");
        block.Should().Contain("grid-column: 1; grid-row: 3 / 5;");
        block.Should().Contain("#interview-chat { grid-column: 2; grid-row: 2 / 4; min-height: 0; }");
        // Reviewer note 13079: the buttons must wrap inside the 0.8fr column instead of running under the composer
        // (nowrap made each elder ON button ~241px wide, wider than the column).
        var btnAt = block.IndexOf(".interview-gate-actions .btn {", StringComparison.Ordinal);
        btnAt.Should().BeGreaterThan(0);
        var btn = block[btnAt..];
        btn = btn[..(btn.IndexOf('}', StringComparison.Ordinal) + 1)];
        btn.Should().Contain("white-space: normal;").And.Contain("min-width: 0;").And.Contain("max-width: 100%;").And.Contain("overflow-wrap: anywhere;");
        btn.Should().NotContain("nowrap");
        btn.Should().Contain("min-height: 44px;");
        // The extras column (mic error / photo) wins row 3; the buttons then take row 4 only.
        block.Should().Contain("> .interview-dock > .interview-gate-actions { grid-row: 4; }");
        css.Should().Contain("@media (max-width: 900px) and (max-height: 340px) {\n    .interview-live--typed .interview-stage > .interview-dock > .interview-gate-actions {\n        gap: 0.05rem;");
    }

    [Fact]
    public void Landscape_title_wraps_to_two_lines_and_the_composer_label_is_visually_hidden_not_inline()
    {
        var block = LandscapeBlock();
        var h2 = block[block.IndexOf(".interview-live--typed .interview-stage-head h2 {", StringComparison.Ordinal)..];
        h2 = h2[..(h2.IndexOf('}', StringComparison.Ordinal) + 1)];
        h2.Should().Contain("-webkit-line-clamp: 2;").And.Contain("white-space: normal;").And.Contain("overflow-wrap: anywhere;");
        h2.Should().NotContain("nowrap");

        // Reviewer note 13070 on !111: an inline label (display:flex row + nowrap) widened every landscape typed
        // composer past its column, pushing Send / Hide out of the stage and squeezing the reply box to 34-90px.
        // The label text is only visually hidden (still the textarea's accessible name); the label itself and the
        // textarea keep the portrait / main layout.
        block.Should().NotContain("form.interview-type-composer > label {");
        block.Should().NotContain("form.interview-type-composer > label textarea");
        var rule = block[block.IndexOf("form.interview-type-composer > label > .interview-type-label {", StringComparison.Ordinal)..];
        rule = rule[..(rule.IndexOf('}', StringComparison.Ordinal) + 1)];
        rule.Should().Contain("position: absolute;").And.Contain("width: 1px;").And.Contain("height: 1px;").And.Contain("clip-path: inset(50%);");
        rule.Should().NotContain("display: none");
    }

    [Fact]
    public void Composer_label_text_stays_inside_the_label_so_the_textarea_keeps_its_accessible_name()
    {
        var razor = Razor();
        razor.Should().Contain("<label><span class=\"interview-type-label\">Type a reply</span> <textarea @bind=\"reply\"");
        razor.Should().NotContain("<label>Type a reply <textarea");
    }
}

using FluentAssertions;
using Xunit;

namespace StoryTime.Web.Tests;

/// <summary>
/// For #158 (finish card polish, and note 12987 item 1). Source checks only; layout and the offline
/// feedback are not exercised here.
/// </summary>
public class FinishCardNitsTests
{
    static string Razor() => File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));
    static string Css() => File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));
    static string Js() => File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "finish-card.js"));

    [Fact]
    public void Finish_card_has_an_id_and_a_hidden_offline_note_above_the_buttons()
    {
        var razor = Razor();
        razor.Should().Contain("<div class=\"story-saved-card\" id=\"finish-card\" role=\"status\">");
        razor.Should().Contain("<p class=\"error story-saved-card__error finish-card-offline\">You're offline — your story is not saved yet.</p>");
        razor.Should().Contain("<div class=\"actions finish-card-actions\"");
        razor.Should().Contain("class=\"btn finish-card-save\"");
        var note = razor.IndexOf("story-saved-card__error finish-card-offline\"", StringComparison.Ordinal);
        var actions = razor.IndexOf("<div class=\"actions finish-card-actions\"", StringComparison.Ordinal);
        note.Should().BeLessThan(actions, "the offline note sits right above Discard / Save");
        File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "App.razor"))
            .Should().Contain("finish-card.js");
    }

    [Fact]
    public void Offline_note_follows_browser_offline_and_the_reconnect_dialog_and_appears_on_a_save_tap()
    {
        var js = Js();
        js.Should().Contain("window.addEventListener(\"offline\", refresh)");
        js.Should().Contain("window.addEventListener(\"online\", refresh)");
        js.Should().Contain("components-reconnect-modal");
        js.Should().Contain("closest(\".finish-card-save\")");
        js.Should().Contain("window.storytimeScrollFinishCardIntoView");
    }

    [Fact]
    public void Finish_card_is_scrolled_into_view_once_when_it_appears()
    {
        var razor = Razor();
        razor.Should().Contain("if (showDiscardCard && !finishCardScrolled)");
        razor.Should().Contain("Js.InvokeVoidAsync(\"storytimeScrollFinishCardIntoView\")");
    }

    [Fact]
    public void Portrait_finish_card_buttons_stack_at_full_width_and_header_buttons_are_44px()
    {
        var css = Css();
        var stacked = css.IndexOf(".interview-stage-extras > .story-saved-card > .finish-card-actions {", StringComparison.Ordinal);
        stacked.Should().BeGreaterThan(0);
        var media = css.LastIndexOf("@media (max-width: 900px) and (min-height: 501px) {", stacked, StringComparison.Ordinal);
        media.Should().BeGreaterThan(0, "portrait only");
        var block = css[stacked..];
        block = block[..(block.IndexOf('}', StringComparison.Ordinal) + 1)];
        block.Should().Contain("flex-direction: column;").And.Contain("align-items: stretch;");
        css.Should().Contain(".interview-stage-extras > .story-saved-card > .finish-card-actions .btn {\n        width: 100%;");

        var head = css.IndexOf("/* For #158 (note 12987 item 1)", StringComparison.Ordinal);
        head.Should().BeGreaterThan(0);
        css[head..].Should().Contain("min-height: 44px;");
    }
}

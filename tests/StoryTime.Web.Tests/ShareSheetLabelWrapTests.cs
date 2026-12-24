using FluentAssertions;

namespace StoryTime.Web.Tests;

public class ShareSheetLabelWrapTests
{
    [Fact]
    public void Share_sheet_family_name_and_hint_share_one_wrapping_span()
    {
        var razor = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Memories.razor"));
        // All three share sheets (detail + two list layouts) wrap the name and hint together.
        var wrapped = razor.Split("<span class=\"share-sheet__family\">").Length - 1;
        wrapped.Should().Be(3);
    }

    [Fact]
    public void Share_sheet_label_does_not_break_inside_a_word_on_phones()
    {
        var css = File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));
        var idx = css.IndexOf(".share-sheet .check-list label {", StringComparison.Ordinal);
        idx.Should().BeGreaterThan(0);
        var rule = css[idx..css.IndexOf('}', idx)];
        rule.Should().NotContain("overflow-wrap: anywhere");
        rule.Should().Contain("overflow-wrap: break-word");
        rule.Should().Contain("word-break: normal");
        css.Should().Contain(".share-sheet .check-list label > .share-sheet__family");
    }
}

using FluentAssertions;

namespace StoryTime.Web.Tests;

/// <summary>#153: "Lee Family" must stay on one line beside its checkbox in the share panel.</summary>
public class ShareFamilyNameLineTests
{
    static string Css => File.ReadAllText(Path.Combine(WebContentRoot.Wwwroot, "app.css"));

    static string Rule(string css, string selector)
    {
        var idx = css.IndexOf(selector + " {", StringComparison.Ordinal);
        idx.Should().BeGreaterThan(-1, selector);
        return css[idx..css.IndexOf('}', idx)];
    }

    [Fact]
    public void All_three_share_sheets_put_the_family_name_in_its_own_span()
    {
        var razor = File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Memories.razor"));
        razor.Split("<span class=\"share-sheet__family-name\">@f.Name</span>").Length.Should().Be(4);
    }

    [Fact]
    public void Name_and_hint_wrapper_is_a_wrapping_flex_row_and_the_name_does_not_shrink()
    {
        var wrapper = Rule(Css, ".share-sheet .check-list label > .share-sheet__family");
        wrapper.Should().Contain("display: flex");
        wrapper.Should().Contain("flex-wrap: wrap");

        var name = Rule(Css, ".share-sheet__family-name");
        name.Should().Contain("flex: 0 0 auto");
        name.Should().Contain("max-width: 100%");
        name.Should().NotContain("nowrap");
    }

    [Fact]
    public void Checkbox_aligns_to_the_top_of_the_family_label()
    {
        Rule(Css, ".share-sheet .check-list label:has(> .share-sheet__family)")
            .Should().Contain("align-items: flex-start");
    }
}

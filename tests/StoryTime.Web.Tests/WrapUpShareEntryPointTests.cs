using FluentAssertions;

namespace StoryTime.Web.Tests;

public class WrapUpShareEntryPointTests
{
    static string Interview() =>
        File.ReadAllText(Path.Combine(WebContentRoot.Find(), "Components", "Pages", "Interview.razor"));

    [Fact]
    public void Wrap_up_dropdown_leaves_out_families_already_in_the_suggestion_card()
    {
        var razor = Interview();
        razor.Should().Contain("List<FamilyDto> DropdownShareFamilies =>");
        razor.Should().Contain("shareSuggestions.All(s => s.FamilyArchiveId != f.Id)");
        razor.Should().Contain("@if (DropdownShareFamilies.Count > 0)");
        razor.Should().Contain("@foreach (var f in DropdownShareFamilies)");
    }

    [Fact]
    public void Dropdown_share_button_uses_the_family_the_dropdown_shows()
    {
        var razor = Interview();
        razor.Should().Contain("@onclick=\"BeginDropdownShareReviewAsync\"");
        razor.Should().Contain("shareTarget = DropdownShareTarget;");
    }

    [Fact]
    public void Suggestion_card_is_unchanged()
    {
        var razor = Interview();
        razor.Should().Contain("<h4>Share with family?</h4>");
        razor.Should().Contain("BeginShareSuggestionAsync(suggestion)");
    }
}

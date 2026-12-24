using FluentAssertions;

namespace StoryTime.Web.Tests;

public class ShareSuggestionsMarkupTests
{
    [Fact]
    public void Interview_and_Memories_render_share_suggestion_prompts()
    {
        var root = WebContentRoot.Find();
        var interview = File.ReadAllText(Path.Combine(root, "Components", "Pages", "Interview.razor"));
        var memories = File.ReadAllText(Path.Combine(root, "Components", "Pages", "Memories.razor"));
        var api = File.ReadAllText(Path.Combine(root, "Services", "ApiClient.cs"));

        interview.Should().Contain("share-suggestions");
        interview.Should().Contain("LoadShareSuggestionsAsync");
        interview.Should().Contain("ShareSuggestionAsync");
        interview.Should().Contain("Share with family?");

        memories.Should().Contain("share-suggestions");
        memories.Should().Contain("Suggested shares");
        memories.Should().Contain("LoadShareSuggestionsAsync");
        memories.Should().Contain("share-suggestions__hint");
        memories.Should().Contain("OpenSuggestionShare");
        memories.Should().Contain("Share with @suggestion.FamilyName");
        memories.Should().Contain("memory-card__footer");
        memories.Should().Contain("share-trigger");

        api.Should().Contain("GetShareSuggestionsAsync");
        api.Should().Contain("/curiosity/share-suggestions");
    }
}

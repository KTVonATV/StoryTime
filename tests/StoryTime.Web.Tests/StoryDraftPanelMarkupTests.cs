using FluentAssertions;

namespace StoryTime.Web.Tests;

public class StoryDraftPanelMarkupTests
{
    [Fact]
    public void Source_links_open_memories_by_id_route_not_focus_query()
    {
        var path = Path.Combine(WebContentRoot.Find(), "Components", "Shared", "StoryDraftPanel.razor");
        var source = File.ReadAllText(path);

        source.Should().Contain("/memories/{s.MemoryId:D}",
            "draft sources must deep-link via the Memories route segment");
        source.Should().NotContain("?focus=",
            "Memories ignores ?focus=; use /memories/{id} or ?id=");
        source.Should().NotContain("memories?focus");
        source.Should().Contain("story-draft-panel__sources");
        source.Should().Contain("Accept & save");
        source.Should().Contain("Discard");
    }
}

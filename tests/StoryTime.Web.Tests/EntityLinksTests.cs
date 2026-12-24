using FluentAssertions;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

public class EntityLinksTests
{
    [Theory]
    [InlineData("LifeEvent", "/timeline")]
    [InlineData("event", "/timeline")]
    [InlineData("Memory", "/memories")]
    [InlineData("Narrative", "/narratives")]
    [InlineData("Conversation", "/interview")]
    [InlineData("Person", "/people")]
    [InlineData("Place", "/places")]
    public void PathFor_maps_search_entity_types_to_pages(string type, string path) =>
        EntityLinks.PathFor(type).Should().Be(path);

    [Fact]
    public void Href_includes_the_record_id()
    {
        var id = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        EntityLinks.Href("Narrative", id).Should().Be("/narratives?id=aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        EntityLinks.Href("LifeEvent", id).Should().Be("/timeline?id=aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        EntityLinks.Href("Memory", id).Should().Be("/memories/aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
    }

    [Fact]
    public void Href_for_family_feed_hits_opens_family_page()
    {
        var entityId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
        var familyId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        EntityLinks.Href("Memory", entityId, familyId)
            .Should().Be("/families/11111111-2222-3333-4444-555555555555");
        EntityLinks.PathFor("StoryShare").Should().Be("/families");
    }
}

using FluentAssertions;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Services;

namespace StoryTime.Domain.Tests;

public class SessionStoryTests
{
    [Fact]
    public void Worth_saving_requires_a_real_user_story()
    {
        var thin = Conversation.Create(Guid.NewGuid(), "Aria · Seed interview");
        thin.Start();
        thin.AddTurn("assistant", "Who are you?");
        thin.AddTurn("user", "I'm done");
        SessionStory.IsWorthSaving(thin).Should().BeFalse();

        var story = Conversation.Create(Guid.NewGuid(), "Aria · Seed interview");
        story.Start();
        story.AddTurn("assistant", "Who are you?");
        story.AddTurn("user", "We went fishing at Clear Lake every summer with Dad.");
        story.AddTurn("user", "I'm done");
        SessionStory.IsWorthSaving(story).Should().BeTrue();
        SessionStory.StoryContent(story).Should().Contain("Clear Lake");
        SessionStory.StoryContent(story).Should().NotContain("I'm done");
    }

    [Fact]
    public void Skip_phrases_are_not_a_story()
    {
        var c = Conversation.Create(Guid.NewGuid(), "Photo: Picnic");
        c.Start();
        c.AddTurn("user", "another picture");
        SessionStory.IsWorthSaving(c).Should().BeFalse();
    }

    [Fact]
    public void Title_comes_from_the_first_story_line_or_photo()
    {
        var photo = Conversation.Create(Guid.NewGuid(), "Photo: Grandma's kitchen");
        photo.Start();
        SessionStory.SuggestTitle(photo).Should().Be("Grandma's kitchen");

        var spoken = Conversation.Create(Guid.NewGuid(), "Aria · Seed interview");
        spoken.Start();
        spoken.AddTurn("user", "We went fishing at Clear Lake every summer. The cabin still smells like pine.");
        SessionStory.SuggestTitle(spoken).Should().Contain("fishing at Clear Lake");
    }

    [Fact]
    public void Detects_year_and_named_people()
    {
        var text = "In 1972 my father was named Robert and we went fishing near the lake.";
        SessionStory.DetectYear(text).Should().Be(1972);
        SessionStory.DetectPersonNames(text, ["Sam"]).Should().Contain("Robert");
        SessionStory.DetectPersonNames("A day with Grandpa Joe at the cabin.", ["Grandpa Joe"])
            .Should().Contain("Grandpa Joe");
        SessionStory.DetectPersonNames("We always walked along the alley.", ["Al"])
            .Should().NotContain("Al");
        SessionStory.DetectPersonNames("Al took us fishing at the lake.", ["Al"])
            .Should().Contain("Al");
    }

    [Fact]
    public void Topic_tags_use_place_and_event_extraction_only()
    {
        var tags = SessionStory.TopicTags(
        [
            ("Place", "Clear Lake was home"),
            ("Event", "The summer we learned to fish."),
            ("Memory", "Should not become a tag")
        ]);
        tags.Should().Contain(t => t.Contains("Clear Lake"));
        tags.Should().NotContain("Should not become a tag");
    }

    [Fact]
    public void Memory_people_can_be_added_and_removed()
    {
        var memory = Memory.Create(Guid.NewGuid(), "Fishing", "We went fishing at Clear Lake.");
        var dad = Guid.NewGuid();
        var mom = Guid.NewGuid();
        memory.AddPerson(dad);
        memory.SetPeople([dad, mom]);
        memory.PersonIds.Should().BeEquivalentTo([dad, mom]);
        memory.RemovePerson(dad);
        memory.PersonIds.Should().Equal(mom);
    }

    [Fact]
    public void Done_phrases_match_spoken_wrap_ups()
    {
        SessionStory.IsDonePhrase("I'm done").Should().BeTrue();
        SessionStory.IsDonePhrase("that's all").Should().BeTrue();
        SessionStory.IsDonePhrase("We went fishing at Clear Lake.").Should().BeFalse();
    }
}

using FluentAssertions;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Services;

namespace StoryTime.Domain.Tests;

// For #174: a typed gate choice ("start a new one") in a fresh typed interview with no gate
// must not be kept as a story, while real story sentences using the same words stay.
public class SessionChoicePhraseTests
{
    [Theory]
    [InlineData("start a new one")]
    [InlineData("Start a new one.")]
    [InlineData("START A NEW ONE!")]
    [InlineData("  start   a new one  ")]
    [InlineData("start a new session")]
    [InlineData("start new")]
    [InlineData("Start new session")]
    [InlineData("new one")]
    [InlineData("new session")]
    [InlineData("start over")]
    [InlineData("Start over.")]
    [InlineData("from scratch")]
    [InlineData("another session")]
    [InlineData("continue last session")]
    [InlineData("Continue my last session.")]
    [InlineData("continue the last session")]
    [InlineData("resume last session")]
    [InlineData("resume my last session")]
    [InlineData("last session")]
    [InlineData("last one")]
    [InlineData("pick up where we left off")]
    [InlineData("Pick up where we left off.")]
    [InlineData("pick up where we left")]
    [InlineData("keep going")]
    // Polite lead-ins, only when the rest is exactly a gate choice.
    [InlineData("Let's start a new one.")]
    [InlineData("Lets start over")]
    [InlineData("Let us start a new session")]
    [InlineData("Please start a new one")]
    [InlineData("I want to continue last session")]
    [InlineData("I'd like to start a new one.")]
    [InlineData("I\u2019d like to start a new one.")]
    [InlineData("Id like to start over")]
    [InlineData("I would like to resume my last session")]
    public void Standalone_gate_choices_are_session_choice_phrases(string text) =>
        SessionStory.IsSessionChoicePhrase(text).Should().BeTrue();

    [Theory]
    // Bare short replies can be real mid-story answers and are not gate choices.
    [InlineData("yes")]
    [InlineData("Yes.")]
    [InlineData("yeah")]
    [InlineData("yep")]
    [InlineData("sure")]
    [InlineData("ok")]
    [InlineData("OK!")]
    [InlineData("okay")]
    [InlineData("no")]
    [InlineData("No.")]
    [InlineData("nope")]
    [InlineData("Please, yes.")]
    [InlineData("continue")]
    [InlineData("Continue!")]
    [InlineData("Let us continue")]
    [InlineData("resume")]
    [InlineData("unfinished")]
    [InlineData("fresh")]
    [InlineData("Fresh.")]
    [InlineData("new")]
    [InlineData("New.")]
    [InlineData("We bought a new one in 1965.")]
    [InlineData("We bought a new one in 1965")]
    [InlineData("I had to start over in Chicago after the war.")]
    [InlineData("I had to start over in Chicago")]
    [InlineData("I want to continue telling you about my grandmother's farm.")]
    [InlineData("We made the pie from scratch every Thanksgiving.")]
    [InlineData("We made bread from scratch every Sunday")]
    [InlineData("We kept going until sunset.")]
    [InlineData("Let's continue talking about the lake house")]
    [InlineData("Please tell me about the new one we bought")]
    [InlineData("I'd like to start over with the story of the farm")]
    [InlineData("Yes, we moved to Denver in 1958.")]
    [InlineData("No, my brother stayed behind.")]
    [InlineData("Okay, so the summer we went to Clear Lake.")]
    [InlineData("The last one of my sisters was born in 1940.")]
    [InlineData("We had a fresh start after the fire.")]
    [InlineData("She always said keep going, dear.")]
    [InlineData("We started a new session of school in September.")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("...")]
    public void Real_story_sentences_are_not_session_choice_phrases(string? text)
    {
        SessionStory.IsSessionChoicePhrase(text).Should().BeFalse();
    }

    [Fact]
    public void Only_a_gate_choice_is_not_worth_saving()
    {
        foreach (var choice in new[] { "start a new one", "Start a new one.", "continue last session", "Let's start over" })
        {
            var c = Conversation.Create(Guid.NewGuid(), "Aria · typed session");
            c.Start();
            c.AddTurn("assistant", "Tell me about a day that still matters.");
            c.AddTurn("user", choice);
            SessionStory.IsWorthSaving(c).Should().BeFalse($"'{choice}' is only a gate choice");
            SessionStory.StoryLines(c).Should().BeEmpty();
            SessionStory.SuggestTitle(c).Should().Be("A story from Aria");
        }
    }

    [Fact]
    public void Gate_choice_followed_by_a_real_story_keeps_only_the_story()
    {
        var c = Conversation.Create(Guid.NewGuid(), "Aria · typed session");
        c.Start();
        c.AddTurn("user", "start a new one");
        c.AddTurn("assistant", "Tell me about a day that still matters.");
        c.AddTurn("user", "We went fishing at Clear Lake every summer with Dad.");
        c.AddTurn("user", "I'm done");

        SessionStory.IsWorthSaving(c).Should().BeTrue();
        SessionStory.StoryContent(c).Should().Be("We went fishing at Clear Lake every summer with Dad.");
        SessionStory.SuggestTitle(c).Should().Contain("fishing at Clear Lake");
        SessionStory.SuggestTitle(c).Should().NotContain("start a new one");
    }

    [Fact]
    public void Mid_story_short_answers_stay_in_story_content()
    {
        var c = Conversation.Create(Guid.NewGuid(), "Aria · typed session");
        c.Start();
        c.AddTurn("assistant", "Where did you grow up?");
        c.AddTurn("user", "In a small town outside Omaha.");
        c.AddTurn("assistant", "Did you live there long?");
        c.AddTurn("user", "Yes.");
        c.AddTurn("assistant", "Did your family own the farm?");
        c.AddTurn("user", "No.");
        c.AddTurn("assistant", "Was it the old barn?");
        c.AddTurn("user", "Okay.");
        c.AddTurn("assistant", "Was the tractor old or new?");
        c.AddTurn("user", "New.");
        c.AddTurn("assistant", "And the milk?");
        c.AddTurn("user", "Fresh.");
        c.AddTurn("user", "We had dairy cows and my dad sold milk to the creamery.");
        c.AddTurn("user", "I'm done");

        SessionStory.IsWorthSaving(c).Should().BeTrue();
        SessionStory.StoryLines(c).Should().Equal(
            "In a small town outside Omaha.",
            "Yes.",
            "No.",
            "Okay.",
            "New.",
            "Fresh.",
            "We had dairy cows and my dad sold milk to the creamery.");
        var content = SessionStory.StoryContent(c);
        foreach (var answer in new[] { "Yes.", "No.", "Okay.", "New.", "Fresh." })
            content.Should().Contain(answer);
    }

    [Fact]
    public void Story_sentences_with_choice_words_stay_in_the_story()
    {
        var c = Conversation.Create(Guid.NewGuid(), "Aria · typed session");
        c.Start();
        c.AddTurn("user", "We bought a new one in 1965.");
        c.AddTurn("user", "I had to start over in Chicago after the war.");
        c.AddTurn("user", "We made the pie from scratch every Thanksgiving.");

        SessionStory.IsWorthSaving(c).Should().BeTrue();
        SessionStory.StoryLines(c).Should().Equal(
            "We bought a new one in 1965.",
            "I had to start over in Chicago after the war.",
            "We made the pie from scratch every Thanksgiving.");
        SessionStory.SuggestTitle(c).Should().Be("We bought a new one in 1965.");
    }
}

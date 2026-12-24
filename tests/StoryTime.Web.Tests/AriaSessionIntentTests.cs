using FluentAssertions;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

public class AriaSessionIntentTests
{
    [Theory]
    [InlineData("continue", AriaSessionChoice.Continue)]
    [InlineData("Yes, continue the last one", AriaSessionChoice.Continue)]
    [InlineData("resume please", AriaSessionChoice.Continue)]
    [InlineData("pick up where we left off", AriaSessionChoice.Continue)]
    [InlineData("yeah", AriaSessionChoice.Continue)]
    [InlineData("start a new one", AriaSessionChoice.Fresh)]
    [InlineData("new session", AriaSessionChoice.Fresh)]
    [InlineData("start over", AriaSessionChoice.Fresh)]
    [InlineData("no", AriaSessionChoice.Fresh)]
    [InlineData("", AriaSessionChoice.Unknown)]
    [InlineData("purple banana", AriaSessionChoice.Unknown)]
    public void ParseSession_maps_spoken_replies(string text, AriaSessionChoice expected) =>
        AriaSessionIntent.ParseSession(text).Should().Be(expected);

    [Theory]
    [InlineData("tell a story", AriaStoryMode.Story)]
    [InlineData("I want to tell it in my own words", AriaStoryMode.Story)]
    [InlineData("just talk", AriaStoryMode.Story)]
    [InlineData("interview me", AriaStoryMode.Interview)]
    [InlineData("ask me questions", AriaStoryMode.Interview)]
    [InlineData("look at a photograph", AriaStoryMode.Photo)]
    [InlineData("show me a picture", AriaStoryMode.Photo)]
    [InlineData("a photo please", AriaStoryMode.Photo)]
    [InlineData("hmm", AriaStoryMode.Unknown)]
    public void ParseMode_maps_spoken_replies(string text, AriaStoryMode expected) =>
        AriaSessionIntent.ParseMode(text).Should().Be(expected);

    [Fact]
    public void Photo_wins_when_someone_says_story_about_a_picture() =>
        AriaSessionIntent.ParseMode("tell the story of this picture").Should().Be(AriaStoryMode.Photo);

    [Theory]
    [InlineData("QA finish-path check Sep 5 — I remember Clear Lake evenings with family.", true)]
    [InlineData("We spent summer evenings around Clear Lake with family.", true)]
    [InlineData("purple banana", false)]
    [InlineData("start a new one", false)]
    [InlineData("continue", false)]
    [InlineData("yes", false)]
    public void LooksLikeStoryStart_detects_narrative_not_session_choice(string text, bool expected) =>
        AriaSessionIntent.LooksLikeStoryStart(text).Should().Be(expected);

}
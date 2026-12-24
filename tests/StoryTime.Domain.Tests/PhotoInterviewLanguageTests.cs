using FluentAssertions;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Services;

namespace StoryTime.Domain.Tests;

public class PhotoInterviewLanguageTests
{
    [Theory]
    [InlineData("another picture")]
    [InlineData("Not this one.")]
    [InlineData("pick a new one")]
    [InlineData("skip this photo")]
    [InlineData("different picture")]
    [InlineData("next photo")]
    [InlineData("lets pick another picture")]
    [InlineData("can we look at another picture")]
    public void Skip_phrases_are_detected(string text) =>
        PhotoInterviewLanguage.IsSkipPhrase(text).Should().BeTrue();

    [Theory]
    [InlineData("We used to skip stones at the lake")]
    [InlineData("Dad is in this picture with me")]
    [InlineData("")]
    [InlineData("We took another picture of the lake that day")]
    [InlineData("There is another picture of Robert hanging in the hallway")]
    public void Stories_are_not_skips(string text) =>
        PhotoInterviewLanguage.IsSkipPhrase(text).Should().BeFalse();

    [Fact]
    public void Skip_matching_is_not_a_naive_contains_another_picture()
    {
        var source = File.ReadAllText(Path.Combine(
            RepoRoot(), "src", "StoryTime.Domain", "Services", "PhotoInterviewLanguage.cs"));
        source.Should().NotContain("t.Contains(\"another picture\"");
        PhotoInterviewLanguage.IsSkipPhrase("We took another picture of the lake that day").Should().BeFalse();
        PhotoInterviewLanguage.IsSkipPhrase("another picture").Should().BeTrue();
    }

    [Fact]
    public void Photo_questions_are_about_this_picture()
    {
        var media = MediaAsset.Create(Guid.NewGuid(), MediaProviderKind.Local, "ext", "Picnic");
        media.UpdateMetadata("Picnic", null, "Lake", new DateTimeOffset(1985, 5, 1, 0, 0, 0, TimeSpan.Zero));
        var questions = PhotoInterviewLanguage.QuestionsFor(media, false);
        questions.Should().OnlyContain(q =>
            q.Contains("picture", StringComparison.OrdinalIgnoreCase)
            || q.Contains("this", StringComparison.OrdinalIgnoreCase)
            || q.Contains("Lake", StringComparison.OrdinalIgnoreCase)
            || q.Contains("scene", StringComparison.OrdinalIgnoreCase)
            || q.Contains("moment", StringComparison.OrdinalIgnoreCase));
        questions.Should().NotContain(q => q.Contains("voice", StringComparison.OrdinalIgnoreCase));
        questions[0].Should().Contain("Lake");
    }

    [Fact]
    public void Skip_turns_are_not_story_transcript()
    {
        var conversation = Conversation.Create(Guid.NewGuid(), "Photos");
        conversation.Start();
        conversation.AddTurn("assistant", PhotoInterviewLanguage.OpeningQuestion(null, false));
        conversation.AddTurn("user", "another picture");
        conversation.AddTurn("assistant", "Okay");
        PhotoInterviewLanguage.HasStoryTurns(conversation).Should().BeFalse();
        PhotoInterviewLanguage.StoryTranscript(conversation).Should().BeEmpty();
        conversation.AddTurn("user", "That was my father Robert at the lake in 1972.");
        PhotoInterviewLanguage.HasStoryTurns(conversation).Should().BeTrue();
        PhotoInterviewLanguage.StoryTranscript(conversation).Should().Contain("Robert");
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "StoryTime.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repo root");
    }
}

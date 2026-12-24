using FluentAssertions;
using StoryTime.Application.DTOs;
using StoryTime.Web.Services;

namespace StoryTime.Web.Tests;

public class InterviewSessionChooserTests
{
    [Fact]
    public void No_prior_session_skips_chooser()
    {
        InterviewSessionChooser.ShouldShowChooser([]).Should().BeFalse();
        InterviewSessionChooser.FindResumable([]).Should().BeNull();
    }

    [Fact]
    public void Empty_planned_shell_is_not_resumable()
    {
        var planned = Dto("Planned", "Seed", started: DateTimeOffset.UtcNow);
        InterviewSessionChooser.ShouldShowChooser([planned]).Should().BeFalse();
    }

    [Fact]
    public void Completed_or_abandoned_transcripts_are_not_resumable()
    {
        var done = Dto("Completed", "Seed", started: HoursAgo(2), completed: HoursAgo(1),
            turns: [Turn(1, "assistant", "Who are you?"), Turn(2, "user", "Jordan")]);
        var dropped = Dto("Abandoned", "Seed", started: HoursAgo(3),
            turns: [Turn(1, "assistant", "Tell me about Clear Lake.")]);
        InterviewSessionChooser.ShouldShowChooser([done, dropped]).Should().BeFalse();
    }

    [Fact]
    public void Unfinished_transcript_shows_chooser_with_last_question_preview()
    {
        var open = Dto("InProgress", "Seed", started: HoursAgo(1),
            turns:
            [
                Turn(1, "assistant", "Where did your earliest sense of home live?"),
                Turn(2, "user", "Clear Lake, with the QA-tester cabin.")
            ]);

        InterviewSessionChooser.ShouldShowChooser([open]).Should().BeTrue();
        var found = InterviewSessionChooser.FindResumable([open]);
        found.Should().NotBeNull();
        found!.Id.Should().Be(open.Id);
        InterviewSessionChooser.PreviewLine(open).Should().Contain("Where did your earliest sense of home live?");
    }

    [Fact]
    public void Resume_candidate_is_latest_open_any_pass()
    {
        var olderSeed = Dto("InProgress", "Seed", started: HoursAgo(5),
            turns: [Turn(1, "assistant", "Who are you?", HoursAgo(5))]);
        var newerSpine = Dto("InProgress", "Spine", started: HoursAgo(1),
            turns: [Turn(1, "assistant", "Walk me through the chapters.", HoursAgo(1))]);

        var found = InterviewSessionChooser.FindResumable([olderSeed, newerSpine]);
        found!.Id.Should().Be(newerSpine.Id);
        InterviewSessionChooser.PreviewLine(found).Should().Contain("chapters");
    }

    [Fact]
    public void New_session_conversation_is_a_distinct_id()
    {
        var prior = Dto("InProgress", "Seed", started: HoursAgo(2),
            turns: [Turn(1, "assistant", "Old question", HoursAgo(2)), Turn(2, "user", "Old reply", HoursAgo(2))]);
        var fresh = Dto("InProgress", "Seed", started: DateTimeOffset.UtcNow,
            turns: [Turn(1, "assistant", "Who are you when you introduce yourself to someone new?", DateTimeOffset.UtcNow)]);

        prior.Id.Should().NotBe(fresh.Id);
        prior.Turns.Should().Contain(t => t.Content.Contains("Old reply"));
        fresh.Turns.Should().NotContain(t => t.Content.Contains("Old reply"));
        InterviewSessionChooser.FindResumable([prior, fresh])!.Id.Should().Be(fresh.Id);
    }

    [Fact]
    public void Preview_falls_back_to_date_when_no_assistant_turn()
    {
        var when = new DateTimeOffset(2026, 8, 28, 14, 0, 0, TimeSpan.Zero);
        var open = Dto("InProgress", "Seed", started: when, turns: [Turn(1, "user", "Just typing.", when)]);
        InterviewSessionChooser.PreviewLine(open).Should().Be("Aug 28");
    }

    [Fact]
    public void Preview_collapses_to_one_line()
    {
        var open = Dto("InProgress", "Seed", started: HoursAgo(1),
            turns: [Turn(1, "assistant", "Line one.\nLine two is extra.")]);
        InterviewSessionChooser.PreviewLine(open).Should().Be("Line one. Line two is extra.");
        InterviewSessionChooser.PreviewLine(open).Should().NotContain("\n");
    }

    [Fact]
    public void PickRecent_still_lists_completed_and_open_with_user_turns()
    {
        var completed = Dto("Completed", "Seed", started: HoursAgo(4), completed: HoursAgo(3),
            turns: [Turn(1, "user", "Done")]);
        var open = Dto("InProgress", "Seed", started: HoursAgo(1),
            turns: [Turn(1, "assistant", "Q"), Turn(2, "user", "A")]);
        var abandoned = Dto("Abandoned", "Seed", started: HoursAgo(2),
            turns: [Turn(1, "user", "left")]);

        var recent = InterviewSessionChooser.PickRecent([completed, open, abandoned]);
        recent.Select(c => c.Id).Should().Contain([completed.Id, open.Id]);
        recent.Select(c => c.Id).Should().NotContain(abandoned.Id);
    }

    static DateTimeOffset HoursAgo(int hours) => DateTimeOffset.UtcNow.AddHours(-hours);

    static ConversationTurnDto Turn(int seq, string role, string content, DateTimeOffset? at = null) =>
        new(seq, role, content, at ?? DateTimeOffset.UtcNow.AddMinutes(seq));

    static ConversationDto Dto(
        string status,
        string pass,
        DateTimeOffset? started = null,
        DateTimeOffset? completed = null,
        IReadOnlyList<ConversationTurnDto>? turns = null) =>
        new(
            Guid.NewGuid(),
            "Aria · interview",
            status,
            pass,
            false,
            started,
            completed,
            null,
            turns ?? []);
}

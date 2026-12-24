using FluentAssertions;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;

namespace StoryTime.Domain.Tests;

public class CoverageQueueTests
{
    [Fact]
    public void Defer_and_restore_toggle_later_queue()
    {
        var gap = KnowledgeGap.Create(Guid.NewGuid(), "1970s", "Sparse decade", KnowledgeGapPriority.High, "What about the 1970s?");
        gap.IsDeferred.Should().BeFalse();
        gap.Defer();
        gap.IsDeferred.Should().BeTrue();
        gap.RestoreToQueue();
        gap.IsDeferred.Should().BeFalse();
    }

    [Fact]
    public void ScheduleReminder_and_notify_returns_to_active_queue()
    {
        var gap = KnowledgeGap.Create(Guid.NewGuid(), "School", "Missing school days", KnowledgeGapPriority.Medium, "Tell me about a day at school.");
        gap.Defer();
        gap.ScheduleReminder(DateTimeOffset.UtcNow.AddDays(1));
        gap.ReminderAt.Should().NotBeNull();
        gap.MarkReminderNotified(DateTimeOffset.UtcNow.AddDays(2)).Should().BeTrue();
        gap.IsDeferred.Should().BeFalse();
        gap.ReminderNotifiedAt.Should().NotBeNull();
    }

    [Fact]
    public void Resolve_records_audit_and_clears_defer_reminder()
    {
        var gap = KnowledgeGap.Create(Guid.NewGuid(), "Moving", "No moving stories", KnowledgeGapPriority.Critical);
        gap.Defer();
        gap.ScheduleReminder(DateTimeOffset.UtcNow.AddHours(3));
        gap.Resolve("AutoInterview", "Filled by Aria session: First apartment");
        gap.IsResolved.Should().BeTrue();
        gap.ResolutionKind.Should().Be("AutoInterview");
        gap.ResolutionNote.Should().Contain("First apartment");
        gap.IsDeferred.Should().BeFalse();
        gap.ReminderAt.Should().BeNull();
    }

    [Fact]
    public void InterviewPath_includes_gap_id()
    {
        var gap = KnowledgeGap.Create(Guid.NewGuid(), "Family", "Need a family afternoon", KnowledgeGapPriority.Low, "What’s one afternoon with family?");
        gap.InterviewPath().Should().Contain(gap.Id.ToString("D"));
        gap.OpeningPrompt().Should().Contain("afternoon");
    }
}

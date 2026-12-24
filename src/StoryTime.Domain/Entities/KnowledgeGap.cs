using StoryTime.Domain.Common;
using StoryTime.Domain.Enums;

namespace StoryTime.Domain.Entities;

/// <summary>
/// Identified by the Curiosity Engine — gaps in coverage that should drive future interviews.
/// </summary>
public class KnowledgeGap : Entity, IArchiveScoped
{
    public Guid ArchiveId { get; private set; }
    public string Topic { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public KnowledgeGapPriority Priority { get; private set; }
    public string? RelatedEntityType { get; private set; }
    public Guid? RelatedEntityId { get; private set; }
    public int? RelatedYear { get; private set; }
    public bool IsResolved { get; private set; }
    public string? SuggestedQuestion { get; private set; }
    public DateTimeOffset? ResolvedAt { get; private set; }

    /// <summary>When true, gap sits in the Later section instead of the active Next queue.</summary>
    public bool IsDeferred { get; private set; }

    /// <summary>Optional reminder fire time (in-app + email when prefs allow).</summary>
    public DateTimeOffset? ReminderAt { get; private set; }

    public DateTimeOffset? ReminderNotifiedAt { get; private set; }

    /// <summary>Manual | AutoMemory | AutoClaim | AutoEvent | AutoInterview</summary>
    public string? ResolutionKind { get; private set; }

    public string? ResolutionNote { get; private set; }

    private KnowledgeGap() { }

    public static KnowledgeGap Create(
        Guid archiveId,
        string topic,
        string description,
        KnowledgeGapPriority priority,
        string? suggestedQuestion = null,
        string? relatedEntityType = null,
        Guid? relatedEntityId = null,
        int? relatedYear = null)
    {
        if (string.IsNullOrWhiteSpace(topic))
            throw new ArgumentException("Topic is required.", nameof(topic));
        if (string.IsNullOrWhiteSpace(description))
            throw new ArgumentException("Description is required.", nameof(description));

        return new KnowledgeGap
        {
            ArchiveId = archiveId,
            Topic = topic.Trim(),
            Description = description.Trim(),
            Priority = priority,
            SuggestedQuestion = suggestedQuestion?.Trim(),
            RelatedEntityType = relatedEntityType?.Trim(),
            RelatedEntityId = relatedEntityId,
            RelatedYear = relatedYear
        };
    }

    public void Resolve(string kind = "Manual", string? note = null)
    {
        if (IsResolved) return;
        IsResolved = true;
        ResolvedAt = DateTimeOffset.UtcNow;
        ResolutionKind = string.IsNullOrWhiteSpace(kind) ? "Manual" : kind.Trim();
        ResolutionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        IsDeferred = false;
        ReminderAt = null;
        Touch();
    }

    public void Defer()
    {
        if (IsResolved) return;
        IsDeferred = true;
        Touch();
    }

    public void RestoreToQueue()
    {
        if (IsResolved) return;
        IsDeferred = false;
        Touch();
    }

    public void ScheduleReminder(DateTimeOffset when)
    {
        if (IsResolved) return;
        if (when <= DateTimeOffset.UtcNow.AddMinutes(-1))
            throw new ArgumentException("Reminder must be in the future.", nameof(when));
        ReminderAt = when.ToUniversalTime();
        ReminderNotifiedAt = null;
        Touch();
    }

    public void ClearReminder()
    {
        ReminderAt = null;
        ReminderNotifiedAt = null;
        Touch();
    }

    public bool MarkReminderNotified(DateTimeOffset? now = null)
    {
        var at = now ?? DateTimeOffset.UtcNow;
        if (IsResolved || ReminderAt is null || ReminderAt > at || ReminderNotifiedAt is not null)
            return false;
        ReminderNotifiedAt = at;
        // Due reminder pulls the gap back to the front of the active queue.
        IsDeferred = false;
        Touch();
        return true;
    }

    public void RaisePriority(KnowledgeGapPriority priority)
    {
        if (priority > Priority)
        {
            Priority = priority;
            Touch();
        }
    }

    public string InterviewPath()
    {
        return $"/interview?start=true&gapId={Id:D}";
    }

    public string OpeningPrompt()
    {
        if (!string.IsNullOrWhiteSpace(SuggestedQuestion))
            return SuggestedQuestion!;
        if (RelatedYear is int year)
            return $"Tell me about {Topic} around {year}. What do you remember happening?";
        return $"I'd love to fill in a gap about {Topic}. {Description} What comes to mind first?";
    }
}

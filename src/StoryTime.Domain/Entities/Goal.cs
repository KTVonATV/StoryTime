using StoryTime.Domain.Common;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Domain.Entities;

public class Goal : Entity, IArchiveScoped
{
    public Guid ArchiveId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public string Status { get; private set; } = "Active";
    public LifeDate? TargetDate { get; private set; }
    public LifeDate? AchievedDate { get; private set; }

    private Goal() { }

    public static Goal Create(Guid archiveId, string title, string? description = null, LifeDate? targetDate = null)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Goal title is required.", nameof(title));

        return new Goal
        {
            ArchiveId = archiveId,
            Title = title.Trim(),
            Description = description?.Trim(),
            TargetDate = targetDate,
            Status = "Active"
        };
    }

    public void Update(string title, string? description, string status, LifeDate? targetDate)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Goal title is required.", nameof(title));

        Title = title.Trim();
        Description = description?.Trim();
        Status = status.Trim();
        TargetDate = targetDate;
        Touch();
    }

    public void MarkAchieved(LifeDate when)
    {
        Status = "Achieved";
        AchievedDate = when;
        Touch();
    }
}

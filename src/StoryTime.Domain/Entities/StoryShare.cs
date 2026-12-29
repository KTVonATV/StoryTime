using StoryTime.Domain.Common;

namespace StoryTime.Domain.Entities;

/// <summary>
/// Projection of a personal-archive story into a family archive feed.
/// </summary>
public class StoryShare : Entity, ISoftDeletable
{
    public DateTimeOffset? DeletedAt { get; set; }
    public Guid SourceArchiveId { get; private set; }
    public string SourceEntityType { get; private set; } = string.Empty;
    public Guid SourceEntityId { get; private set; }
    public Guid TargetFamilyArchiveId { get; private set; }
    public string SharedByUserId { get; private set; } = string.Empty;
    public DateTimeOffset SharedAt { get; private set; }
    public string? TitleSnapshot { get; private set; }
    public string? ExcerptSnapshot { get; private set; }

    private StoryShare() { }

    public static StoryShare Create(
        Guid sourceArchiveId,
        string sourceEntityType,
        Guid sourceEntityId,
        Guid targetFamilyArchiveId,
        string sharedByUserId,
        string? titleSnapshot = null,
        string? excerptSnapshot = null)
    {
        if (string.IsNullOrWhiteSpace(sourceEntityType))
            throw new ArgumentException("Source entity type is required.", nameof(sourceEntityType));
        if (string.IsNullOrWhiteSpace(sharedByUserId))
            throw new ArgumentException("Shared-by user is required.", nameof(sharedByUserId));

        return new StoryShare
        {
            SourceArchiveId = sourceArchiveId,
            SourceEntityType = sourceEntityType.Trim(),
            SourceEntityId = sourceEntityId,
            TargetFamilyArchiveId = targetFamilyArchiveId,
            SharedByUserId = sharedByUserId,
            SharedAt = DateTimeOffset.UtcNow,
            TitleSnapshot = titleSnapshot?.Trim(),
            ExcerptSnapshot = excerptSnapshot?.Trim()
        };
    }
}

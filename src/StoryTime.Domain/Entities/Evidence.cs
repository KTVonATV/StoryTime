using StoryTime.Domain.Common;

namespace StoryTime.Domain.Entities;

/// <summary>
/// Provenance link: every generated or extracted statement retains supporting evidence.
/// </summary>
public class Evidence : Entity, IArchiveScoped, ISoftDeletable
{
    public DateTimeOffset? DeletedAt { get; set; }
    public Guid ArchiveId { get; private set; }
    public string TargetEntityType { get; private set; } = string.Empty;
    public Guid TargetEntityId { get; private set; }
    public string SourceType { get; private set; } = string.Empty;
    public Guid? SourceId { get; private set; }
    public string Excerpt { get; private set; } = string.Empty;
    public double Confidence { get; private set; } = 1.0;
    public int? StartOffset { get; private set; }
    public int? EndOffset { get; private set; }

    private Evidence() { }

    public static Evidence Create(
        Guid archiveId,
        string targetEntityType,
        Guid targetEntityId,
        string sourceType,
        string excerpt,
        Guid? sourceId = null,
        double confidence = 1.0,
        int? startOffset = null,
        int? endOffset = null)
    {
        if (string.IsNullOrWhiteSpace(targetEntityType))
            throw new ArgumentException("Target type is required.", nameof(targetEntityType));
        if (string.IsNullOrWhiteSpace(sourceType))
            throw new ArgumentException("Source type is required.", nameof(sourceType));
        if (string.IsNullOrWhiteSpace(excerpt))
            throw new ArgumentException("Excerpt is required.", nameof(excerpt));
        if (confidence is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(confidence));

        return new Evidence
        {
            ArchiveId = archiveId,
            TargetEntityType = targetEntityType.Trim(),
            TargetEntityId = targetEntityId,
            SourceType = sourceType.Trim(),
            SourceId = sourceId,
            Excerpt = excerpt.Trim(),
            Confidence = confidence,
            StartOffset = startOffset,
            EndOffset = endOffset
        };
    }
}

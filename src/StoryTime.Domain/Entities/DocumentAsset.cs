using StoryTime.Domain.Common;
using StoryTime.Domain.Enums;

namespace StoryTime.Domain.Entities;

/// <summary>
/// Source document in the Archive layer (scans, letters, certificates) — preserved separately from History.
/// </summary>
public class DocumentAsset : Entity, IArchiveScoped
{
    public Guid ArchiveId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public string Kind { get; private set; } = "Document";
    public string? StorageUri { get; private set; }
    public string? MimeType { get; private set; }
    public Guid? RelatedEventId { get; private set; }
    public Guid? RelatedPersonId { get; private set; }
    public DateTimeOffset? CapturedAt { get; private set; }

    private DocumentAsset() { }

    public static DocumentAsset Create(
        Guid archiveId,
        string title,
        string? kind = null,
        string? description = null,
        string? storageUri = null,
        string? mimeType = null)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Title is required.", nameof(title));

        return new DocumentAsset
        {
            ArchiveId = archiveId,
            Title = title.Trim(),
            Kind = string.IsNullOrWhiteSpace(kind) ? "Document" : kind.Trim(),
            Description = description?.Trim(),
            StorageUri = storageUri?.Trim(),
            MimeType = mimeType?.Trim()
        };
    }

    public void Link(Guid? eventId, Guid? personId)
    {
        RelatedEventId = eventId;
        RelatedPersonId = personId;
        Touch();
    }

    public void Update(string title, string? description, string? kind)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Title is required.", nameof(title));
        Title = title.Trim();
        Description = description?.Trim();
        if (!string.IsNullOrWhiteSpace(kind))
            Kind = kind.Trim();
        Touch();
    }
}

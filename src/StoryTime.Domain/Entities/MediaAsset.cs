using StoryTime.Domain.Common;
using StoryTime.Domain.Enums;

namespace StoryTime.Domain.Entities;

public class MediaAsset : Entity, IArchiveScoped
{
    public Guid ArchiveId { get; private set; }
    public MediaProviderKind Provider { get; private set; }
    public string ExternalId { get; private set; } = string.Empty;
    public string? Title { get; private set; }
    public string? Description { get; private set; }
    public string? MimeType { get; private set; }
    public string? ThumbnailUrl { get; private set; }
    public string? OriginalUrl { get; private set; }
    public DateTimeOffset? CapturedAt { get; private set; }
    public string? LocationLabel { get; private set; }
    public bool UsedInInterview { get; private set; }
    public string? StorageKey { get; private set; }

    public List<Guid> TaggedPersonIds { get; private set; } = [];

    private MediaAsset() { }

    public static MediaAsset Create(
        Guid archiveId,
        MediaProviderKind provider,
        string externalId,
        string? title = null,
        string? mimeType = null,
        DateTimeOffset? capturedAt = null)
    {
        if (string.IsNullOrWhiteSpace(externalId))
            throw new ArgumentException("External id is required.", nameof(externalId));

        return new MediaAsset
        {
            ArchiveId = archiveId,
            Provider = provider,
            ExternalId = externalId.Trim(),
            Title = title?.Trim(),
            MimeType = mimeType?.Trim(),
            CapturedAt = capturedAt
        };
    }

    public void UpdateUrls(string? thumbnailUrl, string? originalUrl)
    {
        ThumbnailUrl = thumbnailUrl;
        OriginalUrl = originalUrl;
        Touch();
    }

    public void UpdateMetadata(string? title, string? description, string? locationLabel, DateTimeOffset? capturedAt)
    {
        Title = title?.Trim();
        Description = description?.Trim();
        LocationLabel = locationLabel?.Trim();
        CapturedAt = capturedAt;
        Touch();
    }

    public void TagPerson(Guid personId)
    {
        if (!TaggedPersonIds.Contains(personId))
        {
            TaggedPersonIds.Add(personId);
            Touch();
        }
    }

    public void SetTaggedPeople(IEnumerable<Guid> personIds)
    {
        TaggedPersonIds = personIds.Distinct().ToList();
        Touch();
    }

    public void MarkUsedInInterview()
    {
        UsedInInterview = true;
        Touch();
    }

    public void SetStorageKey(string? storageKey)
    {
        StorageKey = string.IsNullOrWhiteSpace(storageKey) ? null : storageKey.Trim();
        Touch();
    }
}

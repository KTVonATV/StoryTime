using StoryTime.Domain.Common;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Domain.Entities;

public class LifeEvent : Entity, IArchiveScoped
{
    public Guid ArchiveId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string? Summary { get; private set; }
    public string? DetailedNarrative { get; private set; }
    public LifeDate When { get; private set; } = LifeDate.Unknown();
    public Guid? PlaceId { get; private set; }
    public Guid? OrganizationId { get; private set; }
    public string? Category { get; private set; }
    public int Significance { get; private set; }

    public List<Guid> ParticipantIds { get; private set; } = [];
    public List<Guid> MediaAssetIds { get; private set; } = [];

    private LifeEvent() { }

    public static LifeEvent Create(
        Guid archiveId,
        string title,
        LifeDate when,
        string? summary = null,
        string? category = null,
        int significance = 5)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Event title is required.", nameof(title));
        if (significance is < 1 or > 10)
            throw new ArgumentOutOfRangeException(nameof(significance), "Significance must be 1–10.");

        return new LifeEvent
        {
            ArchiveId = archiveId,
            Title = title.Trim(),
            When = when,
            Summary = summary?.Trim(),
            Category = category?.Trim(),
            Significance = significance
        };
    }

    public void Update(string title, string? summary, string? detailed, LifeDate when, string? category, int significance)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Event title is required.", nameof(title));
        if (significance is < 1 or > 10)
            throw new ArgumentOutOfRangeException(nameof(significance), "Significance must be 1–10.");

        Title = title.Trim();
        Summary = summary?.Trim();
        DetailedNarrative = detailed?.Trim();
        When = when;
        Category = category?.Trim();
        Significance = significance;
        Touch();
    }

    public void LinkPlace(Guid? placeId)
    {
        PlaceId = placeId;
        Touch();
    }

    public void LinkOrganization(Guid? organizationId)
    {
        OrganizationId = organizationId;
        Touch();
    }

    public void AddParticipant(Guid personId)
    {
        if (!ParticipantIds.Contains(personId))
        {
            ParticipantIds.Add(personId);
            Touch();
        }
    }

    public void RemoveParticipant(Guid personId)
    {
        if (ParticipantIds.Remove(personId))
            Touch();
    }

    public void AttachMedia(Guid mediaAssetId)
    {
        if (!MediaAssetIds.Contains(mediaAssetId))
        {
            MediaAssetIds.Add(mediaAssetId);
            Touch();
        }
    }
}

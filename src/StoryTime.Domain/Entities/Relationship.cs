using StoryTime.Domain.Common;
using StoryTime.Domain.Enums;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Domain.Entities;

public class Relationship : Entity, IArchiveScoped
{
    public Guid ArchiveId { get; private set; }
    public Guid FromPersonId { get; private set; }
    public Guid ToPersonId { get; private set; }
    public RelationshipType Type { get; private set; }
    public string? Label { get; private set; }
    public LifeDate? ActiveFrom { get; private set; }
    public LifeDate? ActiveTo { get; private set; }
    public string? Notes { get; private set; }

    private Relationship() { }

    public static Relationship Create(
        Guid archiveId,
        Guid fromPersonId,
        Guid toPersonId,
        RelationshipType type,
        string? label = null)
    {
        if (fromPersonId == toPersonId)
            throw new ArgumentException("A person cannot have a relationship with themselves.");

        return new Relationship
        {
            ArchiveId = archiveId,
            FromPersonId = fromPersonId,
            ToPersonId = toPersonId,
            Type = type,
            Label = label?.Trim()
        };
    }

    public void Update(RelationshipType type, string? label, LifeDate? from, LifeDate? to, string? notes)
    {
        Type = type;
        Label = label?.Trim();
        ActiveFrom = from;
        ActiveTo = to;
        Notes = notes?.Trim();
        Touch();
    }
}

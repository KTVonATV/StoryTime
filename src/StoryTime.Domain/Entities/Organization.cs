using StoryTime.Domain.Common;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Domain.Entities;

public class Organization : Entity, IArchiveScoped
{
    public Guid ArchiveId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? Kind { get; private set; }
    public string? Description { get; private set; }
    public LifeDate? ActiveFrom { get; private set; }
    public LifeDate? ActiveTo { get; private set; }

    private Organization() { }

    public static Organization Create(Guid archiveId, string name, string? kind = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Organization name is required.", nameof(name));

        return new Organization
        {
            ArchiveId = archiveId,
            Name = name.Trim(),
            Kind = kind?.Trim()
        };
    }

    public void Update(string name, string? kind, string? description, LifeDate? from, LifeDate? to)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Organization name is required.", nameof(name));

        Name = name.Trim();
        Kind = kind?.Trim();
        Description = description?.Trim();
        ActiveFrom = from;
        ActiveTo = to;
        Touch();
    }
}

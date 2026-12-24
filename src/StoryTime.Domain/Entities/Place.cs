using StoryTime.Domain.Common;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Domain.Entities;

public class Place : Entity, IArchiveScoped
{
    public Guid ArchiveId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public string? Locality { get; private set; }
    public string? Region { get; private set; }
    public string? Country { get; private set; }
    public double? Latitude { get; private set; }
    public double? Longitude { get; private set; }
    public LifeDate? KnownFrom { get; private set; }
    public LifeDate? KnownTo { get; private set; }

    private Place() { }

    public static Place Create(Guid archiveId, string name, string? locality = null, string? region = null, string? country = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Place name is required.", nameof(name));

        return new Place
        {
            ArchiveId = archiveId,
            Name = name.Trim(),
            Locality = locality?.Trim(),
            Region = region?.Trim(),
            Country = country?.Trim()
        };
    }

    public void Update(string name, string? description, string? locality, string? region, string? country, double? lat, double? lon)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Place name is required.", nameof(name));

        Name = name.Trim();
        Description = description?.Trim();
        Locality = locality?.Trim();
        Region = region?.Trim();
        Country = country?.Trim();
        Latitude = lat;
        Longitude = lon;
        Touch();
    }

    public void SetCoordinates(double latitude, double longitude)
    {
        Latitude = latitude;
        Longitude = longitude;
        Touch();
    }
}

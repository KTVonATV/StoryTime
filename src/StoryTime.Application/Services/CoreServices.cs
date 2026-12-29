using StoryTime.Application;
using StoryTime.Application.DTOs;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Application.Services;

public class PersonService
{
    private readonly IPersonRepository _people;
    private readonly IRelationshipRepository _relationships;

    public PersonService(IPersonRepository people, IRelationshipRepository relationships)
    {
        _people = people;
        _relationships = relationships;
    }

    public async Task<PersonDto> CreateAsync(Guid archiveId, CreatePersonRequest request, CancellationToken ct = default)
    {
        var person = Person.Create(archiveId, request.DisplayName, request.IsSubject, request.GivenName, request.FamilyName, request.Nickname);
        if (!string.IsNullOrWhiteSpace(request.Biography) || !string.IsNullOrWhiteSpace(request.Notes))
            person.UpdateProfile(request.DisplayName, request.GivenName, request.FamilyName, request.Nickname, request.Biography, request.Notes);
        await _people.AddAsync(person, ct);
        await _people.SaveChangesAsync(ct);
        return ToDto(person);
    }

    public async Task<IReadOnlyList<PersonDto>> ListAsync(Guid archiveId, CancellationToken ct = default)
    {
        var list = await _people.ListAsync(archiveId, ct);
        return list.Select(ToDto).ToList();
    }

    public async Task<PersonDto?> GetAsync(Guid archiveId, Guid id, CancellationToken ct = default)
    {
        var person = await _people.GetByIdAsync(archiveId, id, ct);
        return person is null ? null : ToDto(person);
    }

    public async Task<PersonDto?> UpdateAsync(Guid archiveId, Guid id, UpdatePersonRequest request, CancellationToken ct = default)
    {
        var person = await _people.GetByIdAsync(archiveId, id, ct);
        if (person is null) return null;
        person.UpdateProfile(request.DisplayName, request.GivenName, request.FamilyName, request.Nickname, request.Biography, request.Notes);
        await _people.SaveChangesAsync(ct);
        return ToDto(person);
    }

    public async Task<RelationshipDto> CreateRelationshipAsync(Guid archiveId, CreateRelationshipRequest request, CancellationToken ct = default)
    {
        if (!Enum.TryParse<Domain.Enums.RelationshipType>(request.Type, true, out var type))
            throw new ArgumentException($"Unknown relationship type: {request.Type}");

        var from = await _people.GetByIdAsync(archiveId, request.FromPersonId, ct)
            ?? throw new KeyNotFoundException("From person not found.");
        var to = await _people.GetByIdAsync(archiveId, request.ToPersonId, ct)
            ?? throw new KeyNotFoundException("To person not found.");

        var rel = Relationship.Create(archiveId, from.Id, to.Id, type, request.Label);
        await _relationships.AddAsync(rel, ct);
        await _relationships.SaveChangesAsync(ct);
        return new RelationshipDto(rel.Id, rel.FromPersonId, rel.ToPersonId, rel.Type.ToString(), rel.Label);
    }

    public async Task<IReadOnlyList<RelationshipDto>> ListRelationshipsAsync(Guid archiveId, CancellationToken ct = default)
    {
        var list = await _relationships.ListAsync(archiveId, ct);
        return list.Select(r => new RelationshipDto(r.Id, r.FromPersonId, r.ToPersonId, r.Type.ToString(), r.Label)).ToList();
    }

    private static PersonDto ToDto(Person p) => new(
        p.Id, p.DisplayName, p.GivenName, p.FamilyName, p.Nickname, p.IsSubject, p.Biography,
        p.BirthDate?.ToString(), p.DeathDate?.ToString(), p.Notes);
}

public class PlaceService
{
    private readonly IPlaceRepository _places;

    public PlaceService(IPlaceRepository places) => _places = places;

    public async Task<PlaceDto> CreateAsync(Guid archiveId, CreatePlaceRequest request, CancellationToken ct = default)
    {
        var place = Place.Create(archiveId, request.Name, request.Locality, request.Region, request.Country);
        await _places.AddAsync(place, ct);
        await _places.SaveChangesAsync(ct);
        return ToDto(place);
    }

    public async Task<IReadOnlyList<PlaceDto>> ListAsync(Guid archiveId, CancellationToken ct = default)
    {
        var list = await _places.ListAsync(archiveId, ct);
        return list.Select(ToDto).ToList();
    }

    private static PlaceDto ToDto(Place p) => new(p.Id, p.Name, p.Locality, p.Region, p.Country, p.Latitude, p.Longitude);
}

public class OrganizationService
{
    private readonly IOrganizationRepository _orgs;

    public OrganizationService(IOrganizationRepository orgs) => _orgs = orgs;

    public async Task<OrganizationDto> CreateAsync(Guid archiveId, CreateOrganizationRequest request, CancellationToken ct = default)
    {
        var org = Organization.Create(archiveId, request.Name, request.Kind);
        if (!string.IsNullOrWhiteSpace(request.Description))
            org.Update(org.Name, org.Kind, request.Description, null, null);
        await _orgs.AddAsync(org, ct);
        await _orgs.SaveChangesAsync(ct);
        return new OrganizationDto(org.Id, org.Name, org.Kind, org.Description);
    }

    public async Task<IReadOnlyList<OrganizationDto>> ListAsync(Guid archiveId, CancellationToken ct = default)
    {
        var list = await _orgs.ListAsync(archiveId, ct);
        return list.Select(o => new OrganizationDto(o.Id, o.Name, o.Kind, o.Description)).ToList();
    }
}

public class LifeEventService
{
    private readonly ILifeEventRepository _events;
    private readonly KnowledgeGapService _gaps;

    public LifeEventService(ILifeEventRepository events, KnowledgeGapService gaps)
    {
        _events = events;
        _gaps = gaps;
    }

    public async Task<LifeEventDto> CreateAsync(Guid archiveId, CreateLifeEventRequest request, CancellationToken ct = default)
    {
        var when = ResolveLifeDate(request.Year, request.Month, request.Day);
        var significance = ResolveSignificance(request.Category, request.Significance);
        var ev = LifeEvent.Create(archiveId, request.Title, when, request.Summary, request.Category, significance);
        if (request.PlaceId.HasValue)
            ev.LinkPlace(request.PlaceId);
        if (request.ParticipantIds is { Count: > 0 })
        {
            foreach (var personId in request.ParticipantIds)
                ev.AddParticipant(personId);
        }
        if (request.MediaAssetIds is { Count: > 0 })
        {
            foreach (var mediaId in request.MediaAssetIds)
                ev.AttachMedia(mediaId);
        }
        await _events.AddAsync(ev, ct);
        await _events.SaveChangesAsync(ct);
        await _gaps.TryAutoResolveFromEvidenceAsync(
            archiveId,
            "AutoEvent",
            request.Title + "\n" + (request.Summary ?? string.Empty),
            ev.Id,
            ct);
        return ToDto(ev);
    }

    public async Task<LifeEventDto?> UpdateAsync(Guid archiveId, Guid eventId, UpdateLifeEventRequest request, CancellationToken ct = default)
    {
        var ev = await _events.GetByIdAsync(archiveId, eventId, ct);
        if (ev is null) return null;

        var when = ResolveLifeDate(request.Year, request.Month, request.Day);
        var significance = ResolveSignificance(request.Category ?? ev.Category, request.Significance ?? ev.Significance);
        ev.Update(request.Title, request.Summary, ev.DetailedNarrative, when, request.Category ?? ev.Category, significance);
        await _events.SaveChangesAsync(ct);
        return ToDto(ev);
    }

    public async Task<bool> DeleteAsync(Guid archiveId, Guid eventId, CancellationToken ct = default)
    {
        var ev = await _events.GetByIdAsync(archiveId, eventId, ct);
        if (ev is null) return false;
        _events.Remove(ev);
        await _events.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<LifeEventDto>> ListAnchorsAsync(Guid archiveId, CancellationToken ct = default)
    {
        var list = await _events.ListAnchorsAsync(archiveId, ct);
        return list.Select(ToDto).ToList();
    }

    public async Task<IReadOnlyList<LifeEventDto>> ListAsync(Guid archiveId, CancellationToken ct = default)
    {
        var list = await _events.ListAsync(archiveId, ct);
        return list.Select(ToDto).ToList();
    }

    public async Task<IReadOnlyList<TimelineItemDto>> TimelineAsync(Guid archiveId, CancellationToken ct = default)
    {
        var events = await _events.TimelineAsync(archiveId, ct);
        return events.Select(e => new TimelineItemDto(
            e.Id,
            "Event",
            e.Title,
            e.Summary,
            e.When.ToString(),
            e.When.Start?.Year,
            e.PlaceId,
            e.ParticipantIds.ToList(),
            e.MediaAssetIds.ToList())).ToList();
    }

    internal static LifeDate ResolveLifeDate(int? year, int? month, int? day)
    {
        if (year is null) return LifeDate.Unknown();
        if (month is null) return LifeDate.Year(year.Value);
        if (day is null)
            return new LifeDate(new DateOnly(year.Value, month.Value, 1), null, Domain.Enums.TemporalPrecision.Month, $"{year}-{month:D2}");
        return LifeDate.Exact(new DateOnly(year.Value, month.Value, day.Value));
    }

    private static int ResolveSignificance(string? category, int? significance)
    {
        if (significance is >= 1 and <= 10)
            return significance.Value;
        return string.Equals(category, LifeEventCategories.Anchor, StringComparison.OrdinalIgnoreCase) ? 9 : 5;
    }

    private static LifeEventDto ToDto(LifeEvent e) => new(
        e.Id, e.Title, e.Summary, e.When.ToString(), e.Category, e.Significance, e.PlaceId, e.ParticipantIds.ToList());
}

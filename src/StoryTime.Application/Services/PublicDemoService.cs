using StoryTime.Application.DTOs;
using StoryTime.Domain.Repositories;

namespace StoryTime.Application.Services;

/// <summary>
/// Read-only access to the fictional public sample archive (Ada).
/// Mutating APIs never resolve this archive for guests or signed-in users.
/// </summary>
public class PublicDemoService
{
    public const string ArchiveIdSettingKey = "Demo.PublicArchiveId";
    public const string SubjectName = "Ada Whitfield";
    public const string ArchiveDisplayName = "Ada's sample archive";

    private readonly ISystemSettingRepository _settings;
    private readonly IArchiveRepository _archives;
    private readonly IMemoryRepository _memories;
    private readonly IPersonRepository _people;
    private readonly INarrativeRepository _narratives;

    public PublicDemoService(
        ISystemSettingRepository settings,
        IArchiveRepository archives,
        IMemoryRepository memories,
        IPersonRepository people,
        INarrativeRepository narratives)
    {
        _settings = settings;
        _archives = archives;
        _memories = memories;
        _people = people;
        _narratives = narratives;
    }

    public async Task<Guid?> ResolveArchiveIdAsync(CancellationToken ct = default)
    {
        var setting = await _settings.GetByKeyAsync(ArchiveIdSettingKey, ct);
        if (setting is null) return null;
        var raw = setting.ValueJson.Trim().Trim('"');
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    public async Task<bool> IsPublicDemoArchiveAsync(Guid archiveId, CancellationToken ct = default)
    {
        var id = await ResolveArchiveIdAsync(ct);
        return id is Guid demoId && demoId == archiveId;
    }

    public async Task<PublicDemoOverviewDto?> GetOverviewAsync(CancellationToken ct = default)
    {
        var archiveId = await ResolveArchiveIdAsync(ct);
        if (archiveId is null) return null;

        var archive = await _archives.GetByIdAsync(archiveId.Value, ct);
        if (archive is null) return null;

        var memories = (await _memories.ListAsync(archiveId.Value, ct))
            .OrderBy(m => m.CreatedAt)
            .Select(ToMemoryDto)
            .ToList();
        var people = (await _people.ListAsync(archiveId.Value, ct))
            .Select(ToPersonDto)
            .ToList();
        var narratives = (await _narratives.ListAsync(archiveId.Value, ct))
            .Select(ToNarrativeDto)
            .ToList();

        return new PublicDemoOverviewDto(
            archive.Id,
            archive.Name,
            archive.SubjectDisplayName ?? SubjectName,
            "This is a fictional sample archive — not a real person's data.",
            memories,
            people,
            narratives);
    }

    public async Task<IReadOnlyList<MemoryDto>> ListMemoriesAsync(CancellationToken ct = default)
    {
        var archiveId = await ResolveArchiveIdAsync(ct);
        if (archiveId is null) return [];
        var list = await _memories.ListAsync(archiveId.Value, ct);
        return list.OrderBy(m => m.CreatedAt).Select(ToMemoryDto).ToList();
    }

    public async Task<MemoryDto?> GetMemoryAsync(Guid id, CancellationToken ct = default)
    {
        var archiveId = await ResolveArchiveIdAsync(ct);
        if (archiveId is null) return null;
        var memory = await _memories.GetByIdAsync(archiveId.Value, id, ct);
        return memory is null ? null : ToMemoryDto(memory);
    }

    public async Task<IReadOnlyList<PersonDto>> ListPeopleAsync(CancellationToken ct = default)
    {
        var archiveId = await ResolveArchiveIdAsync(ct);
        if (archiveId is null) return [];
        var list = await _people.ListAsync(archiveId.Value, ct);
        return list.Select(ToPersonDto).ToList();
    }

    public async Task<IReadOnlyList<NarrativeDto>> ListNarrativesAsync(CancellationToken ct = default)
    {
        var archiveId = await ResolveArchiveIdAsync(ct);
        if (archiveId is null) return [];
        var list = await _narratives.ListAsync(archiveId.Value, ct);
        return list.Select(ToNarrativeDto).ToList();
    }

    public async Task<NarrativeDto?> GetNarrativeAsync(Guid id, CancellationToken ct = default)
    {
        var archiveId = await ResolveArchiveIdAsync(ct);
        if (archiveId is null) return null;
        var narrative = await _narratives.GetByIdAsync(archiveId.Value, id, ct);
        return narrative is null ? null : ToNarrativeDto(narrative);
    }

    private static MemoryDto ToMemoryDto(Domain.Entities.Memory m) =>
        new(m.Id, m.Title, m.Content, m.EmotionalTone, m.RememberedPeriod?.ToString(), m.CreatedAt);

    private static PersonDto ToPersonDto(Domain.Entities.Person p) =>
        new(p.Id, p.DisplayName, p.GivenName, p.FamilyName, p.Nickname, p.IsSubject, p.Biography, p.BirthDate?.ToString(), p.DeathDate?.ToString());

    private static NarrativeDto ToNarrativeDto(Domain.Entities.Narrative n) =>
        new(n.Id, n.Kind.ToString(), n.Title, n.Content, n.Status, n.Audience);
}

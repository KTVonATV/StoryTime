using StoryTime.Application.DTOs;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;

namespace StoryTime.Application.Services;

public class ArchiveService
{
    private readonly IArchiveRepository _archives;
    private readonly IPersonRepository _people;

    public ArchiveService(IArchiveRepository archives, IPersonRepository people)
    {
        _archives = archives;
        _people = people;
    }

    public async Task<ArchiveDto> CreateAsync(string ownerUserId, CreateArchiveRequest request, CancellationToken ct = default)
    {
        var existingPersonal = await _archives.GetPersonalForOwnerAsync(ownerUserId, ct);
        if (existingPersonal is not null)
            throw new InvalidOperationException("Each account may only have one personal archive. Create a family archive instead.");

        var archive = Archive.Create(request.Name, ownerUserId, request.SubjectDisplayName, kind: ArchiveKind.Personal);
        await _archives.AddAsync(archive, ct);

        var subjectName = string.IsNullOrWhiteSpace(request.SubjectDisplayName) ? request.Name : request.SubjectDisplayName.Trim();
        var subject = Person.Create(archive.Id, subjectName, isSubject: true);
        await _people.AddAsync(subject, ct);
        await _archives.SaveChangesAsync(ct);

        return ToDto(archive);
    }

    public async Task<IReadOnlyList<ArchiveDto>> ListForOwnerAsync(string ownerUserId, CancellationToken ct = default)
    {
        var list = await _archives.ListAccessibleAsync(ownerUserId, ct);
        return list.Select(ToDto).ToList();
    }

    public async Task<ArchiveDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        var archive = await _archives.GetByIdAsync(id, ct);
        return archive is null ? null : ToDto(archive);
    }

    public async Task<ArchiveDto?> UpdateSettingsAsync(Guid id, UpdateArchiveSettingsRequest request, CancellationToken ct = default)
    {
        var archive = await _archives.GetByIdAsync(id, ct);
        if (archive is null) return null;
        if (!string.IsNullOrWhiteSpace(request.Name))
            archive.Rename(request.Name);
        if (request.SubjectDisplayName is not null)
            archive.SetSubject(request.SubjectDisplayName);
        if (request.TimeZoneId is not null)
            archive.SetTimeZone(request.TimeZoneId);
        await _archives.SaveChangesAsync(ct);
        return ToDto(archive);
    }

    private static ArchiveDto ToDto(Archive a) =>
        new(a.Id, a.Name, a.SubjectDisplayName, a.CreatedAt, a.Kind.ToString(), a.TimeZoneId);
}

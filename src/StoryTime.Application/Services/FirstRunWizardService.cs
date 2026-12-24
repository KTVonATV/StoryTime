using StoryTime.Application.DTOs;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Application.Services;

public class FirstRunWizardService
{
    private readonly IArchiveRepository _archives;
    private readonly IPersonRepository _people;
    private readonly IRelationshipRepository _relationships;
    private readonly IMemoryRepository _memories;
    private readonly IConversationRepository _conversations;

    public FirstRunWizardService(
        IArchiveRepository archives,
        IPersonRepository people,
        IRelationshipRepository relationships,
        IMemoryRepository memories,
        IConversationRepository conversations)
    {
        _archives = archives;
        _people = people;
        _relationships = relationships;
        _memories = memories;
        _conversations = conversations;
    }

    public async Task<FirstRunStatusDto> GetStatusAsync(Guid archiveId, CancellationToken ct = default)
    {
        var archive = await _archives.GetByIdAsync(archiveId, ct)
            ?? throw new KeyNotFoundException("Archive not found.");

        var populated = await IsPopulatedAsync(archiveId, ct);
        var people = await _people.ListAsync(archiveId, ct);
        var subject = people.FirstOrDefault(p => p.IsSubject);
        var birthYear = subject?.BirthDate?.Start?.Year;
        var chosen = FirstRunTopics.Parse(archive.FirstRunTopicKeys);
        var needed = !archive.FirstRunWizardCompleted && !populated;

        return new FirstRunStatusDto(
            Needed: needed,
            Completed: archive.FirstRunWizardCompleted,
            Populated: populated,
            SubjectName: subject?.DisplayName ?? archive.SubjectDisplayName,
            BirthYear: birthYear,
            SuggestedTopics: FirstRunTopics.Catalog
                .Select(t => new FirstRunTopicDto(t.Key, t.Label, t.Hint))
                .ToList(),
            ChosenTopics: chosen,
            InterviewPath: FirstRunTopics.InterviewPath(chosen));
    }

    public async Task<FirstRunCompleteResultDto> CompleteAsync(
        Guid archiveId,
        FirstRunCompleteRequest request,
        CancellationToken ct = default)
    {
        var archive = await _archives.GetByIdAsync(archiveId, ct)
            ?? throw new KeyNotFoundException("Archive not found.");

        var name = (request.SubjectName ?? "").Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Name is required.", nameof(request));

        var topics = FirstRunTopics.Normalize(request.Topics);
        archive.SetSubject(name);
        archive.Rename($"{name}'s Life");
        archive.CompleteFirstRun(topics);

        var people = (await _people.ListAsync(archiveId, ct)).ToList();
        var subjectId = people.FirstOrDefault(p => p.IsSubject)?.Id;
        var subject = subjectId is Guid sid
            ? await _people.GetByIdAsync(archiveId, sid, ct)
            : null;
        var archiveForNote = DescribeArchiveFor(request.ArchiveFor);
        if (subject is null)
        {
            subject = Person.Create(archiveId, name, isSubject: true);
            if (archiveForNote is not null)
                subject.UpdateProfile(name, null, null, null, null, archiveForNote);
            await _people.AddAsync(subject, ct);
            people.Add(subject);
        }
        else
        {
            var notes = archiveForNote ?? subject.Notes;
            subject.UpdateProfile(name, subject.GivenName, subject.FamilyName, subject.Nickname, subject.Biography, notes);
        }

        if (request.BirthYear is int year && year >= 1880 && year <= DateTime.UtcNow.Year)
            subject.SetBirthDate(LifeDate.Year(year));

        var family = (request.Family ?? [])
            .Where(m => !string.IsNullOrWhiteSpace(m.Name))
            .Take(8)
            .ToList();
        foreach (var member in family)
        {
            var display = member.Name.Trim();
            if (string.Equals(display, name, StringComparison.OrdinalIgnoreCase))
                continue;
            var existing = people.FirstOrDefault(p =>
                string.Equals(p.DisplayName, display, StringComparison.OrdinalIgnoreCase));
            Person person;
            if (existing is null)
            {
                person = Person.Create(archiveId, display);
                if (!string.IsNullOrWhiteSpace(member.Relation))
                    person.UpdateProfile(display, null, null, null, null, member.Relation.Trim());
                await _people.AddAsync(person, ct);
                people = [.. people, person];
            }
            else
            {
                person = existing;
            }

            if (TryMapRelation(member.Relation, out var type)
                && subject is not null
                && person.Id != subject.Id)
            {
                var rels = await _relationships.ListAsync(archiveId, ct);
                var already = rels.Any(r =>
                    r.FromPersonId == subject.Id && r.ToPersonId == person.Id);
                if (!already)
                    await _relationships.AddAsync(
                        Relationship.Create(archiveId, subject.Id, person.Id, type, member.Relation?.Trim()),
                        ct);
            }
        }

        await _archives.SaveChangesAsync(ct);
        return new FirstRunCompleteResultDto(
            true,
            FirstRunTopics.InterviewPath(topics),
            topics,
            FirstRunTopics.RecordNudge);
    }

    public async Task<FirstRunCompleteResultDto> SkipAsync(Guid archiveId, CancellationToken ct = default)
    {
        var archive = await _archives.GetByIdAsync(archiveId, ct)
            ?? throw new KeyNotFoundException("Archive not found.");
        archive.CompleteFirstRun();
        await _archives.SaveChangesAsync(ct);
        return new FirstRunCompleteResultDto(
            true,
            "/interview?start=true",
            [],
            FirstRunTopics.RecordNudge);
    }

    private async Task<bool> IsPopulatedAsync(Guid archiveId, CancellationToken ct)
    {
        var memories = await _memories.ListAsync(archiveId, ct);
        if (memories.Count > 0) return true;
        var conversations = await _conversations.ListAsync(archiveId, ct);
        return conversations.Any(c =>
            c.Turns.Any(t => t.Role.Equals("user", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Persists the wizard "who is this archive for?" chip as subject notes (#26).
    /// Unknown values are ignored — do not invent free-form product fields.
    /// </summary>
    internal static string? DescribeArchiveFor(string? archiveFor) =>
        (archiveFor ?? "").Trim().ToLowerInvariant() switch
        {
            "me" => "Archive is for the account holder.",
            "parent" => "Archive is for a parent.",
            "someone" => "Archive is for someone else.",
            _ => null
        };

    internal static bool TryMapRelation(string? relation, out RelationshipType type)
    {
        type = RelationshipType.Other;
        if (string.IsNullOrWhiteSpace(relation)) return false;
        var t = relation.Trim().ToLowerInvariant();
        type = t switch
        {
            "parent" or "mom" or "dad" or "mother" or "father" => RelationshipType.Parent,
            "child" or "son" or "daughter" => RelationshipType.Child,
            "spouse" or "husband" or "wife" => RelationshipType.Spouse,
            "partner" => RelationshipType.Partner,
            "sibling" or "brother" or "sister" => RelationshipType.Sibling,
            "friend" => RelationshipType.Friend,
            "relative" => RelationshipType.Relative,
            _ => RelationshipType.Other
        };
        return true;
    }
}

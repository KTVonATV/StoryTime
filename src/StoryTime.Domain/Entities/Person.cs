using StoryTime.Domain.Common;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Domain.Entities;

public class Person : Entity, IArchiveScoped
{
    public Guid ArchiveId { get; private set; }
    public string DisplayName { get; private set; } = string.Empty;
    public string? GivenName { get; private set; }
    public string? FamilyName { get; private set; }
    public string? Nickname { get; private set; }
    public string? Biography { get; private set; }
    public bool IsSubject { get; private set; }
    public LifeDate? BirthDate { get; private set; }
    public LifeDate? DeathDate { get; private set; }
    public string? Notes { get; private set; }
    /// <summary>Linked StoryTime user account when this person is also a family member.</summary>
    public string? LinkedUserId { get; private set; }

    public List<string> Aliases { get; private set; } = [];

    private Person() { }

    public static Person Create(
        Guid archiveId,
        string displayName,
        bool isSubject = false,
        string? givenName = null,
        string? familyName = null,
        string? nickname = null)
    {
        if (archiveId == Guid.Empty)
            throw new ArgumentException("Archive is required.", nameof(archiveId));
        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("Display name is required.", nameof(displayName));

        return new Person
        {
            ArchiveId = archiveId,
            DisplayName = displayName.Trim(),
            IsSubject = isSubject,
            GivenName = givenName?.Trim(),
            FamilyName = familyName?.Trim(),
            Nickname = nickname?.Trim()
        };
    }

    public void UpdateProfile(string displayName, string? givenName, string? familyName, string? nickname, string? biography, string? notes)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("Display name is required.", nameof(displayName));

        DisplayName = displayName.Trim();
        GivenName = givenName?.Trim();
        FamilyName = familyName?.Trim();
        Nickname = nickname?.Trim();
        Biography = biography?.Trim();
        Notes = notes?.Trim();
        Touch();
    }

    public void SetBirthDate(LifeDate? birthDate)
    {
        BirthDate = birthDate;
        Touch();
    }

    public void SetDeathDate(LifeDate? deathDate)
    {
        DeathDate = deathDate;
        Touch();
    }

    public void AddAlias(string alias)
    {
        if (string.IsNullOrWhiteSpace(alias)) return;
        var normalized = alias.Trim();
        if (!Aliases.Contains(normalized, StringComparer.OrdinalIgnoreCase))
        {
            Aliases.Add(normalized);
            Touch();
        }
    }

    public void LinkUser(string? userId)
    {
        LinkedUserId = string.IsNullOrWhiteSpace(userId) ? null : userId.Trim();
        Touch();
    }
}

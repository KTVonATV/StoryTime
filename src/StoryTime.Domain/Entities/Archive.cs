using StoryTime.Domain.Common;
using StoryTime.Domain.Enums;

namespace StoryTime.Domain.Entities;

/// <summary>
/// A personal life archive — the root tenant for all Life Graph data —
/// or a family archive that receives shared stories.
/// </summary>
public class Archive : Entity
{
    public string Name { get; private set; } = string.Empty;
    public string? SubjectDisplayName { get; private set; }
    public string OwnerUserId { get; private set; } = string.Empty;
    public bool IsEncryptedAtRest { get; private set; }
    public string? TimeZoneId { get; private set; }
    public ArchiveKind Kind { get; private set; } = ArchiveKind.Personal;
    public bool FirstRunWizardCompleted { get; private set; }
    public string? FirstRunTopicKeys { get; private set; }

    private Archive() { }

    public static Archive Create(
        string name,
        string ownerUserId,
        string? subjectDisplayName = null,
        string? timeZoneId = null,
        ArchiveKind kind = ArchiveKind.Personal)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Archive name is required.", nameof(name));
        if (string.IsNullOrWhiteSpace(ownerUserId))
            throw new ArgumentException("Owner is required.", nameof(ownerUserId));

        return new Archive
        {
            Name = name.Trim(),
            OwnerUserId = ownerUserId,
            SubjectDisplayName = subjectDisplayName?.Trim(),
            TimeZoneId = timeZoneId ?? "UTC",
            Kind = kind,
            IsEncryptedAtRest = false
        };
    }

    public void Rename(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Archive name is required.", nameof(name));
        Name = name.Trim();
        Touch();
    }

    public void TransferOwnership(string newOwnerUserId)
    {
        if (Kind != ArchiveKind.Family)
            throw new InvalidOperationException("Only a family archive can change owner.");
        if (string.IsNullOrWhiteSpace(newOwnerUserId))
            throw new ArgumentException("Owner is required.", nameof(newOwnerUserId));
        OwnerUserId = newOwnerUserId;
        Touch();
    }

    public void SetSubject(string? displayName)
    {
        SubjectDisplayName = displayName?.Trim();
        Touch();
    }

    public void SetTimeZone(string? timeZoneId)
    {
        TimeZoneId = string.IsNullOrWhiteSpace(timeZoneId) ? "UTC" : timeZoneId.Trim();
        Touch();
    }

    public void CompleteFirstRun(IEnumerable<string>? topicKeys = null)
    {
        FirstRunWizardCompleted = true;
        var keys = (topicKeys ?? [])
            .Select(k => k.Trim().ToLowerInvariant())
            .Where(k => k.Length > 0)
            .Distinct()
            .Take(3)
            .ToList();
        if (keys.Count > 0)
            FirstRunTopicKeys = string.Join(',', keys);
        Touch();
    }
}

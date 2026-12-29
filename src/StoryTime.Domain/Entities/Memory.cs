using StoryTime.Domain.Common;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Domain.Entities;

public class Memory : Entity, IArchiveScoped, ISoftDeletable
{
    public DateTimeOffset? DeletedAt { get; set; }
    public Guid ArchiveId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Content { get; private set; } = string.Empty;
    public LifeDate? RememberedPeriod { get; private set; }
    public string? EmotionalTone { get; private set; }
    public Guid? RelatedEventId { get; private set; }
    public Guid? SourceConversationId { get; private set; }

    public List<Guid> PersonIds { get; private set; } = [];
    public List<MemoryRecording> Recordings { get; private set; } = [];

    private Memory() { }

    public static Memory Create(Guid archiveId, string title, string content, LifeDate? period = null)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Memory title is required.", nameof(title));
        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("Memory content is required.", nameof(content));

        return new Memory
        {
            ArchiveId = archiveId,
            Title = title.Trim(),
            Content = content.Trim(),
            RememberedPeriod = period
        };
    }

    public void Update(string title, string content, LifeDate? period, string? emotionalTone)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Memory title is required.", nameof(title));
        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("Memory content is required.", nameof(content));

        Title = title.Trim();
        Content = content.Trim();
        RememberedPeriod = period;
        EmotionalTone = emotionalTone?.Trim();
        Touch();
    }

    public void LinkEvent(Guid? eventId)
    {
        RelatedEventId = eventId;
        Touch();
    }

    public void LinkConversation(Guid? conversationId)
    {
        SourceConversationId = conversationId;
        Touch();
    }

    public void AddRecordings(IEnumerable<MemoryRecording> recordings)
    {
        Recordings = [.. Recordings, .. recordings];
        Touch();
    }

    public void AddPerson(Guid personId)
    {
        if (!PersonIds.Contains(personId))
        {
            PersonIds.Add(personId);
            Touch();
        }
    }

    public void RemovePerson(Guid personId)
    {
        if (PersonIds.Remove(personId))
            Touch();
    }

    public void SetPeople(IEnumerable<Guid> personIds)
    {
        PersonIds = personIds.Distinct().ToList();
        Touch();
    }
}

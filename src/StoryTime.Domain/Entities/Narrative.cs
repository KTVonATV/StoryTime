using StoryTime.Domain.Common;
using StoryTime.Domain.Enums;

namespace StoryTime.Domain.Entities;

public class Narrative : Entity, IArchiveScoped
{
    public Guid ArchiveId { get; private set; }
    public NarrativeKind Kind { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Content { get; private set; } = string.Empty;
    public string Status { get; private set; } = "Draft";
    public string? Prompt { get; private set; }
    public string? Audience { get; private set; }

    public List<Guid> EvidenceIds { get; private set; } = [];

    private Narrative() { }

    public static Narrative Create(Guid archiveId, NarrativeKind kind, string title, string content, string? prompt = null, string? audience = null)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Title is required.", nameof(title));
        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("Content is required.", nameof(content));

        return new Narrative
        {
            ArchiveId = archiveId,
            Kind = kind,
            Title = title.Trim(),
            Content = content,
            Prompt = prompt?.Trim(),
            Audience = audience?.Trim(),
            Status = "Draft"
        };
    }

    public void Revise(string title, string content)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Title is required.", nameof(title));
        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("Content is required.", nameof(content));

        Title = title.Trim();
        Content = content;
        Touch();
    }

    public void Publish()
    {
        Status = "Published";
        Touch();
    }

    public void AttachEvidence(Guid evidenceId)
    {
        if (!EvidenceIds.Contains(evidenceId))
        {
            EvidenceIds.Add(evidenceId);
            Touch();
        }
    }
}

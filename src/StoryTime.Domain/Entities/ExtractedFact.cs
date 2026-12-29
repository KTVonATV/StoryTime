using StoryTime.Domain.Common;
using StoryTime.Domain.Enums;

namespace StoryTime.Domain.Entities;

/// <summary>
/// Extracted atomic fact awaiting or completed entity resolution into the Life Graph.
/// Claims move Shadow → Proposed → Reviewed → Promoted (or Rejected) before becoming history.
/// </summary>
public class ExtractedFact : Entity, IArchiveScoped, ISoftDeletable
{
    public DateTimeOffset? DeletedAt { get; set; }
    public Guid ArchiveId { get; private set; }
    public Guid ConversationId { get; private set; }
    public string FactType { get; private set; } = string.Empty;
    public string Statement { get; private set; } = string.Empty;
    public string? RawPayloadJson { get; private set; }
    public double Confidence { get; private set; }
    public bool IsResolved { get; private set; }
    public string? ResolvedEntityType { get; private set; }
    public Guid? ResolvedEntityId { get; private set; }
    public bool IsContradiction { get; private set; }
    public Guid? ContradictsEntityId { get; private set; }
    public ClaimReviewStatus ReviewStatus { get; private set; } = ClaimReviewStatus.Shadow;
    public DateTimeOffset? ReviewedAt { get; private set; }
    public string? ReviewNotes { get; private set; }

    private ExtractedFact() { }

    public static ExtractedFact Create(
        Guid archiveId,
        Guid conversationId,
        string factType,
        string statement,
        double confidence,
        string? rawPayloadJson = null)
    {
        if (string.IsNullOrWhiteSpace(factType))
            throw new ArgumentException("Fact type is required.", nameof(factType));
        if (string.IsNullOrWhiteSpace(statement))
            throw new ArgumentException("Statement is required.", nameof(statement));

        return new ExtractedFact
        {
            ArchiveId = archiveId,
            ConversationId = conversationId,
            FactType = factType.Trim(),
            Statement = statement.Trim(),
            Confidence = Math.Clamp(confidence, 0, 1),
            RawPayloadJson = rawPayloadJson,
            ReviewStatus = ClaimReviewStatus.Shadow
        };
    }

    public void Propose()
    {
        if (ReviewStatus is ClaimReviewStatus.Promoted or ClaimReviewStatus.Rejected)
            throw new InvalidOperationException($"Cannot propose a {ReviewStatus} claim.");
        ReviewStatus = ClaimReviewStatus.Proposed;
        Touch();
    }

    public void MarkReviewed(string? notes = null)
    {
        if (ReviewStatus is not (ClaimReviewStatus.Proposed or ClaimReviewStatus.Shadow or ClaimReviewStatus.Reviewed))
            throw new InvalidOperationException($"Cannot review a {ReviewStatus} claim.");
        ReviewStatus = ClaimReviewStatus.Reviewed;
        ReviewedAt = DateTimeOffset.UtcNow;
        ReviewNotes = notes?.Trim();
        Touch();
    }

    public void Promote(string? notes = null)
    {
        if (ReviewStatus is not ClaimReviewStatus.Reviewed)
            throw new InvalidOperationException("Only reviewed claims can be promoted.");
        ReviewStatus = ClaimReviewStatus.Promoted;
        ReviewedAt = DateTimeOffset.UtcNow;
        if (!string.IsNullOrWhiteSpace(notes))
            ReviewNotes = notes.Trim();
        Touch();
    }

    public void Reject(string? notes = null)
    {
        if (ReviewStatus is ClaimReviewStatus.Promoted)
            throw new InvalidOperationException("Promoted claims cannot be rejected.");
        ReviewStatus = ClaimReviewStatus.Rejected;
        ReviewedAt = DateTimeOffset.UtcNow;
        ReviewNotes = notes?.Trim();
        Touch();
    }

    public void Resolve(string entityType, Guid entityId)
    {
        IsResolved = true;
        ResolvedEntityType = entityType;
        ResolvedEntityId = entityId;
        if (ReviewStatus == ClaimReviewStatus.Shadow)
            ReviewStatus = ClaimReviewStatus.Proposed;
        Touch();
    }

    public void MarkContradiction(Guid contradictsEntityId)
    {
        IsContradiction = true;
        ContradictsEntityId = contradictsEntityId;
        Touch();
    }
}

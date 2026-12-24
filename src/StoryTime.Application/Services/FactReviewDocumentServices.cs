using StoryTime.Application;
using StoryTime.Application.DTOs;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;

namespace StoryTime.Application.Services;

public class FactReviewService
{
    private readonly IExtractedFactRepository _facts;
    private readonly CuriosityEngine _curiosity;
    private readonly KnowledgeGapService _gaps;

    public FactReviewService(IExtractedFactRepository facts, CuriosityEngine curiosity, KnowledgeGapService gaps)
    {
        _facts = facts;
        _curiosity = curiosity;
        _gaps = gaps;
    }

    public async Task<IReadOnlyList<ExtractedFactDto>> ListAsync(Guid archiveId, string? status = null, CancellationToken ct = default)
    {
        var list = await _facts.ListByArchiveAsync(archiveId, ct);
        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<ClaimReviewStatus>(status, true, out var parsed))
            list = list.Where(f => f.ReviewStatus == parsed).ToList();
        list = list.Where(f =>
            f.ReviewStatus is ClaimReviewStatus.Promoted or ClaimReviewStatus.Rejected or ClaimReviewStatus.Reviewed
            || ExtractedFactQuality.IsUseful(f)).ToList();

        var open = list.Where(f => f.ReviewStatus is ClaimReviewStatus.Proposed or ClaimReviewStatus.Shadow).ToList();
        var settled = list.Where(f => f.ReviewStatus is not (ClaimReviewStatus.Proposed or ClaimReviewStatus.Shadow)).ToList();
        var uniqueOpen = open
            .GroupBy(f => ExtractedFactQuality.DedupeKey(f.FactType, f.Statement), StringComparer.Ordinal)
            .Select(g => g.OrderByDescending(f => f.Confidence).ThenByDescending(f => f.CreatedAt).First())
            .ToList();
        return settled.Concat(uniqueOpen).Select(ToDto).ToList();
    }

    public async Task<ExtractedFactDto?> ReviewAsync(Guid archiveId, Guid id, ReviewFactRequest request, CancellationToken ct = default)
    {
        var fact = await _facts.GetByIdAsync(archiveId, id, ct);
        if (fact is null) return null;

        switch (request.Action.Trim().ToLowerInvariant())
        {
            case "propose":
                fact.Propose();
                break;
            case "review":
                fact.MarkReviewed(request.Notes);
                break;
            case "promote":
                if (fact.ReviewStatus != ClaimReviewStatus.Reviewed)
                    fact.MarkReviewed(request.Notes);
                await _curiosity.EnsureFactResolvedAsync(archiveId, fact, ct);
                fact.Promote(request.Notes);
                await _gaps.TryAutoResolveFromEvidenceAsync(archiveId, "AutoClaim", fact.Statement, fact.ResolvedEntityId, ct);
                break;
            case "reject":
                fact.Reject(request.Notes);
                break;
            default:
                throw new ArgumentException("Action must be propose, review, promote, or reject.");
        }

        await _facts.SaveChangesAsync(ct);
        return ToDto(fact);
    }

    private static ExtractedFactDto ToDto(ExtractedFact f) =>
        new(f.Id, f.FactType, f.Statement, f.Confidence, f.IsResolved, f.IsContradiction, f.ReviewStatus.ToString(), f.ConversationId, f.ReviewNotes, f.ResolvedEntityType, f.ResolvedEntityId, f.ContradictsEntityId);
}

public class DocumentService
{
    private readonly IDocumentAssetRepository _documents;

    public DocumentService(IDocumentAssetRepository documents) => _documents = documents;

    public async Task<DocumentAssetDto> CreateAsync(Guid archiveId, CreateDocumentRequest request, CancellationToken ct = default)
    {
        var storageUri = StoryTime.Domain.Common.SafeUri.RequireAllowed(request.StorageUri);
        var doc = DocumentAsset.Create(archiveId, request.Title, request.Kind, request.Description, storageUri);
        doc.Link(request.RelatedEventId, request.RelatedPersonId);
        await _documents.AddAsync(doc, ct);
        await _documents.SaveChangesAsync(ct);
        return ToDto(doc);
    }

    public async Task<IReadOnlyList<DocumentAssetDto>> ListAsync(Guid archiveId, CancellationToken ct = default)
    {
        var list = await _documents.ListAsync(archiveId, ct);
        return list.Select(ToDto).ToList();
    }

    private static DocumentAssetDto ToDto(DocumentAsset d) =>
        new(d.Id, d.Title, d.Kind, d.Description, d.StorageUri, d.RelatedEventId, d.RelatedPersonId);
}

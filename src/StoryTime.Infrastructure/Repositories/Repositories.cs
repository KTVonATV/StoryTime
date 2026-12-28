using Microsoft.EntityFrameworkCore;
using StoryTime.Application;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Repositories;
using StoryTime.Infrastructure.Persistence;

namespace StoryTime.Infrastructure.Repositories;

public class PersonRepository(StoryTimeDbContext db) : IPersonRepository
{
    public Task<Person?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default) =>
        db.People.FirstOrDefaultAsync(p => p.ArchiveId == archiveId && p.Id == id, ct);

    public async Task<IReadOnlyList<Person>> ListAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.People.AsNoTracking().Where(p => p.ArchiveId == archiveId).OrderBy(p => p.DisplayName).ToListAsync(ct);

    public async Task<IReadOnlyList<Person>> SearchAsync(Guid archiveId, string query, int take, CancellationToken ct = default)
    {
        var tokens = TextSearch.Tokens(query);
        if (tokens.Count == 0 || take <= 0) return [];

        var archive = db.People.AsNoTracking().Where(p => p.ArchiveId == archiveId);
        IQueryable<Person>? hits = null;
        foreach (var token in tokens)
        {
            var pattern = TextSearch.LikePattern(token);
            var lower = token.ToLowerInvariant();
            var part = TextSearch.IsNpgsql(db)
                ? archive.Where(p =>
                    EF.Functions.ILike(p.DisplayName, pattern) ||
                    (p.Nickname != null && EF.Functions.ILike(p.Nickname, pattern)) ||
                    (p.GivenName != null && EF.Functions.ILike(p.GivenName, pattern)) ||
                    (p.FamilyName != null && EF.Functions.ILike(p.FamilyName, pattern)) ||
                    (p.Biography != null && EF.Functions.ILike(p.Biography, pattern)))
                : archive.Where(p =>
                    p.DisplayName.ToLower().Contains(lower) ||
                    (p.Nickname != null && p.Nickname.ToLower().Contains(lower)) ||
                    (p.GivenName != null && p.GivenName.ToLower().Contains(lower)) ||
                    (p.FamilyName != null && p.FamilyName.ToLower().Contains(lower)) ||
                    (p.Biography != null && p.Biography.ToLower().Contains(lower)));
            hits = hits is null ? part : hits.Union(part);
        }

        return await hits!.OrderBy(p => p.DisplayName).Take(take).ToListAsync(ct);
    }

    public Task<Person?> FindByNameAsync(Guid archiveId, string name, CancellationToken ct = default) =>
        db.People.FirstOrDefaultAsync(p => p.ArchiveId == archiveId && p.DisplayName.ToLower() == name.ToLower(), ct);

    public async Task AddAsync(Person person, CancellationToken ct = default) => await db.People.AddAsync(person, ct);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class RelationshipRepository(StoryTimeDbContext db) : IRelationshipRepository
{
    public Task<Relationship?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default) =>
        db.Relationships.FirstOrDefaultAsync(r => r.ArchiveId == archiveId && r.Id == id, ct);

    public async Task<IReadOnlyList<Relationship>> ListForPersonAsync(Guid archiveId, Guid personId, CancellationToken ct = default) =>
        await db.Relationships.AsNoTracking()
            .Where(r => r.ArchiveId == archiveId && (r.FromPersonId == personId || r.ToPersonId == personId))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Relationship>> ListAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.Relationships.AsNoTracking().Where(r => r.ArchiveId == archiveId).ToListAsync(ct);

    public async Task AddAsync(Relationship relationship, CancellationToken ct = default) => await db.Relationships.AddAsync(relationship, ct);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class PlaceRepository(StoryTimeDbContext db) : IPlaceRepository
{
    public Task<Place?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default) =>
        db.Places.FirstOrDefaultAsync(p => p.ArchiveId == archiveId && p.Id == id, ct);

    public async Task<IReadOnlyList<Place>> ListAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.Places.AsNoTracking().Where(p => p.ArchiveId == archiveId).OrderBy(p => p.Name).ToListAsync(ct);

    public async Task<IReadOnlyList<Place>> SearchAsync(Guid archiveId, string query, int take, CancellationToken ct = default)
    {
        var tokens = TextSearch.Tokens(query);
        if (tokens.Count == 0 || take <= 0) return [];

        var archive = db.Places.AsNoTracking().Where(p => p.ArchiveId == archiveId);
        IQueryable<Place>? hits = null;
        foreach (var token in tokens)
        {
            var pattern = TextSearch.LikePattern(token);
            var lower = token.ToLowerInvariant();
            var part = TextSearch.IsNpgsql(db)
                ? archive.Where(p =>
                    EF.Functions.ILike(p.Name, pattern) ||
                    (p.Locality != null && EF.Functions.ILike(p.Locality, pattern)) ||
                    (p.Region != null && EF.Functions.ILike(p.Region, pattern)) ||
                    (p.Country != null && EF.Functions.ILike(p.Country, pattern)) ||
                    (p.Description != null && EF.Functions.ILike(p.Description, pattern)))
                : archive.Where(p =>
                    p.Name.ToLower().Contains(lower) ||
                    (p.Locality != null && p.Locality.ToLower().Contains(lower)) ||
                    (p.Region != null && p.Region.ToLower().Contains(lower)) ||
                    (p.Country != null && p.Country.ToLower().Contains(lower)) ||
                    (p.Description != null && p.Description.ToLower().Contains(lower)));
            hits = hits is null ? part : hits.Union(part);
        }

        return await hits!.OrderBy(p => p.Name).Take(take).ToListAsync(ct);
    }

    public Task<Place?> FindByNameAsync(Guid archiveId, string name, CancellationToken ct = default) =>
        db.Places.FirstOrDefaultAsync(p => p.ArchiveId == archiveId && p.Name.ToLower() == name.ToLower(), ct);

    public async Task AddAsync(Place place, CancellationToken ct = default) => await db.Places.AddAsync(place, ct);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class OrganizationRepository(StoryTimeDbContext db) : IOrganizationRepository
{
    public Task<Organization?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default) =>
        db.Organizations.FirstOrDefaultAsync(o => o.ArchiveId == archiveId && o.Id == id, ct);

    public async Task<IReadOnlyList<Organization>> ListAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.Organizations.AsNoTracking().Where(o => o.ArchiveId == archiveId).OrderBy(o => o.Name).ToListAsync(ct);

    public async Task AddAsync(Organization organization, CancellationToken ct = default) => await db.Organizations.AddAsync(organization, ct);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class LifeEventRepository(StoryTimeDbContext db) : ILifeEventRepository
{
    public Task<LifeEvent?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default) =>
        db.LifeEvents.FirstOrDefaultAsync(e => e.ArchiveId == archiveId && e.Id == id, ct);

    public async Task<IReadOnlyList<LifeEvent>> ListAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.LifeEvents.AsNoTracking().Where(e => e.ArchiveId == archiveId).ToListAsync(ct);

    public async Task<IReadOnlyList<LifeEvent>> SearchAsync(Guid archiveId, string query, int take, CancellationToken ct = default)
    {
        var tokens = TextSearch.Tokens(query);
        if (tokens.Count == 0 || take <= 0) return [];

        var archive = db.LifeEvents.AsNoTracking().Where(e => e.ArchiveId == archiveId);
        IQueryable<LifeEvent>? hits = null;
        foreach (var token in tokens)
        {
            var pattern = TextSearch.LikePattern(token);
            var lower = token.ToLowerInvariant();
            var part = TextSearch.IsNpgsql(db)
                ? archive.Where(e =>
                    EF.Functions.ILike(e.Title, pattern) ||
                    (e.Summary != null && EF.Functions.ILike(e.Summary, pattern)) ||
                    (e.DetailedNarrative != null && EF.Functions.ILike(e.DetailedNarrative, pattern)) ||
                    (e.Category != null && EF.Functions.ILike(e.Category, pattern)))
                : archive.Where(e =>
                    e.Title.ToLower().Contains(lower) ||
                    (e.Summary != null && e.Summary.ToLower().Contains(lower)) ||
                    (e.DetailedNarrative != null && e.DetailedNarrative.ToLower().Contains(lower)) ||
                    (e.Category != null && e.Category.ToLower().Contains(lower)));
            hits = hits is null ? part : hits.Union(part);
        }

        return await hits!.OrderByDescending(e => e.When.Start).Take(take).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<LifeEvent>> ListAnchorsAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.LifeEvents.AsNoTracking()
            .Where(e => e.ArchiveId == archiveId && e.Category == LifeEventCategories.Anchor)
            .OrderBy(e => e.When.Start)
            .ThenBy(e => e.Title)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<LifeEvent>> ListByYearAsync(Guid archiveId, int year, CancellationToken ct = default) =>
        await db.LifeEvents.AsNoTracking()
            .Where(e => e.ArchiveId == archiveId && e.When.Start != null && e.When.Start.Value.Year == year)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<LifeEvent>> TimelineAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.LifeEvents.AsNoTracking().Where(e => e.ArchiveId == archiveId)
            .OrderBy(e => e.When.Start)
            .ThenBy(e => e.Title)
            .ToListAsync(ct);

    public async Task AddAsync(LifeEvent lifeEvent, CancellationToken ct = default) => await db.LifeEvents.AddAsync(lifeEvent, ct);
    public void Remove(LifeEvent lifeEvent) => db.LifeEvents.Remove(lifeEvent);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class BeliefRepository(StoryTimeDbContext db) : IBeliefRepository
{
    public Task<Belief?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default) =>
        db.Beliefs.FirstOrDefaultAsync(b => b.ArchiveId == archiveId && b.Id == id, ct);

    public async Task<IReadOnlyList<Belief>> ListCurrentAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.Beliefs.AsNoTracking().Where(b => b.ArchiveId == archiveId && b.IsCurrent).OrderBy(b => b.Topic).ToListAsync(ct);

    public async Task<IReadOnlyList<Belief>> ListAllAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.Beliefs.AsNoTracking().Where(b => b.ArchiveId == archiveId).OrderBy(b => b.Topic).ThenBy(b => b.Version).ToListAsync(ct);

    public async Task<IReadOnlyList<Belief>> SearchCurrentAsync(Guid archiveId, string query, int take, CancellationToken ct = default)
    {
        var tokens = TextSearch.Tokens(query);
        if (tokens.Count == 0 || take <= 0) return [];

        var archive = db.Beliefs.AsNoTracking().Where(b => b.ArchiveId == archiveId && b.IsCurrent);
        IQueryable<Belief>? hits = null;
        foreach (var token in tokens)
        {
            var pattern = TextSearch.LikePattern(token);
            var lower = token.ToLowerInvariant();
            var part = TextSearch.IsNpgsql(db)
                ? archive.Where(b =>
                    EF.Functions.ILike(b.Topic, pattern) ||
                    EF.Functions.ILike(b.Statement, pattern))
                : archive.Where(b =>
                    b.Topic.ToLower().Contains(lower) ||
                    b.Statement.ToLower().Contains(lower));
            hits = hits is null ? part : hits.Union(part);
        }

        return await hits!.OrderBy(b => b.Topic).Take(take).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Belief>> ListByTopicAsync(Guid archiveId, string topic, CancellationToken ct = default) =>
        await db.Beliefs.AsNoTracking().Where(b => b.ArchiveId == archiveId && b.Topic == topic).OrderBy(b => b.Version).ToListAsync(ct);

    public async Task AddAsync(Belief belief, CancellationToken ct = default) => await db.Beliefs.AddAsync(belief, ct);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class GoalRepository(StoryTimeDbContext db) : IGoalRepository
{
    public Task<Goal?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default) =>
        db.Goals.FirstOrDefaultAsync(g => g.ArchiveId == archiveId && g.Id == id, ct);

    public async Task<IReadOnlyList<Goal>> ListAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.Goals.AsNoTracking().Where(g => g.ArchiveId == archiveId).ToListAsync(ct);

    public async Task AddAsync(Goal goal, CancellationToken ct = default) => await db.Goals.AddAsync(goal, ct);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class MemoryRepository(StoryTimeDbContext db) : IMemoryRepository
{
    public Task<Memory?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default) =>
        db.Memories.FirstOrDefaultAsync(m => m.ArchiveId == archiveId && m.Id == id, ct);

    public Task<Memory?> FindBySourceConversationIdAsync(Guid archiveId, Guid conversationId, CancellationToken ct = default) =>
        db.Memories.FirstOrDefaultAsync(m => m.ArchiveId == archiveId && m.SourceConversationId == conversationId, ct);

    public async Task<IReadOnlyList<Memory>> ListAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.Memories.AsNoTracking().Where(m => m.ArchiveId == archiveId).OrderByDescending(m => m.CreatedAt).ToListAsync(ct);

    public async Task<IReadOnlyList<Memory>> SearchAsync(Guid archiveId, string query, int take, CancellationToken ct = default)
    {
        var tokens = TextSearch.Tokens(query);
        if (tokens.Count == 0 || take <= 0) return [];

        var archive = db.Memories.AsNoTracking().Where(m => m.ArchiveId == archiveId);
        IQueryable<Memory>? hits = null;
        foreach (var token in tokens)
        {
            var pattern = TextSearch.LikePattern(token);
            var lower = token.ToLowerInvariant();
            var part = TextSearch.IsNpgsql(db)
                ? archive.Where(m =>
                    EF.Functions.ILike(m.Title, pattern) ||
                    EF.Functions.ILike(m.Content, pattern) ||
                    (m.EmotionalTone != null && EF.Functions.ILike(m.EmotionalTone, pattern)))
                : archive.Where(m =>
                    m.Title.ToLower().Contains(lower) ||
                    m.Content.ToLower().Contains(lower) ||
                    (m.EmotionalTone != null && m.EmotionalTone.ToLower().Contains(lower)));
            hits = hits is null ? part : hits.Union(part);
        }

        return await hits!.OrderByDescending(m => m.CreatedAt).Take(take).ToListAsync(ct);
    }

    public async Task AddAsync(Memory memory, CancellationToken ct = default) => await db.Memories.AddAsync(memory, ct);
    public void Remove(Memory memory) => db.Memories.Remove(memory);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class ConversationRepository(StoryTimeDbContext db) : IConversationRepository
{
    public Task<Conversation?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default) =>
        db.Conversations.FirstOrDefaultAsync(c => c.ArchiveId == archiveId && c.Id == id, ct);

    public async Task<IReadOnlyList<Conversation>> ListAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.Conversations.AsNoTracking().Where(c => c.ArchiveId == archiveId).OrderByDescending(c => c.CreatedAt).ToListAsync(ct);

    public async Task<IReadOnlyList<Conversation>> SearchAsync(Guid archiveId, string query, int take, CancellationToken ct = default)
    {
        var tokens = TextSearch.Tokens(query);
        if (tokens.Count == 0 || take <= 0) return [];

        var archive = db.Conversations.AsNoTracking().Where(c => c.ArchiveId == archiveId);
        IQueryable<Conversation>? hits = null;
        foreach (var token in tokens)
        {
            var pattern = TextSearch.LikePattern(token);
            var lower = token.ToLowerInvariant();
            var part = TextSearch.IsNpgsql(db)
                ? archive.Where(c =>
                    EF.Functions.ILike(c.Title, pattern) ||
                    (c.Summary != null && EF.Functions.ILike(c.Summary, pattern)) ||
                    (c.Transcript != null && EF.Functions.ILike(c.Transcript, pattern)))
                : archive.Where(c =>
                    c.Title.ToLower().Contains(lower) ||
                    (c.Summary != null && c.Summary.ToLower().Contains(lower)) ||
                    (c.Transcript != null && c.Transcript.ToLower().Contains(lower)));
            hits = hits is null ? part : hits.Union(part);
        }

        return await hits!.OrderByDescending(c => c.CreatedAt).Take(take).ToListAsync(ct);
    }

    public async Task AddAsync(Conversation conversation, CancellationToken ct = default) => await db.Conversations.AddAsync(conversation, ct);

    public Task SaveChangesAsync(CancellationToken ct = default)
    {
        // JSON-converted Turns list mutations are easy for EF to miss; force write when conversation is dirty.
        foreach (var entry in db.ChangeTracker.Entries<Conversation>())
        {
            if (entry.State is EntityState.Modified or EntityState.Added)
                entry.Property(c => c.Turns).IsModified = true;
        }

        return db.SaveChangesAsync(ct);
    }
}

public class MediaAssetRepository(StoryTimeDbContext db) : IMediaAssetRepository
{
    public Task<MediaAsset?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default) =>
        db.MediaAssets.FirstOrDefaultAsync(m => m.ArchiveId == archiveId && m.Id == id, ct);

    public Task<MediaAsset?> GetByExternalIdAsync(Guid archiveId, string externalId, CancellationToken ct = default) =>
        db.MediaAssets.FirstOrDefaultAsync(m => m.ArchiveId == archiveId && m.ExternalId == externalId, ct);

    public async Task<IReadOnlyList<MediaAsset>> ListAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.MediaAssets.AsNoTracking().Where(m => m.ArchiveId == archiveId).OrderByDescending(m => m.CapturedAt).ToListAsync(ct);

    public async Task<IReadOnlyList<MediaAsset>> ListUnusedForInterviewsAsync(Guid archiveId, int take, CancellationToken ct = default) =>
        await db.MediaAssets.AsNoTracking().Where(m => m.ArchiveId == archiveId && !m.UsedInInterview)
            .OrderBy(m => m.CapturedAt)
            .Take(take)
            .ToListAsync(ct);

    public async Task AddAsync(MediaAsset asset, CancellationToken ct = default) => await db.MediaAssets.AddAsync(asset, ct);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class KnowledgeGapRepository(StoryTimeDbContext db) : IKnowledgeGapRepository
{
    public Task<KnowledgeGap?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default) =>
        db.KnowledgeGaps.FirstOrDefaultAsync(g => g.ArchiveId == archiveId && g.Id == id, ct);

    public async Task<IReadOnlyList<KnowledgeGap>> ListOpenAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.KnowledgeGaps.AsNoTracking().Where(g => g.ArchiveId == archiveId && !g.IsResolved)
            .OrderByDescending(g => g.Priority)
            .ThenByDescending(g => g.CreatedAt)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<KnowledgeGap>> ListAllAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.KnowledgeGaps.AsNoTracking().Where(g => g.ArchiveId == archiveId).OrderBy(g => g.CreatedAt).ToListAsync(ct);

    public async Task<IReadOnlyList<KnowledgeGap>> ListResolvedAsync(Guid archiveId, int take = 20, CancellationToken ct = default) =>
        await db.KnowledgeGaps.AsNoTracking()
            .Where(g => g.ArchiveId == archiveId && g.IsResolved)
            .OrderByDescending(g => g.ResolvedAt ?? g.UpdatedAt)
            .Take(take)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<KnowledgeGap>> ListDueRemindersAsync(Guid archiveId, DateTimeOffset now, CancellationToken ct = default) =>
        await db.KnowledgeGaps
            .Where(g => g.ArchiveId == archiveId
                && !g.IsResolved
                && g.ReminderAt != null
                && g.ReminderAt <= now
                && g.ReminderNotifiedAt == null)
            .OrderBy(g => g.ReminderAt)
            .ToListAsync(ct);

    public async Task AddAsync(KnowledgeGap gap, CancellationToken ct = default) => await db.KnowledgeGaps.AddAsync(gap, ct);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class EvidenceRepository(StoryTimeDbContext db) : IEvidenceRepository
{
    public async Task<IReadOnlyList<Evidence>> ListForTargetAsync(Guid archiveId, string targetType, Guid targetId, CancellationToken ct = default) =>
        await db.Evidence.AsNoTracking()
            .Where(e => e.ArchiveId == archiveId && e.TargetEntityType == targetType && e.TargetEntityId == targetId)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Evidence>> ListByArchiveAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.Evidence.AsNoTracking().Where(e => e.ArchiveId == archiveId).OrderByDescending(e => e.CreatedAt).ToListAsync(ct);

    public async Task AddAsync(Evidence evidence, CancellationToken ct = default) => await db.Evidence.AddAsync(evidence, ct);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class NarrativeRepository(StoryTimeDbContext db) : INarrativeRepository
{
    public Task<Narrative?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default) =>
        db.Narratives.FirstOrDefaultAsync(n => n.ArchiveId == archiveId && n.Id == id, ct);

    public async Task<IReadOnlyList<Narrative>> ListAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.Narratives.AsNoTracking().Where(n => n.ArchiveId == archiveId).OrderByDescending(n => n.CreatedAt).ToListAsync(ct);

    public async Task<IReadOnlyList<Narrative>> SearchAsync(Guid archiveId, string query, int take, CancellationToken ct = default)
    {
        var tokens = TextSearch.Tokens(query);
        if (tokens.Count == 0 || take <= 0) return [];

        var archive = db.Narratives.AsNoTracking().Where(n => n.ArchiveId == archiveId);
        IQueryable<Narrative>? hits = null;
        foreach (var token in tokens)
        {
            var pattern = TextSearch.LikePattern(token);
            var lower = token.ToLowerInvariant();
            var part = TextSearch.IsNpgsql(db)
                ? archive.Where(n =>
                    EF.Functions.ILike(n.Title, pattern) ||
                    EF.Functions.ILike(n.Content, pattern) ||
                    (n.Audience != null && EF.Functions.ILike(n.Audience, pattern)))
                : archive.Where(n =>
                    n.Title.ToLower().Contains(lower) ||
                    n.Content.ToLower().Contains(lower) ||
                    (n.Audience != null && n.Audience.ToLower().Contains(lower)));
            hits = hits is null ? part : hits.Union(part);
        }

        return await hits!.OrderByDescending(n => n.CreatedAt).Take(take).ToListAsync(ct);
    }

    public async Task AddAsync(Narrative narrative, CancellationToken ct = default) => await db.Narratives.AddAsync(narrative, ct);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class ExtractedFactRepository(StoryTimeDbContext db) : IExtractedFactRepository
{
    public Task<ExtractedFact?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default) =>
        db.ExtractedFacts.FirstOrDefaultAsync(f => f.ArchiveId == archiveId && f.Id == id, ct);

    public async Task<IReadOnlyList<ExtractedFact>> ListForConversationAsync(Guid archiveId, Guid conversationId, CancellationToken ct = default) =>
        await db.ExtractedFacts.AsNoTracking()
            .Where(f => f.ArchiveId == archiveId && f.ConversationId == conversationId)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<ExtractedFact>> ListByArchiveAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.ExtractedFacts.AsNoTracking().Where(f => f.ArchiveId == archiveId).OrderByDescending(f => f.CreatedAt).ToListAsync(ct);

    public async Task AddAsync(ExtractedFact fact, CancellationToken ct = default) => await db.ExtractedFacts.AddAsync(fact, ct);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class DocumentAssetRepository(StoryTimeDbContext db) : IDocumentAssetRepository
{
    public Task<DocumentAsset?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default) =>
        db.DocumentAssets.FirstOrDefaultAsync(d => d.ArchiveId == archiveId && d.Id == id, ct);

    public async Task<IReadOnlyList<DocumentAsset>> ListAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.DocumentAssets.AsNoTracking().Where(d => d.ArchiveId == archiveId).OrderByDescending(d => d.CreatedAt).ToListAsync(ct);

    public async Task AddAsync(DocumentAsset document, CancellationToken ct = default) => await db.DocumentAssets.AddAsync(document, ct);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class CoverageSnapshotRepository(StoryTimeDbContext db) : ICoverageSnapshotRepository
{
    public Task<CoverageSnapshot?> GetLatestAsync(Guid archiveId, CancellationToken ct = default) =>
        db.CoverageSnapshots.AsNoTracking()
            .Where(c => c.ArchiveId == archiveId)
            .OrderByDescending(c => c.CreatedAt)
            .FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<CoverageSnapshot>> ListAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.CoverageSnapshots.AsNoTracking().Where(c => c.ArchiveId == archiveId).OrderBy(c => c.CreatedAt).ToListAsync(ct);

    public async Task AddAsync(CoverageSnapshot snapshot, CancellationToken ct = default) => await db.CoverageSnapshots.AddAsync(snapshot, ct);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

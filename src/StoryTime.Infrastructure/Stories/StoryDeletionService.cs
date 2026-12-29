using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StoryTime.Application.DTOs;
using StoryTime.Domain.Common;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Services;
using StoryTime.Infrastructure.Auth;
using StoryTime.Infrastructure.Persistence;

namespace StoryTime.Infrastructure.Stories;

/// <summary>
/// Deletes one story. It is hidden at once, together with its audio, its family shares and the claims drawn
/// from it, held as long as a deleted account is, and then removed for good.
/// A finished interview goes with the last story that came from it, because its transcript holds the same words.
/// Photos, people, places, beliefs, timeline events and saved narratives are records of their own and stay.
/// </summary>
public class StoryDeletionService(
    StoryTimeDbContext db,
    IRecordingStore recordings,
    IServiceScopeFactory scopes,
    ILogger<StoryDeletionService> logger)
{
    public static TimeSpan HoldPeriod => AccountDeletionService.HoldPeriod;

    /// <summary>Null when there is no such story.</summary>
    public async Task<DeletedStoryDto?> DeleteAsync(Guid archiveId, Guid memoryId, CancellationToken ct = default)
    {
        var memory = await db.Memories.FirstOrDefaultAsync(m => m.ArchiveId == archiveId && m.Id == memoryId, ct);
        if (memory is null) return null;

        memory.DeletedAt = DateTimeOffset.UtcNow;
        await HideOrShowRelatedAsync(memory, ct);
        await db.SaveChangesAsync(ct);
        return ToDto(memory);
    }

    /// <summary>False when the story is not among the deleted ones, or its hold has passed.</summary>
    public async Task<bool> RestoreAsync(Guid archiveId, Guid memoryId, CancellationToken ct = default)
    {
        var cutoff = DateTimeOffset.UtcNow - HoldPeriod;
        var memory = await db.Memories.IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.ArchiveId == archiveId && m.Id == memoryId && m.DeletedAt > cutoff, ct);
        if (memory is null) return false;

        memory.DeletedAt = null;
        await HideOrShowRelatedAsync(memory, ct);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<IReadOnlyList<DeletedStoryDto>> ListAsync(Guid archiveId, CancellationToken ct = default)
    {
        var cutoff = DateTimeOffset.UtcNow - HoldPeriod;
        return (await db.Memories.IgnoreQueryFilters().AsNoTracking()
                .Where(m => m.ArchiveId == archiveId && m.DeletedAt > cutoff)
                .OrderByDescending(m => m.DeletedAt)
                .ToListAsync(ct))
            .Select(ToDto)
            .ToList();
    }

    /// <summary>Permanently removes every story whose hold has passed. Returns how many were removed.</summary>
    public async Task<int> PurgeDueAsync(CancellationToken ct = default)
    {
        var cutoff = DateTimeOffset.UtcNow - HoldPeriod;
        var due = await db.Memories.IgnoreQueryFilters().AsNoTracking()
            .Where(m => m.DeletedAt <= cutoff)
            .Select(m => m.Id)
            .ToListAsync(ct);

        var removed = 0;
        foreach (var memoryId in due)
        {
            try
            {
                // A scope each, so one story that fails leaves nothing half-done in the next one's context.
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<StoryDeletionService>().PurgeAsync(memoryId, cutoff, ct);
                removed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Could not permanently delete story {MemoryId}. It will be tried again.", memoryId);
            }
        }

        return removed;
    }

    private async Task PurgeAsync(Guid memoryId, DateTimeOffset cutoff, CancellationToken ct)
    {
        var memory = await db.Memories.IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.Id == memoryId && m.DeletedAt <= cutoff, ct);
        if (memory is null) return;

        var related = await LoadRelatedAsync(memory, ct);
        // The interview waits for the last of its stories, which may still be restored.
        var conversation = related.Conversation is { DeletedAt: not null } && related.OtherStories.Count == 0
            ? related.Conversation
            : null;
        var facts = related.Facts.Where(f => conversation is not null || CameFrom(f, memory.Id)).ToList();
        var factIds = facts.Select(f => f.Id).ToHashSet();

        db.StoryShares.RemoveRange(related.Shares);
        db.Evidence.RemoveRange(related.Evidence.Where(e =>
            RepeatsStory(e, memory.Id)
            || (e.SourceId is Guid source && (factIds.Contains(source) || source == conversation?.Id))));
        db.ExtractedFacts.RemoveRange(facts);
        if (conversation is not null)
            db.Conversations.Remove(conversation);
        db.Memories.Remove(memory);

        // Files first: if this or the save below fails, the story is still due and the next run repeats both.
        foreach (var recording in memory.Recordings)
            recordings.Delete(recording.StorageKey);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Story {MemoryId} was permanently deleted.", memoryId);
    }

    /// <summary>Brings everything that belongs to the story in line with whether it, and its siblings, are deleted.</summary>
    private async Task HideOrShowRelatedAsync(Memory memory, CancellationToken ct)
    {
        var related = await LoadRelatedAsync(memory, ct);
        var deletedAt = memory.DeletedAt ?? DateTimeOffset.UtcNow;
        var deletedStories = related.OtherStories.Append(memory).Where(m => m.DeletedAt is not null).Select(m => m.Id).ToHashSet();

        void Set(ISoftDeletable row, bool hidden) => row.DeletedAt = hidden ? row.DeletedAt ?? deletedAt : null;

        var conversation = related.Conversation;
        if (conversation is not null)
            Set(conversation, conversation.Status is InterviewStatus.Completed or InterviewStatus.Abandoned
                && memory.DeletedAt is not null
                && related.OtherStories.All(m => m.DeletedAt is not null));

        foreach (var share in related.Shares)
            Set(share, memory.DeletedAt is not null);

        foreach (var fact in related.Facts)
            Set(fact, (conversation?.DeletedAt is not null && fact.ConversationId == conversation.Id)
                || deletedStories.Any(id => CameFrom(fact, id)));

        var hiddenSources = related.Facts.Where(f => f.DeletedAt is not null).Select(f => f.Id).ToHashSet();
        if (conversation?.DeletedAt is not null)
            hiddenSources.Add(conversation.Id);
        foreach (var evidence in related.Evidence)
            Set(evidence, deletedStories.Any(id => RepeatsStory(evidence, id))
                || (evidence.SourceId is Guid source && hiddenSources.Contains(source)));
    }

    private sealed record Related(
        Conversation? Conversation,
        List<Memory> OtherStories,
        List<ExtractedFact> Facts,
        List<Evidence> Evidence,
        List<StoryShare> Shares);

    private async Task<Related> LoadRelatedAsync(Memory memory, CancellationToken ct)
    {
        var archiveId = memory.ArchiveId;
        var conversationId = memory.SourceConversationId;
        var conversation = conversationId is null
            ? null
            : await db.Conversations.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.ArchiveId == archiveId && c.Id == conversationId, ct);
        var others = conversationId is null
            ? []
            : await db.Memories.IgnoreQueryFilters()
                .Where(m => m.ArchiveId == archiveId && m.SourceConversationId == conversationId && m.Id != memory.Id)
                .ToListAsync(ct);
        var facts = await db.ExtractedFacts.IgnoreQueryFilters()
            .Where(f => f.ArchiveId == archiveId
                && ((conversationId != null && f.ConversationId == conversationId)
                    || (f.ResolvedEntityType == nameof(Memory) && f.ResolvedEntityId == memory.Id)))
            .ToListAsync(ct);

        var storyIds = others.Select(m => m.Id).Append(memory.Id).ToList();
        var sourceIds = facts.Select(f => f.Id).Concat(storyIds).ToList();
        if (conversationId is Guid id) sourceIds.Add(id);
        var evidence = await db.Evidence.IgnoreQueryFilters()
            .Where(e => e.ArchiveId == archiveId
                && ((e.TargetEntityType == nameof(Memory) && storyIds.Contains(e.TargetEntityId))
                    || (e.SourceId != null && sourceIds.Contains(e.SourceId.Value))))
            .ToListAsync(ct);

        // The type is stored as the caller wrote it, so "memory" counts too.
        var shares = await db.StoryShares.IgnoreQueryFilters()
            .Where(s => s.SourceArchiveId == archiveId && s.SourceEntityId == memory.Id && s.SourceEntityType.ToLower() == "memory")
            .ToListAsync(ct);

        return new Related(conversation, others, facts, evidence, shares);
    }

    private static bool CameFrom(ExtractedFact fact, Guid memoryId) =>
        fact.ResolvedEntityType == nameof(Memory) && fact.ResolvedEntityId == memoryId;

    private static bool RepeatsStory(Evidence evidence, Guid memoryId) =>
        evidence.SourceId == memoryId // A narrative or retelling that quotes the story.
        || (evidence.TargetEntityType == nameof(Memory) && evidence.TargetEntityId == memoryId);

    private static DeletedStoryDto ToDto(Memory m) => new(m.Id, m.Title, m.DeletedAt!.Value + HoldPeriod);
}

using Microsoft.Extensions.Logging;
using StoryTime.Application.DTOs;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.Services;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Application.Services;

/// <summary>
/// Closes the talk → Memories loop: complete a session, keep a Memory, return the card payload.
/// </summary>
public class SessionStoryService
{
    private readonly IConversationRepository _conversations;
    private readonly IMemoryRepository _memories;
    private readonly IPersonRepository _people;
    private readonly IEvidenceRepository _evidence;
    private readonly CuriosityEngine _curiosity;
    private readonly KnowledgeGapService _gaps;
    private readonly ILogger<SessionStoryService> _logger;

    public SessionStoryService(
        IConversationRepository conversations,
        IMemoryRepository memories,
        IPersonRepository people,
        IEvidenceRepository evidence,
        CuriosityEngine curiosity,
        KnowledgeGapService gaps,
        ILogger<SessionStoryService> logger)
    {
        _conversations = conversations;
        _memories = memories;
        _people = people;
        _evidence = evidence;
        _curiosity = curiosity;
        _gaps = gaps;
        _logger = logger;
    }

    public async Task<SaveSessionStoryResult?> SaveAsync(
        Guid archiveId,
        Guid conversationId,
        bool force = false,
        CancellationToken ct = default)
    {
        var conversation = await _conversations.GetByIdAsync(archiveId, conversationId, ct);
        if (conversation is null) return null;

        var worth = SessionStory.IsWorthSaving(conversation);
        if (!worth && !force)
            return new SaveSessionStoryResult(false, false, null);

        if (conversation.Status is not InterviewStatus.Completed)
        {
            conversation.Complete();
            await _conversations.SaveChangesAsync(ct);
        }

        // Return the card payload as soon as the Memory lands. Curiosity extraction and
        // gap resolve run via EnrichSavedStoryAsync so Blazor never waits on a slow LLM
        // before painting "Your story is saved" (QA: Archive entry with no end card).
        var story = await EnsureMemoryAsync(archiveId, conversation, facts: [], ct);
        return new SaveSessionStoryResult(true, worth, story);
    }

    /// <summary>
    /// Best-effort enrichment after <see cref="SaveAsync"/> already returned the end-card payload.
    /// Safe to call from a background scope; never blocks the save-story HTTP response.
    /// </summary>
    public async Task EnrichSavedStoryAsync(
        Guid archiveId,
        Guid conversationId,
        CancellationToken ct = default)
    {
        var conversation = await _conversations.GetByIdAsync(archiveId, conversationId, ct);
        if (conversation is null) return;

        SavedStoryDto? story = null;
        try
        {
            using var extractCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            extractCts.CancelAfter(TimeSpan.FromSeconds(20));
            var processed = await _curiosity.ProcessInterviewAsync(archiveId, conversationId, extractCts.Token);
            if (processed.Facts.Count > 0)
                story = await EnsureMemoryAsync(archiveId, conversation, processed.Facts, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning("Interview extraction timed out after save; story is already in Memories.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Interview extraction failed; still keeping the story in Memories.");
        }

        story ??= await EnsureMemoryAsync(archiveId, conversation, facts: [], ct);
        try
        {
            await _gaps.TryAutoResolveFromConversationAsync(
                archiveId,
                conversation.KnowledgeGapId,
                story.Title ?? conversation.Title,
                ct);
            if (conversation.KnowledgeGapId is null)
                await _gaps.TryAutoResolveFromEvidenceAsync(
                    archiveId, "AutoMemory", story.Title + "\n" + story.Content, ct: ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Coverage auto-resolve after save failed.");
        }
    }

    async Task<SavedStoryDto> EnsureMemoryAsync(
        Guid archiveId,
        Conversation conversation,
        IReadOnlyList<ExtractedFactDto> facts,
        CancellationToken ct)
    {
        var existing = await _memories.FindBySourceConversationIdAsync(archiveId, conversation.Id, ct);
        var content = SessionStory.StoryContent(conversation);
        if (string.IsNullOrWhiteSpace(content))
            content = SessionStory.StubContent;
        var title = SessionStory.SuggestTitle(conversation);
        var year = SessionStory.DetectYear(content)
            ?? facts.Select(f => SessionStory.DetectYear(f.Statement)).FirstOrDefault(y => y is not null);
        var period = year is int y ? LifeDate.Year(y) : existing?.RememberedPeriod;

        Memory memory;
        if (existing is null)
        {
            memory = Memory.Create(archiveId, title, content, period);
            memory.LinkConversation(conversation.Id);
            await _memories.AddAsync(memory, ct);
            await _evidence.AddAsync(
                Evidence.Create(archiveId, nameof(Memory), memory.Id, "Interview", content, confidence: 0.8),
                ct);
        }
        else
        {
            memory = existing;
            if (string.IsNullOrWhiteSpace(memory.Title) || memory.Title.StartsWith("Aria", StringComparison.OrdinalIgnoreCase))
                memory.Update(title, string.IsNullOrWhiteSpace(memory.Content) ? content : memory.Content, period ?? memory.RememberedPeriod, memory.EmotionalTone);
        }

        var people = await LinkPeopleAsync(archiveId, memory, content, facts, ct);
        await _people.SaveChangesAsync(ct);
        await _memories.SaveChangesAsync(ct);

        var topicTags = SessionStory.TopicTags(facts.Select(f => (f.FactType, f.Statement)));
        return new SavedStoryDto(
            memory.Id,
            conversation.Id,
            memory.Title,
            memory.Content,
            people,
            memory.RememberedPeriod?.ToString(),
            topicTags,
            SessionStory.IsWorthSaving(conversation));
    }

    async Task<List<SavedStoryPersonDto>> LinkPeopleAsync(
        Guid archiveId,
        Memory memory,
        string content,
        IReadOnlyList<ExtractedFactDto> facts,
        CancellationToken ct)
    {
        var existingPeople = (await _people.ListAsync(archiveId, ct)).ToList();
        var knownNames = existingPeople
            .SelectMany(p => new[] { p.DisplayName, p.GivenName, p.Nickname })
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .ToList();

        var fromFacts = facts
            .Where(f => f.FactType.Equals("Person", StringComparison.OrdinalIgnoreCase)
                        || f.FactType.Equals("RelationshipOrIdentity", StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Statement);
        var haystack = content + "\n" + string.Join('\n', fromFacts);
        var names = SessionStory.DetectPersonNames(haystack, knownNames);

        var result = new List<SavedStoryPersonDto>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var name in names)
        {
            if (!seen.Add(name)) continue;
            var match = existingPeople.FirstOrDefault(p =>
                p.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(p.GivenName) && p.GivenName.Equals(name, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(p.Nickname) && p.Nickname.Equals(name, StringComparison.OrdinalIgnoreCase)));
            if (match is null)
            {
                match = Person.Create(archiveId, name);
                await _people.AddAsync(match, ct);
                existingPeople.Add(match);
            }
            memory.AddPerson(match.Id);
            result.Add(new SavedStoryPersonDto(match.DisplayName, match.Id));
        }

        foreach (var id in memory.PersonIds)
        {
            if (result.Any(p => p.PersonId == id)) continue;
            var person = existingPeople.FirstOrDefault(p => p.Id == id);
            if (person is not null)
                result.Add(new SavedStoryPersonDto(person.DisplayName, person.Id));
        }

        return result;
    }
}

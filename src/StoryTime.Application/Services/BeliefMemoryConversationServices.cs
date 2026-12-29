using Microsoft.Extensions.Logging;
using StoryTime.Application;
using StoryTime.Application.DTOs;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.Services;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Application.Services;

public class BeliefService
{
    private readonly IBeliefRepository _beliefs;
    private readonly IEvidenceRepository _evidence;

    public BeliefService(IBeliefRepository beliefs, IEvidenceRepository evidence)
    {
        _beliefs = beliefs;
        _evidence = evidence;
    }

    public async Task<BeliefDto> CreateAsync(Guid archiveId, CreateBeliefRequest request, CancellationToken ct = default)
    {
        var asserted = request.Year is null ? LifeDate.Unknown() : LifeDate.Year(request.Year.Value);
        var belief = Belief.Create(archiveId, request.Topic, request.Statement, asserted, request.Confidence);
        await _beliefs.AddAsync(belief, ct);
        await _beliefs.SaveChangesAsync(ct);
        return ToDto(belief);
    }

    public async Task<BeliefDto?> EvolveAsync(Guid archiveId, Guid beliefId, EvolveBeliefRequest request, CancellationToken ct = default)
    {
        var current = await _beliefs.GetByIdAsync(archiveId, beliefId, ct);
        if (current is null || !current.IsCurrent) return null;

        var asserted = request.Year is null ? LifeDate.Exact(DateOnly.FromDateTime(DateTime.UtcNow)) : LifeDate.Year(request.Year.Value);
        var evolved = current.Evolve(request.NewStatement, asserted, request.Confidence);
        await _beliefs.AddAsync(evolved, ct);
        await _beliefs.SaveChangesAsync(ct);
        return ToDto(evolved);
    }

    public async Task<IReadOnlyList<BeliefDto>> ListCurrentAsync(Guid archiveId, CancellationToken ct = default)
    {
        var list = await _beliefs.ListCurrentAsync(archiveId, ct);
        return list.Select(ToDto).ToList();
    }

    public async Task<IReadOnlyList<BeliefDto>> ListHistoryAsync(Guid archiveId, Guid beliefId, CancellationToken ct = default)
    {
        var current = await _beliefs.GetByIdAsync(archiveId, beliefId, ct);
        if (current is null) return [];
        var history = await _beliefs.ListByTopicAsync(archiveId, current.Topic, ct);
        return history.OrderByDescending(b => b.Version).Select(ToDto).ToList();
    }

    private static BeliefDto ToDto(Belief b) =>
        new(b.Id, b.Topic, b.Statement, b.Version, b.IsCurrent, b.Confidence, b.AssertedAt.ToString());
}

public class GoalService
{
    private readonly IGoalRepository _goals;

    public GoalService(IGoalRepository goals) => _goals = goals;

    public async Task<GoalDto> CreateAsync(Guid archiveId, CreateGoalRequest request, CancellationToken ct = default)
    {
        var goal = Goal.Create(archiveId, request.Title, request.Description);
        await _goals.AddAsync(goal, ct);
        await _goals.SaveChangesAsync(ct);
        return new GoalDto(goal.Id, goal.Title, goal.Description, goal.Status);
    }

    public async Task<GoalDto?> UpdateAsync(Guid archiveId, Guid id, UpdateGoalRequest request, CancellationToken ct = default)
    {
        var goal = await _goals.GetByIdAsync(archiveId, id, ct);
        if (goal is null) return null;

        var status = string.IsNullOrWhiteSpace(request.Status) ? goal.Status : request.Status.Trim();
        goal.Update(request.Title, request.Description, status, goal.TargetDate);
        if (status.Equals("Achieved", StringComparison.OrdinalIgnoreCase) && goal.AchievedDate is null)
            goal.MarkAchieved(LifeDate.Exact(DateOnly.FromDateTime(DateTime.UtcNow)));

        await _goals.SaveChangesAsync(ct);
        return new GoalDto(goal.Id, goal.Title, goal.Description, goal.Status);
    }

    public async Task<IReadOnlyList<GoalDto>> ListAsync(Guid archiveId, CancellationToken ct = default)
    {
        var list = await _goals.ListAsync(archiveId, ct);
        return list.Select(g => new GoalDto(g.Id, g.Title, g.Description, g.Status)).ToList();
    }
}

public class MemoryService
{
    private readonly IMemoryRepository _memories;
    private readonly IEvidenceRepository _evidence;
    private readonly IPersonRepository _people;
    private readonly IPlaceRepository _places;
    private readonly ILifeEventRepository _events;
    private readonly IConversationRepository _conversations;
    private readonly IMediaAssetRepository _media;
    private readonly IDocumentAssetRepository _documents;
    private readonly KnowledgeGapService _gaps;
    private readonly CuriosityEngine _curiosity;
    private readonly IRecordingStore _recordings;

    public MemoryService(
        IMemoryRepository memories,
        IEvidenceRepository evidence,
        IPersonRepository people,
        IPlaceRepository places,
        ILifeEventRepository events,
        IConversationRepository conversations,
        IMediaAssetRepository media,
        IDocumentAssetRepository documents,
        KnowledgeGapService gaps,
        CuriosityEngine curiosity,
        IRecordingStore recordings)
    {
        _memories = memories;
        _evidence = evidence;
        _people = people;
        _places = places;
        _events = events;
        _conversations = conversations;
        _media = media;
        _documents = documents;
        _gaps = gaps;
        _curiosity = curiosity;
        _recordings = recordings;
    }

    public async Task<MemoryDto> CreateAsync(Guid archiveId, CreateMemoryRequest request, CancellationToken ct = default)
    {
        var memory = await SaveNewAsync(archiveId, request, null, ct);
        await _gaps.TryAutoResolveFromEvidenceAsync(
            archiveId, "AutoMemory", request.Title + "\n" + request.Content, memory.Id, ct);
        // #55 — update missing-decade / thin-topic prompts after a new memory lands.
        try { await _curiosity.RefreshCoveragePromptsAsync(archiveId, ct); }
        catch { /* non-fatal: save already succeeded */ }

        return (await EnrichAsync(archiveId, [memory], ct))[0];
    }

    /// <summary>
    /// Keeps an imported audio file as a new memory. The file is stored first, so a memory never
    /// points at audio that was not saved. Nothing is transcribed, and no AI runs: the text is only a file name,
    /// which answers no open question, and a slow AI must not hold up the import.
    /// </summary>
    public async Task<MemoryDto> ImportRecordingAsync(
        Guid archiveId,
        CreateMemoryRequest request,
        string fileName,
        (string Extension, string ContentType) format,
        Stream content,
        CancellationToken ct = default)
    {
        var id = Guid.NewGuid();
        var key = await _recordings.SaveAsync(archiveId, id, format.Extension, content, ct);
        Memory memory;
        try
        {
            memory = await SaveNewAsync(archiveId, request, new MemoryRecording(id, fileName, format.ContentType, key), ct);
        }
        catch
        {
            _recordings.Delete(key);
            throw;
        }
        return (await EnrichAsync(archiveId, [memory], ct))[0];
    }

    /// <summary>Null when the memory, the recording or its file does not exist in this archive.</summary>
    public async Task<(Stream Content, string ContentType)?> OpenRecordingAsync(
        Guid archiveId, Guid memoryId, Guid recordingId, CancellationToken ct = default)
    {
        var memory = await _memories.GetByIdAsync(archiveId, memoryId, ct);
        var recording = memory?.Recordings.FirstOrDefault(r => r.Id == recordingId);
        if (recording is null) return null;
        return _recordings.OpenRead(recording.StorageKey) is { } stream ? (stream, recording.ContentType) : null;
    }

    private async Task<Memory> SaveNewAsync(
        Guid archiveId, CreateMemoryRequest request, MemoryRecording? recording, CancellationToken ct)
    {
        var period = request.Year is null ? null : LifeDate.Year(request.Year.Value);
        var memory = Memory.Create(archiveId, request.Title, request.Content, period);
        if (!string.IsNullOrWhiteSpace(request.EmotionalTone))
            memory.Update(memory.Title, memory.Content, period, request.EmotionalTone);
        if (request.RelatedEventId is Guid eventId)
            memory.LinkEvent(eventId);
        if (request.SourceConversationId is Guid conversationId)
            memory.LinkConversation(conversationId);
        if (request.PersonIds is { Count: > 0 })
        {
            foreach (var personId in request.PersonIds.Distinct())
                memory.AddPerson(personId);
        }
        if (recording is not null)
            memory.AddRecordings([recording]);

        await _memories.AddAsync(memory, ct);

        var evidence = Evidence.Create(archiveId, nameof(Memory), memory.Id, "UserInput", request.Content);
        await _evidence.AddAsync(evidence, ct);
        await _memories.SaveChangesAsync(ct);
        return memory;
    }

    public async Task<MemoryDto?> GetAsync(Guid archiveId, Guid id, CancellationToken ct = default)
    {
        var memory = await _memories.GetByIdAsync(archiveId, id, ct);
        if (memory is null) return null;
        return (await EnrichAsync(archiveId, [memory], ct))[0];
    }

    public async Task<MemoryDto?> UpdateAsync(Guid archiveId, Guid id, UpdateMemoryRequest request, CancellationToken ct = default)
    {
        var memory = await _memories.GetByIdAsync(archiveId, id, ct);
        if (memory is null) return null;

        var period = request.Year is { } year ? LifeDate.Year(year) : memory.RememberedPeriod;
        var tone = request.EmotionalTone is null ? memory.EmotionalTone : request.EmotionalTone.Trim();
        if (tone is { Length: 0 }) tone = null;
        memory.Update(request.Title, request.Content ?? memory.Content, period, tone);

        if (request.AddPersonNames is { Count: > 0 })
        {
            var existingPeople = await _people.ListAsync(archiveId, ct);
            foreach (var raw in request.AddPersonNames)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var name = raw.Trim();
                var match = existingPeople.FirstOrDefault(p =>
                    p.DisplayName.Equals(name, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrWhiteSpace(p.GivenName) && p.GivenName.Equals(name, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrWhiteSpace(p.Nickname) && p.Nickname.Equals(name, StringComparison.OrdinalIgnoreCase)));
                if (match is null)
                {
                    match = Person.Create(archiveId, name);
                    await _people.AddAsync(match, ct);
                    existingPeople = [.. existingPeople, match];
                }
                memory.AddPerson(match.Id);
            }
        }

        if (request.PersonIds is not null)
        {
            var ids = request.PersonIds.ToList();
            if (request.AddPersonNames is { Count: > 0 })
                ids.AddRange(memory.PersonIds);
            memory.SetPeople(ids);
        }

        await _people.SaveChangesAsync(ct);
        await _memories.SaveChangesAsync(ct);
        return (await EnrichAsync(archiveId, [memory], ct))[0];
    }

    public async Task<IReadOnlyList<MemoryDto>> ListAsync(Guid archiveId, CancellationToken ct = default)
    {
        var list = await _memories.ListAsync(archiveId, ct);
        return await EnrichAsync(archiveId, list, ct);
    }

    public async Task<MemoryDetailDto?> GetDetailAsync(Guid archiveId, Guid id, CancellationToken ct = default)
    {
        var memory = await _memories.GetByIdAsync(archiveId, id, ct);
        if (memory is null) return null;

        var people = await _people.ListAsync(archiveId, ct);
        var peopleById = people.ToDictionary(p => p.Id);
        var relatedEvent = memory.RelatedEventId is Guid eid
            ? await _events.GetByIdAsync(archiveId, eid, ct)
            : null;
        var placeName = relatedEvent?.PlaceId is Guid pid
            ? (await _places.GetByIdAsync(archiveId, pid, ct))?.Name
            : null;
        Conversation? conversation = null;
        if (memory.SourceConversationId is Guid cid)
            conversation = await _conversations.GetByIdAsync(archiveId, cid, ct);

        var attachments = new List<MemoryAttachmentDto>();
        if (relatedEvent is not null)
        {
            foreach (var mediaId in relatedEvent.MediaAssetIds)
            {
                var asset = await _media.GetByIdAsync(archiveId, mediaId, ct);
                if (asset is null) continue;
                var contentPath = MediaDisplayUrl.ContentPath(archiveId, asset.Id);
                attachments.Add(new MemoryAttachmentDto(
                    asset.Id,
                    "Photo",
                    asset.Title,
                    contentPath,
                    contentPath));
            }
        }

        if (conversation?.PromptingMediaAssetId is Guid promptId
            && attachments.All(a => a.Id != promptId))
        {
            var prompt = await _media.GetByIdAsync(archiveId, promptId, ct);
            if (prompt is not null)
            {
                var contentPath = MediaDisplayUrl.ContentPath(archiveId, prompt.Id);
                attachments.Add(new MemoryAttachmentDto(
                    prompt.Id,
                    "Photo",
                    prompt.Title,
                    contentPath,
                    contentPath));
            }
        }

        if (relatedEvent is not null)
        {
            var docs = await _documents.ListAsync(archiveId, ct);
            foreach (var doc in docs.Where(d => d.RelatedEventId == relatedEvent.Id))
            {
                attachments.Add(new MemoryAttachmentDto(
                    doc.Id,
                    "Document",
                    doc.Title,
                    StoryTime.Domain.Common.SafeUri.ForBrowserHref(doc.StorageUri),
                    null));
            }
        }

        var transcript = BuildTranscript(conversation);
        var audioUrl = StoryTime.Domain.Common.SafeUri.ForBrowserHref(conversation?.AudioUri);
        var topics = DeriveTopics(memory);
        var mediaTypes = DeriveMediaTypes(attachments, HasAudio(memory, conversation), transcript);

        return new MemoryDetailDto(
            memory.Id,
            memory.Title,
            memory.Content,
            memory.EmotionalTone,
            memory.RememberedPeriod?.ToString(),
            placeName,
            memory.CreatedAt,
            memory.UpdatedAt,
            memory.PersonIds
                .Where(peopleById.ContainsKey)
                .Select(pid => new MemoryPersonChipDto(pid, peopleById[pid].DisplayName))
                .ToList(),
            attachments,
            transcript,
            audioUrl,
            topics,
            mediaTypes,
            memory.RelatedEventId,
            memory.SourceConversationId,
            memory.Recordings.Select(r => new MemoryRecordingDto(r.Id, r.FileName)).ToList());
    }

    private async Task<IReadOnlyList<MemoryDto>> EnrichAsync(
        Guid archiveId,
        IReadOnlyList<Memory> memories,
        CancellationToken ct)
    {
        if (memories.Count == 0) return [];

        var people = await _people.ListAsync(archiveId, ct);
        var peopleById = people.ToDictionary(p => p.Id);
        var events = await _events.ListAsync(archiveId, ct);
        var eventsById = events.ToDictionary(e => e.Id);
        var places = await _places.ListAsync(archiveId, ct);
        var placesById = places.ToDictionary(p => p.Id);
        var conversations = await _conversations.ListAsync(archiveId, ct);
        var conversationsById = conversations.ToDictionary(c => c.Id);
        var media = await _media.ListAsync(archiveId, ct);
        var mediaById = media.ToDictionary(m => m.Id);
        var documents = await _documents.ListAsync(archiveId, ct);

        return memories.Select(m =>
        {
            eventsById.TryGetValue(m.RelatedEventId ?? Guid.Empty, out var relatedEvent);
            Guid? placeId = relatedEvent?.PlaceId;
            string? placeName = placeId is Guid pid && placesById.TryGetValue(pid, out var place)
                ? place.Name
                : null;
            conversationsById.TryGetValue(m.SourceConversationId ?? Guid.Empty, out var conversation);
            var personNames = m.PersonIds
                .Where(peopleById.ContainsKey)
                .Select(id => peopleById[id].DisplayName)
                .ToList();
            var attachments = new List<MemoryAttachmentDto>();
            if (relatedEvent is not null)
            {
                foreach (var mediaId in relatedEvent.MediaAssetIds)
                {
                    if (!mediaById.TryGetValue(mediaId, out var asset)) continue;
                    var contentPath = MediaDisplayUrl.ContentPath(archiveId, asset.Id);
                    attachments.Add(new MemoryAttachmentDto(asset.Id, "Photo", asset.Title, contentPath, contentPath));
                }
                foreach (var doc in documents.Where(d => d.RelatedEventId == relatedEvent.Id))
                    attachments.Add(new MemoryAttachmentDto(doc.Id, "Document", doc.Title, StoryTime.Domain.Common.SafeUri.ForBrowserHref(doc.StorageUri), null));
            }
            if (conversation?.PromptingMediaAssetId is Guid promptId
                && mediaById.TryGetValue(promptId, out var prompt)
                && attachments.All(a => a.Id != promptId))
            {
                var contentPath = MediaDisplayUrl.ContentPath(archiveId, prompt.Id);
                attachments.Add(new MemoryAttachmentDto(prompt.Id, "Photo", prompt.Title, contentPath, contentPath));
            }

            var transcript = BuildTranscript(conversation);
            var hasAudio = HasAudio(m, conversation);
            var topics = DeriveTopics(m);
            var mediaTypes = DeriveMediaTypes(attachments, hasAudio, transcript);
            var decade = DecadeOf(m.RememberedPeriod) ?? DecadeOf(relatedEvent?.When);

            return new MemoryDto(
                m.Id,
                m.Title,
                m.Content,
                m.EmotionalTone,
                m.RememberedPeriod?.ToString(),
                m.CreatedAt,
                m.UpdatedAt,
                m.PersonIds.ToList(),
                personNames,
                placeId,
                placeName,
                decade,
                topics,
                mediaTypes,
                hasAudio,
                !string.IsNullOrWhiteSpace(transcript),
                m.RelatedEventId,
                m.SourceConversationId);
        }).ToList();
    }

    internal static string? BuildTranscript(Conversation? conversation)
    {
        if (conversation is null) return null;
        if (!string.IsNullOrWhiteSpace(conversation.Transcript))
            return conversation.Transcript.Trim();
        var story = PhotoInterviewLanguage.StoryTranscript(conversation);
        if (!string.IsNullOrWhiteSpace(story))
            return story;
        if (conversation.Turns.Count > 0)
            return string.Join("\n", conversation.Turns.Select(t => $"{t.Role}: {t.Content}"));
        return null;
    }

    internal static IReadOnlyList<string> DeriveTopics(Memory memory)
    {
        if (string.IsNullOrWhiteSpace(memory.EmotionalTone))
            return [];
        return memory.EmotionalTone
            .Split([',', '·', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .ToList();
    }

    private static bool HasAudio(Memory memory, Conversation? conversation) =>
        memory.Recordings.Count > 0 || !string.IsNullOrWhiteSpace(conversation?.AudioUri);

    internal static IReadOnlyList<string> DeriveMediaTypes(
        IReadOnlyList<MemoryAttachmentDto> attachments,
        bool hasAudio,
        string? transcript)
    {
        var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (hasAudio)
            types.Add("Audio");
        if (attachments.Any(a => a.Kind.Equals("Photo", StringComparison.OrdinalIgnoreCase)))
            types.Add("Photo");
        if (attachments.Any(a => a.Kind.Equals("Document", StringComparison.OrdinalIgnoreCase)))
            types.Add("Document");
        if (!string.IsNullOrWhiteSpace(transcript) && types.Count == 0)
            types.Add("Transcript");
        if (types.Count == 0)
            types.Add("Text");
        return types.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
    }

    internal static int? DecadeOf(LifeDate? date)
    {
        var year = date?.Start?.Year;
        if (year is null) return null;
        return year.Value / 10 * 10;
    }
}

public class ConversationService
{
    private readonly IConversationRepository _conversations;
    private readonly IMediaAssetRepository _media;
    private readonly IInterviewChatProvider _ai;
    private readonly ILogger<ConversationService> _logger;

    public ConversationService(
        IConversationRepository conversations,
        IMediaAssetRepository media,
        IInterviewChatProvider ai,
        ILogger<ConversationService> logger)
    {
        _conversations = conversations;
        _media = media;
        _ai = ai;
        _logger = logger;
    }

    public async Task<ConversationDto> CreateAsync(Guid archiveId, CreateConversationRequest request, CancellationToken ct = default)
    {
        var pass = Enum.TryParse<InterviewPass>(request.Pass, true, out var parsed) ? parsed : InterviewPass.Seed;
        var conversation = Conversation.Create(
            archiveId,
            request.Title,
            request.MediaAssetId,
            request.KnowledgeGapId,
            pass,
            request.ResolveCognitiveSupport(),
            FirstRunTopics.Normalize(request.SeedTopics));
        await _conversations.AddAsync(conversation, ct);
        await _conversations.SaveChangesAsync(ct);
        return ToDto(conversation);
    }

    public async Task<ConversationDto?> StartAsync(Guid archiveId, Guid id, CancellationToken ct = default)
    {
        var conversation = await _conversations.GetByIdAsync(archiveId, id, ct);
        if (conversation is null) return null;
        conversation.Start();
        await _conversations.SaveChangesAsync(ct);
        return ToDto(conversation);
    }

    public async Task<ConversationDto?> AddTurnAsync(Guid archiveId, Guid id, AddTurnRequest request, CancellationToken ct = default)
    {
        var conversation = await _conversations.GetByIdAsync(archiveId, id, ct);
        if (conversation is null) return null;
        conversation.AddTurn(request.Role, request.Content);
        if (string.Equals(request.Role, "user", StringComparison.OrdinalIgnoreCase)
            && !PhotoInterviewLanguage.IsSkipPhrase(request.Content)
            && conversation.PromptingMediaAssetId is Guid mediaId)
        {
            var asset = await _media.GetByIdAsync(archiveId, mediaId, ct);
            asset?.MarkUsedInInterview();
        }
        await _conversations.SaveChangesAsync(ct);
        return ToDto(conversation);
    }

    public async Task<ConversationDto?> CompleteAsync(Guid archiveId, Guid id, CompleteConversationRequest request, CancellationToken ct = default)
    {
        var conversation = await _conversations.GetByIdAsync(archiveId, id, ct);
        if (conversation is null) return null;
        conversation.Complete(request.Summary);
        await _conversations.SaveChangesAsync(ct);
        return ToDto(conversation);
    }

    public async Task<ConversationDto?> AbandonAsync(Guid archiveId, Guid id, CancellationToken ct = default)
    {
        var conversation = await _conversations.GetByIdAsync(archiveId, id, ct);
        if (conversation is null) return null;
        conversation.Abandon();
        await _conversations.SaveChangesAsync(ct);
        return ToDto(conversation);
    }

    public async Task<ConversationDto?> ApplyTranscriptAsync(Guid archiveId, Guid id, string transcript, CancellationToken ct = default)
    {
        var conversation = await _conversations.GetByIdAsync(archiveId, id, ct);
        if (conversation is null) return null;
        conversation.SetTranscript(transcript);
        if (!string.IsNullOrWhiteSpace(transcript) &&
            conversation.Status is InterviewStatus.Planned or InterviewStatus.InProgress)
        {
            conversation.AddTurn("user", $"[speech transcript]\n{transcript}");
        }
        await _conversations.SaveChangesAsync(ct);
        return ToDto(conversation);
    }

    public async Task<IReadOnlyList<ConversationDto>> ListAsync(Guid archiveId, CancellationToken ct = default)
    {
        var list = await _conversations.ListAsync(archiveId, ct);
        return list.Select(ToDto).ToList();
    }

    public async Task<ConversationDto?> GetAsync(Guid archiveId, Guid id, CancellationToken ct = default)
    {
        var conversation = await _conversations.GetByIdAsync(archiveId, id, ct);
        return conversation is null ? null : ToDto(conversation);
    }

    public async Task<ConversationDto?> SetPromptingMediaAsync(Guid archiveId, Guid id, Guid? mediaAssetId, CancellationToken ct = default)
    {
        var conversation = await _conversations.GetByIdAsync(archiveId, id, ct);
        if (conversation is null) return null;
        conversation.SetPromptingMedia(mediaAssetId);
        await _conversations.SaveChangesAsync(ct);
        return ToDto(conversation);
    }

    public async Task<NextInterviewQuestionDto?> NextQuestionAsync(Guid archiveId, Guid id, CancellationToken ct = default)
    {
        var conversation = await _conversations.GetByIdAsync(archiveId, id, ct);
        if (conversation is null) return null;

        var answered = conversation.Turns.Count(t =>
            t.Role.Equals("user", StringComparison.OrdinalIgnoreCase));
        if (answered >= AriaInterviewPrompt.MaxQuestions(conversation.CognitiveSupportEnabled))
            return new NextInterviewQuestionDto(null);

        var pass = conversation.Pass.ToString();
        var support = conversation.CognitiveSupportEnabled;
        var seedTopics = conversation.SeedTopics();
        var lastUser = conversation.Turns
            .Where(t => t.Role.Equals("user", StringComparison.OrdinalIgnoreCase))
            .OrderBy(t => t.Sequence)
            .LastOrDefault()?.Content;
        var turns = conversation.Turns
            .OrderBy(t => t.Sequence)
            .Select(t => (t.Role, t.Content))
            .ToList();
        try
        {
            var raw = await _ai.CompleteAsync(
                AriaInterviewPrompt.SystemInstructions(pass, support, seedTopics),
                turns,
                AriaInterviewPrompt.FollowUpInstruction(pass, support),
                ct);
            var sanitized = AriaInterviewPrompt.SanitizeModelReply(raw);
            // Reject stock "what happened next in that scene?" when the narrator
            // already gave a concrete detail — prefer a hook grounded in their words.
            if (!string.IsNullOrWhiteSpace(sanitized)
                && !(AriaInterviewPrompt.IsStockStayOnScene(sanitized, support)
                     && !string.IsNullOrWhiteSpace(AriaInterviewPrompt.ConcreteHook(lastUser))))
                return new NextInterviewQuestionDto(sanitized);

            _logger.LogWarning("Aria next-question LLM returned unusable text; staying on the current scene.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Aria next-question LLM unavailable; staying on the current scene.");
        }

        return new NextInterviewQuestionDto(
            AriaInterviewPrompt.FallbackQuestion(pass, answered, support, lastUser, seedTopics));
    }

    private static ConversationDto ToDto(Conversation c) => new(
        c.Id,
        c.Title,
        c.Status.ToString(),
        c.Pass.ToString(),
        c.CognitiveSupportEnabled,
        c.StartedAt,
        c.CompletedAt,
        c.Summary,
        c.Turns.Select(t => new ConversationTurnDto(t.Sequence, t.Role, t.Content, t.CreatedAt, t.MediaAssetId)).ToList(),
        c.PromptingMediaAssetId,
        c.SeedTopics());
}

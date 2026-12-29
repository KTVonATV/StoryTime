using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using StoryTime.Application.DTOs;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.Services;
using StoryTime.Domain.ValueObjects;

namespace StoryTime.Application.Services;

/// <summary>
/// #58 — Suggest memory titles/tags and offer gentle near-duplicate merge.
/// Never overwrites titles or merges without owner confirmation.
/// Deterministic / off providers use heuristics only (no invented people).
/// </summary>
public class MemorySuggestionService
{
    private static readonly Regex YearRx = new(@"\b((?:19|20)\d{2})\b", RegexOptions.Compiled);
    private static readonly string[] GenericTitles =
    [
        "untitled", "memory", "a story from aria", "new memory", "session story",
        "story", "note", "transcript", "interview"
    ];

    private static readonly (string Theme, string[] Keywords)[] ThemeBuckets =
    [
        ("Family", ["family", "mom", "dad", "mother", "father", "sister", "brother", "grandma", "grandpa", "cousin", "aunt", "uncle"]),
        ("Childhood", ["childhood", "kid", "kids", "school", "playground", "grew up"]),
        ("Travel", ["travel", "trip", "vacation", "flight", "road trip", "visited"]),
        ("Work", ["work", "job", "office", "career", "boss", "coworker"]),
        ("Faith", ["church", "faith", "prayer", "temple", "synagogue", "mosque"]),
        ("Celebration", ["wedding", "birthday", "anniversary", "graduation", "holiday", "christmas", "thanksgiving"]),
        ("Outdoors", ["lake", "fishing", "camp", "camping", "hike", "hiking", "mountain", "beach"]),
    ];

    private readonly IMemoryRepository _memories;
    private readonly IPersonRepository _people;
    private readonly IPlaceRepository _places;
    private readonly IEvidenceRepository _evidence;
    private readonly IStoryShareRepository _shares;
    private readonly MemoryService _memoryService;
    private readonly IAiTextProvider _ai;
    private readonly ILogger<MemorySuggestionService> _logger;

    public MemorySuggestionService(
        IMemoryRepository memories,
        IPersonRepository people,
        IPlaceRepository places,
        IEvidenceRepository evidence,
        IStoryShareRepository shares,
        MemoryService memoryService,
        IAiTextProvider ai,
        ILogger<MemorySuggestionService> logger)
    {
        _memories = memories;
        _people = people;
        _places = places;
        _evidence = evidence;
        _shares = shares;
        _memoryService = memoryService;
        _ai = ai;
        _logger = logger;
    }

    /// <param name="useAi">False shows only the non-AI suggestions, for screens that load them unasked.</param>
    public async Task<MemorySuggestionsDto> SuggestAsync(
        Guid archiveId,
        Guid memoryId,
        bool useAi = true,
        CancellationToken ct = default)
    {
        var memory = await _memories.GetByIdAsync(archiveId, memoryId, ct)
            ?? throw new InvalidOperationException("Memory not found.");
        var people = (await _people.ListAsync(archiveId, ct)).ToList();
        var places = (await _places.ListAsync(archiveId, ct)).ToList();
        var all = (await _memories.ListAsync(archiveId, ct)).Where(m => m.Id != memoryId).ToList();

        var heuristicTitle = HeuristicTitle(memory);
        var tags = HeuristicTags(memory, people, places);
        var duplicates = FindDuplicates(memory, all, people);

        var titleLooksGeneric = TitleLooksGeneric(memory.Title, memory.Content);
        string? suggestedTitle = titleLooksGeneric ? heuristicTitle : null;
        if (suggestedTitle is not null
            && suggestedTitle.Equals(memory.Title.Trim(), StringComparison.OrdinalIgnoreCase))
            suggestedTitle = null;

        var availability = await _ai.GetAvailabilityAsync(ct);
        var aiUsed = false;
        string? aiNote = null;

        if (availability == AiTextAvailability.Ready && useAi)
        {
            try
            {
                var ai = await AskAiAsync(memory, people, places, ct);
                if (ai is null)
                {
                    aiNote = "The AI had no usable suggestions — showing heuristic title and tags only.";
                }
                else
                {
                    aiUsed = true;
                    if (!string.IsNullOrWhiteSpace(ai.Title)
                        && (titleLooksGeneric || string.IsNullOrWhiteSpace(suggestedTitle)))
                        suggestedTitle = Truncate(ai.Title, 120);
                    foreach (var tag in ai.Tags)
                    {
                        if (tags.Any(t => t.Kind.Equals(tag.Kind, StringComparison.OrdinalIgnoreCase)
                                          && t.Label.Equals(tag.Label, StringComparison.OrdinalIgnoreCase)))
                            continue;
                        tags.Add(tag);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Memory suggestion AI failed for {MemoryId}; using heuristics.", memoryId);
                aiNote = "AI suggestions were unavailable — showing heuristic title and tags only.";
            }
        }
        else if (availability == AiTextAvailability.SubscriptionRequired)
        {
            aiNote = "Your free AI trial has ended. Showing heuristic title and tags; you can still edit by hand.";
        }
        else if (availability == AiTextAvailability.NotConfigured)
        {
            aiNote = "Generative suggestions need a live AI provider (Ollama or Grok). Showing heuristic title and tags; you can still edit by hand.";
        }

        // Cap tags for the sheet.
        tags = tags.Take(10).ToList();

        return new MemorySuggestionsDto(
            memory.Id,
            memory.Title,
            suggestedTitle,
            titleLooksGeneric,
            tags,
            AiDraftAvailable: aiUsed,
            aiNote,
            duplicates,
            AiOffered: availability == AiTextAvailability.Ready && !useAi);
    }

    public async Task<MemoryDto> AcceptAsync(
        Guid archiveId,
        Guid memoryId,
        AcceptMemorySuggestionsRequest request,
        CancellationToken ct = default)
    {
        var memory = await _memories.GetByIdAsync(archiveId, memoryId, ct)
            ?? throw new InvalidOperationException("Memory not found.");

        if (request.Dismiss)
            return (await _memoryService.GetAsync(archiveId, memoryId, ct))!;

        var title = string.IsNullOrWhiteSpace(request.Title) ? memory.Title : request.Title.Trim();
        string? tone = memory.EmotionalTone;
        if (request.ThemeTags is { Count: > 0 })
        {
            tone = string.Join(" · ", request.ThemeTags
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(4));
            if (string.IsNullOrWhiteSpace(tone)) tone = memory.EmotionalTone;
        }

        var updated = await _memoryService.UpdateAsync(
            archiveId,
            memoryId,
            new UpdateMemoryRequest(
                title,
                PersonIds: null,
                AddPersonNames: request.AddPersonNames,
                Year: request.Year,
                EmotionalTone: tone));

        return updated ?? throw new InvalidOperationException("Memory not found after accept.");
    }

    public async Task<MergeMemoriesResultDto> MergeAsync(
        Guid archiveId,
        MergeMemoriesRequest request,
        CancellationToken ct = default)
    {
        if (request.PrimaryMemoryId == request.SecondaryMemoryId)
            throw new InvalidOperationException("Pick two different memories to merge.");

        var primary = await _memories.GetByIdAsync(archiveId, request.PrimaryMemoryId, ct)
            ?? throw new InvalidOperationException("Primary memory not found.");
        var secondary = await _memories.GetByIdAsync(archiveId, request.SecondaryMemoryId, ct)
            ?? throw new InvalidOperationException("Secondary memory not found.");

        var notes = new List<string>();
        notes.AddRange(DescribeConflicts(primary, secondary));

        var title = string.IsNullOrWhiteSpace(request.CombinedTitle)
            ? primary.Title
            : request.CombinedTitle.Trim();

        var content = primary.Content;
        if (request.IncludeSecondaryContent
            && !string.IsNullOrWhiteSpace(secondary.Content)
            && !content.Contains(secondary.Content.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            content = content.TrimEnd()
                + "\n\n—\nAlso told this way:\n"
                + secondary.Content.Trim();
            notes.Add("Secondary wording was appended under an “Also told this way” marker.");
        }
        else if (!request.IncludeSecondaryContent)
        {
            notes.Add("Secondary wording was left out at your request.");
        }

        var period = primary.RememberedPeriod;
        if (!request.PreferPrimaryPeriod && secondary.RememberedPeriod is not null)
            period = secondary.RememberedPeriod;
        else if (primary.RememberedPeriod is null && secondary.RememberedPeriod is not null)
        {
            period = secondary.RememberedPeriod;
            notes.Add("Kept the dated period from the secondary memory (primary had none).");
        }

        var people = primary.PersonIds.ToList();
        if (request.MergePeople)
        {
            foreach (var id in secondary.PersonIds)
            {
                if (!people.Contains(id))
                {
                    people.Add(id);
                    notes.Add("Linked people from both memories.");
                }
            }
        }

        // Preserve Life Graph event/conversation links when primary is missing them.
        if (primary.RelatedEventId is null && secondary.RelatedEventId is Guid secEvent)
        {
            primary.LinkEvent(secEvent);
            notes.Add("Kept the Life Graph event link from the secondary memory.");
        }
        if (primary.SourceConversationId is null && secondary.SourceConversationId is Guid secConv)
        {
            primary.LinkConversation(secConv);
            notes.Add("Kept the source conversation link from the secondary memory.");
        }
        if (secondary.Recordings.Count > 0)
        {
            primary.AddRecordings(secondary.Recordings);
            notes.Add("Kept the recordings from both memories.");
        }

        var tone = primary.EmotionalTone;
        if (string.IsNullOrWhiteSpace(tone) && !string.IsNullOrWhiteSpace(secondary.EmotionalTone))
            tone = secondary.EmotionalTone;

        primary.Update(title, content, period, tone);
        primary.SetPeople(people);

        var audit = Evidence.Create(
            archiveId,
            nameof(Memory),
            primary.Id,
            "MemoryMerge",
            $"Merged memory {secondary.Id:D} (“{Truncate(secondary.Title, 80)}”) into {primary.Id:D}. "
            + string.Join(' ', notes),
            sourceId: secondary.Id,
            confidence: 1.0);
        await _evidence.AddAsync(audit, ct);

        // Re-home family shares that pointed at the secondary memory.
        var outgoing = await _shares.ListForSourceAsync(archiveId, ct);
        foreach (var share in outgoing.Where(s =>
                     s.SourceEntityId == secondary.Id
                     && s.SourceEntityType.Equals("Memory", StringComparison.OrdinalIgnoreCase)))
        {
            if (await _shares.ExistsAsync(archiveId, "Memory", primary.Id, share.TargetFamilyArchiveId, ct))
            {
                _shares.Remove(share);
                notes.Add("Dropped a duplicate family share after merge.");
            }
            else
            {
                var moved = StoryShare.Create(
                    archiveId,
                    "Memory",
                    primary.Id,
                    share.TargetFamilyArchiveId,
                    share.SharedByUserId,
                    share.TitleSnapshot ?? primary.Title,
                    share.ExcerptSnapshot);
                await _shares.AddAsync(moved, ct);
                _shares.Remove(share);
                notes.Add("Moved a family share onto the kept memory.");
            }
        }

        _memories.Remove(secondary);
        await _shares.SaveChangesAsync(ct);
        await _evidence.SaveChangesAsync(ct);
        await _memories.SaveChangesAsync(ct);

        var dto = await _memoryService.GetAsync(archiveId, primary.Id, ct)
            ?? throw new InvalidOperationException("Primary memory missing after merge.");
        return new MergeMemoriesResultDto(dto, secondary.Id, notes.Distinct().ToList());
    }

    private async Task<AiSuggestion?> AskAiAsync(
        Memory memory,
        IReadOnlyList<Person> people,
        IReadOnlyList<Place> places,
        CancellationToken ct)
    {
        var system = """
            You suggest a short memory title and tags for a life archive.
            Respond with ONLY compact JSON:
            { "title": "string", "tags": [ { "kind": "person|place|period|theme", "label": "string" } ] }
            Rules:
            - Ground ONLY in the MEMORY block. Never invent people, places, dates, or events.
            - Prefer known archive people/places when they appear in the text.
            - Title: warm, specific, under ~80 characters. Not generic ("Untitled", "Memory").
            - Tags: at most 6. kind must be person, place, period, or theme.
            - If unsure, omit the tag. Do not guess full legal names.
            """;
        var user = new StringBuilder();
        user.AppendLine($"CurrentTitle: {memory.Title}");
        user.AppendLine("--- MEMORY ---");
        user.AppendLine(memory.Content.Trim());
        user.AppendLine("--- END MEMORY ---");
        if (people.Count > 0)
            user.AppendLine("KnownPeople: " + string.Join(", ", people.Select(p => p.DisplayName).Take(40)));
        if (places.Count > 0)
            user.AppendLine("KnownPlaces: " + string.Join(", ", places.Select(p => p.Name).Take(40)));

        var raw = await _ai.CompleteAsync(system, user.ToString(), ct);
        return ParseAi(raw);
    }

    private static AiSuggestion? ParseAi(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var json = raw.Trim();
        var fence = Regex.Match(json, @"```(?:json)?\s*(.*?)```", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        if (fence.Success) json = fence.Groups[1].Value.Trim();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string? title = root.TryGetProperty("title", out var t) ? t.GetString() : null;
            var tags = new List<MemoryTagSuggestionDto>();
            if (root.TryGetProperty("tags", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    var kind = item.TryGetProperty("kind", out var k) ? k.GetString() : null;
                    var label = item.TryGetProperty("label", out var l) ? l.GetString() : null;
                    if (string.IsNullOrWhiteSpace(kind) || string.IsNullOrWhiteSpace(label)) continue;
                    var normalized = kind.Trim().ToLowerInvariant();
                    if (normalized is not ("person" or "place" or "period" or "theme")) continue;
                    tags.Add(new MemoryTagSuggestionDto(normalized, label.Trim()));
                }
            }
            return new AiSuggestion(title?.Trim(), tags);
        }
        catch
        {
            return null;
        }
    }

    private static string HeuristicTitle(Memory memory)
    {
        var content = memory.Content.Trim();
        if (content.Length == 0) return Truncate(memory.Title, 120);
        var first = content.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() ?? content;
        var cut = first.IndexOfAny(['.', '!', '?']);
        if (cut > 12 && cut < 100)
            first = first[..(cut + 1)];
        return Truncate(first, 100);
    }

    private static List<MemoryTagSuggestionDto> HeuristicTags(
        Memory memory,
        IReadOnlyList<Person> people,
        IReadOnlyList<Place> places)
    {
        var tags = new List<MemoryTagSuggestionDto>();
        var blob = memory.Title + "\n" + memory.Content;

        foreach (var person in people)
        {
            if (string.IsNullOrWhiteSpace(person.DisplayName) || person.DisplayName.Length < 2) continue;
            if (!HasNameToken(blob, person.DisplayName)) continue;
            var linked = memory.PersonIds.Contains(person.Id);
            tags.Add(new MemoryTagSuggestionDto("person", person.DisplayName, person.Id, linked));
        }

        foreach (var place in places)
        {
            if (string.IsNullOrWhiteSpace(place.Name) || place.Name.Length < 2) continue;
            if (!blob.Contains(place.Name, StringComparison.OrdinalIgnoreCase)) continue;
            tags.Add(new MemoryTagSuggestionDto("place", place.Name, place.Id));
        }

        var year = SessionStory.DetectYear(blob);
        if (year is int y)
            tags.Add(new MemoryTagSuggestionDto("period", y.ToString()));

        var lower = blob.ToLowerInvariant();
        foreach (var (theme, keywords) in ThemeBuckets)
        {
            if (keywords.Any(k => lower.Contains(k)))
                tags.Add(new MemoryTagSuggestionDto("theme", theme));
        }

        return tags
            .GroupBy(t => (t.Kind.ToLowerInvariant(), t.Label.ToLowerInvariant()))
            .Select(g => g.First())
            .ToList();
    }

    private static IReadOnlyList<MemoryDuplicateCandidateDto> FindDuplicates(
        Memory memory,
        IReadOnlyList<Memory> others,
        IReadOnlyList<Person> people)
    {
        var results = new List<MemoryDuplicateCandidateDto>();
        var aTokens = TokenSet(memory.Title + " " + memory.Content);
        if (aTokens.Count < 4) return results;

        foreach (var other in others)
        {
            var bTokens = TokenSet(other.Title + " " + other.Content);
            if (bTokens.Count < 4) continue;
            var similarity = Jaccard(aTokens, bTokens);
            // Title boost for near-identical first lines.
            var titleSim = Jaccard(TokenSet(memory.Title), TokenSet(other.Title));
            similarity = Math.Max(similarity, 0.6 * similarity + 0.4 * titleSim);
            if (similarity < 0.42) continue;

            var conflicts = DescribeConflicts(memory, other);
            results.Add(new MemoryDuplicateCandidateDto(
                other.Id,
                other.Title,
                Truncate(other.Content, 180),
                Math.Round(similarity, 3),
                conflicts));
        }

        return results
            .OrderByDescending(d => d.Similarity)
            .Take(5)
            .ToList();
    }

    private static IReadOnlyList<string> DescribeConflicts(Memory a, Memory b)
    {
        var conflicts = new List<string>();
        var ay = a.RememberedPeriod?.Start?.Year;
        var by = b.RememberedPeriod?.Start?.Year;
        if (ay is int ya && by is int yb && ya != yb)
            conflicts.Add($"Different periods: {ya} vs {yb}.");
        var onlyA = a.PersonIds.Except(b.PersonIds).ToList();
        var onlyB = b.PersonIds.Except(a.PersonIds).ToList();
        if (onlyA.Count > 0 || onlyB.Count > 0)
            conflicts.Add("People links differ between the two memories.");
        if (a.RelatedEventId is Guid ea && b.RelatedEventId is Guid eb && ea != eb)
            conflicts.Add("Linked to different Life Graph events.");
        return conflicts;
    }

    private static bool TitleLooksGeneric(string title, string content)
    {
        if (string.IsNullOrWhiteSpace(title)) return true;
        var t = title.Trim();
        if (GenericTitles.Any(g => t.Equals(g, StringComparison.OrdinalIgnoreCase))) return true;
        if (t.StartsWith("Photo:", StringComparison.OrdinalIgnoreCase)) return true;
        if (t.StartsWith("Interview", StringComparison.OrdinalIgnoreCase)) return true;
        // First-line title that is just a long content prefix.
        var first = content.Trim().Split('\n')[0].Trim();
        if (first.Length > 20 && t.Length > 20
            && first.StartsWith(t.TrimEnd('…', '.'), StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    private static HashSet<string> TokenSet(string text) =>
        SearchText.Tokens(text)
            .Where(t => t.Length >= 3)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static double Jaccard(HashSet<string> a, HashSet<string> b)
    {
        if (a.Count == 0 || b.Count == 0) return 0;
        var inter = a.Count(b.Contains);
        var union = a.Count + b.Count - inter;
        return union == 0 ? 0 : inter / (double)union;
    }

    private static bool HasNameToken(string text, string name) =>
        Regex.IsMatch(text, $@"\b{Regex.Escape(name)}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string Truncate(string text, int max)
    {
        var t = text.Trim();
        return t.Length <= max ? t : t[..(max - 1)].TrimEnd() + "…";
    }

    private sealed record AiSuggestion(string? Title, IReadOnlyList<MemoryTagSuggestionDto> Tags);
}

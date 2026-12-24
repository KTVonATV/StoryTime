using StoryTime.Application.DTOs;

namespace StoryTime.Application.Services;

/// <summary>
/// Search results list helpers (#73). Only true duplicates collapse: the same entity (type + id,
/// per family archive). Distinct interview sessions that happen to share a generated title such as
/// "Aria · Seed interview" stay as separate rows; each carries <see cref="SearchHitDto.At"/> (the session
/// date) and its own snippet so they can be told apart.
/// </summary>
public static class SearchResultDisplay
{
    public static IReadOnlyList<SearchHitDto> DistinctHits(IEnumerable<SearchHitDto> hits)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<SearchHitDto>();
        foreach (var hit in hits)
        {
            var key = $"{hit.EntityType}:{hit.EntityId}:{hit.FamilyArchiveId}";
            if (!seen.Add(key)) continue;
            list.Add(hit);
        }
        return list;
    }
}

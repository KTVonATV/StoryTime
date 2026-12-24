using StoryTime.Application.DTOs;

namespace StoryTime.Application.Services;

/// <summary>
/// Client- and server-friendly filtering/sorting for the unified Archive browser.
/// </summary>
public static class ArchiveBrowser
{
    public const string SortNewest = "newest";
    public const string SortOldest = "oldest";
    public const string SortUpdated = "updated";
    public const string SortTitle = "title";

    public static IReadOnlyList<MemoryDto> Apply(
        IEnumerable<MemoryDto> source,
        int? decade = null,
        Guid? personId = null,
        Guid? placeId = null,
        string? topic = null,
        string? mediaType = null,
        string? sort = null)
    {
        IEnumerable<MemoryDto> query = source;

        if (decade is int d)
            query = query.Where(m => m.Decade == d);

        if (personId is Guid pid)
            query = query.Where(m => m.PersonIds is not null && m.PersonIds.Contains(pid));

        if (placeId is Guid plid)
            query = query.Where(m => m.PlaceId == plid);

        if (!string.IsNullOrWhiteSpace(topic))
        {
            var needle = topic.Trim();
            query = query.Where(m =>
                m.Topics is not null
                && m.Topics.Any(t => t.Equals(needle, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrWhiteSpace(mediaType))
        {
            var needle = mediaType.Trim();
            query = query.Where(m =>
                m.MediaTypes is not null
                && m.MediaTypes.Any(t => t.Equals(needle, StringComparison.OrdinalIgnoreCase)));
        }

        return Sort(query, sort).ToList();
    }

    public static IEnumerable<MemoryDto> Sort(IEnumerable<MemoryDto> source, string? sort) =>
        (sort ?? SortNewest).Trim().ToLowerInvariant() switch
        {
            SortOldest => source.OrderBy(m => m.CreatedAt).ThenBy(m => m.Title),
            SortUpdated => source.OrderByDescending(m => m.UpdatedAt == default ? m.CreatedAt : m.UpdatedAt)
                .ThenBy(m => m.Title),
            SortTitle => source.OrderBy(m => m.Title, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(m => m.CreatedAt),
            _ => source.OrderByDescending(m => m.CreatedAt).ThenBy(m => m.Title)
        };

    public static IReadOnlyList<int> DecadeFacets(IEnumerable<MemoryDto> source) =>
        source.Select(m => m.Decade)
            .Where(d => d.HasValue)
            .Select(d => d!.Value)
            .Distinct()
            .OrderByDescending(d => d)
            .ToList();

    public static IReadOnlyList<string> TopicFacets(IEnumerable<MemoryDto> source) =>
        source.SelectMany(m => m.Topics ?? [])
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static IReadOnlyList<string> MediaTypeFacets(IEnumerable<MemoryDto> source) =>
        source.SelectMany(m => m.MediaTypes ?? [])
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToList();
}

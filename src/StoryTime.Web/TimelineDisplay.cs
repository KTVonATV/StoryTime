using StoryTime.Application.DTOs;

namespace StoryTime.Web;

public static class TimelineDisplay
{
    /// <summary>Omit WhenLabel when it only repeats the year group heading (#44).</summary>
    public static string? WhenDetail(TimelineItemDto item, int? groupYear)
    {
        var label = item.WhenLabel?.Trim();
        if (string.IsNullOrEmpty(label)) return null;
        if (groupYear is int year && string.Equals(label, year.ToString(), StringComparison.Ordinal))
            return null;
        return label;
    }
}

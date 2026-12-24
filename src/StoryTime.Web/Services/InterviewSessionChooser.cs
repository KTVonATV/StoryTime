using System.Globalization;
using StoryTime.Application.DTOs;

namespace StoryTime.Web.Services;

/// <summary>
/// Interview landing: show Resume vs New session only when an unfinished
/// transcript exists. New session always allocates a new conversation id.
/// </summary>
public static class InterviewSessionChooser
{
    public static ConversationDto? FindResumable(IEnumerable<ConversationDto> all) =>
        all.Where(IsResumable)
            .OrderByDescending(LastActivity)
            .FirstOrDefault();

    public static bool ShouldShowChooser(IEnumerable<ConversationDto> all) =>
        FindResumable(all) is not null;

    public static string PreviewLine(ConversationDto conversation)
    {
        var question = LastAssistantQuestion(conversation);
        if (!string.IsNullOrWhiteSpace(question))
            return TruncateOneLine(question);

        var when = LastActivity(conversation);
        if (when > DateTimeOffset.MinValue)
            return when.ToString("MMM d", CultureInfo.InvariantCulture);

        return conversation.Title;
    }

    public static List<ConversationDto> PickRecent(IEnumerable<ConversationDto> all)
    {
        var visible = all.Where(VisibleInRecent).ToList();
        var latestOpenByPass = visible
            .Where(c => !IsFinishedStatus(c.Status))
            .GroupBy(c => c.Pass ?? "", StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(LastActivity).First());
        var completed = visible.Where(c => string.Equals(c.Status, "Completed", StringComparison.OrdinalIgnoreCase));
        return completed.Concat(latestOpenByPass)
            .OrderByDescending(LastActivity)
            .Take(6)
            .ToList();
    }

    public static DateTimeOffset LastActivity(ConversationDto c)
    {
        var lastTurn = c.Turns?
            .Select(t => t.CreatedAt)
            .DefaultIfEmpty()
            .Max() ?? default;
        if (lastTurn != default)
            return lastTurn;
        return c.StartedAt ?? c.CompletedAt ?? DateTimeOffset.MinValue;
    }

    public static bool HasUserTurns(ConversationDto c) =>
        c.Turns?.Any(t => string.Equals(t.Role, "user", StringComparison.OrdinalIgnoreCase)) == true;

    public static bool HasTurns(ConversationDto c) =>
        c.Turns is { Count: > 0 };

    public static bool IsFinishedStatus(string? status) =>
        string.Equals(status, "Completed", StringComparison.OrdinalIgnoreCase)
        || string.Equals(status, "Abandoned", StringComparison.OrdinalIgnoreCase);

    public static bool IsOpen(ConversationDto c) => !IsFinishedStatus(c.Status);

    public static bool LastTurnIsUser(ConversationDto c)
    {
        var last = c.Turns?.OrderBy(t => t.Sequence).LastOrDefault();
        return last is not null && string.Equals(last.Role, "user", StringComparison.OrdinalIgnoreCase);
    }

    public static string? LastAssistantQuestion(ConversationDto c) =>
        c.Turns?
            .Where(t => string.Equals(t.Role, "assistant", StringComparison.OrdinalIgnoreCase))
            .OrderBy(t => t.Sequence)
            .LastOrDefault()
            ?.Content;

    static bool IsResumable(ConversationDto c) =>
        IsOpen(c) && HasTurns(c);

    static bool VisibleInRecent(ConversationDto c)
    {
        if (IsFinishedStatus(c.Status)
            && !string.Equals(c.Status, "Completed", StringComparison.OrdinalIgnoreCase))
            return false;
        if (string.Equals(c.Status, "Completed", StringComparison.OrdinalIgnoreCase))
            return true;
        return HasUserTurns(c);
    }

    static string TruncateOneLine(string text)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        const int max = 120;
        if (line.Length <= max)
            return line;
        return line[..(max - 1)].TrimEnd() + "…";
    }
}

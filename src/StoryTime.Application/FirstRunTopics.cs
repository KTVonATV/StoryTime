namespace StoryTime.Application;

/// <summary>
/// Suggested first-session topics grounded in Seed/Spine event questions.
/// Chips only — not a questionnaire dump.
/// </summary>
public static class FirstRunTopics
{
    public sealed record Topic(string Key, string Label, string Question, string Hint);

    public static readonly IReadOnlyList<Topic> Catalog =
    [
        new("childhood", "Childhood home",
            "Where did you live as a child? What happened on an ordinary day there?",
            "A house, a street, a day you can still see."),
        new("family", "Family time",
            "What’s one afternoon you spent with a parent or grandparent that still sticks?",
            "Someone you loved, one afternoon."),
        new("moving", "Moving house",
            "Tell me about a time you moved house. What was the last day in the old place like?",
            "Packing up, last looks, the drive."),
        new("work", "A job that changed things",
            "What happened the day you started a job that changed things for you?",
            "First day, first person you met."),
        new("school", "A day at school",
            "Tell me about a day at school you still remember. Where were you, and what happened first?",
            "A classroom, a friend, a moment."),
        new("celebration", "A celebration",
            "Walk me through one holiday or celebration that still stands out. Where were you, and what happened first?",
            "A table, a song, who was there.")
    ];

    public const string RecordNudge =
        "Whenever you’re ready, talk with Aria — she’ll record a story you can listen to later.";

    public static IReadOnlyList<string> Normalize(IEnumerable<string>? keys)
    {
        if (keys is null) return [];
        var allowed = Catalog.Select(t => t.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return keys
            .Select(k => k.Trim().ToLowerInvariant())
            .Where(k => k.Length > 0 && allowed.Contains(k))
            .Distinct()
            .Take(3)
            .ToList();
    }

    public static IReadOnlyList<string> Parse(string? csv) =>
        string.IsNullOrWhiteSpace(csv)
            ? []
            : Normalize(csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    public static IReadOnlyList<string> QuestionsFor(IEnumerable<string>? keys, bool cognitiveSupport = false)
    {
        var selected = Normalize(keys);
        var questions = new List<string>();
        foreach (var key in selected)
        {
            var topic = Catalog.FirstOrDefault(t => t.Key == key);
            if (topic is not null)
                questions.Add(topic.Question);
        }
        if (cognitiveSupport && questions.Count > 2)
            return questions.Take(2).ToList();
        return questions;
    }

    public static string InterviewPath(IEnumerable<string>? keys)
    {
        var selected = Normalize(keys);
        if (selected.Count == 0)
            return "/interview?start=true";
        return "/interview?start=true&topics=" + string.Join(',', selected);
    }

    public static string ChosenSummary(IEnumerable<string>? keys)
    {
        var labels = Normalize(keys)
            .Select(k => Catalog.FirstOrDefault(t => t.Key == k)?.Label)
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .ToList();
        return labels.Count == 0 ? "" : string.Join(", ", labels);
    }
}

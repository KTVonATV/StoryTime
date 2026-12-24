using System.Text.RegularExpressions;
using StoryTime.Domain.Entities;

namespace StoryTime.Domain.Services;

/// <summary>
/// Turns an Aria session into a kept story: worth-saving, title, people, dates.
/// Human language only — no claims/promote vocabulary.
/// </summary>
public static class SessionStory
{
    static readonly Regex YearRx = new(@"\b((?:19|20)\d{2})\b", RegexOptions.Compiled);
    static readonly Regex NamedRx = new(
        @"(?:named|called)\s+([A-Z][a-z]+(?:\s+[A-Z][a-z]+)?)",
        RegexOptions.Compiled);
    static readonly Regex RelationNameRx = new(
        @"\b(?:my|our)\s+(?:mother|father|mom|dad|sister|brother|wife|husband|son|daughter|grandma|grandpa|grandmother|grandfather|aunt|uncle|cousin|friend)\s+([A-Z][a-z]+)\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static bool IsDonePhrase(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim().ToLowerInvariant();
        if (t is "done" or "that's all" or "thats all" or "i'm done" or "im done"
            or "wrap up" or "stop" or "finish" or "we're done" or "we are done"
            or "nothing else" or "that's enough" or "thats enough")
            return true;
        return t.Contains("that's all", StringComparison.Ordinal)
            || t.Contains("wrap up", StringComparison.Ordinal)
            || t.Contains("i'm done", StringComparison.Ordinal)
            || t.Contains("nothing else", StringComparison.Ordinal)
            || t.Contains("that's enough", StringComparison.Ordinal);
    }

    // For #174: standalone answers to the resume-vs-new gate ("Continue last session" /
    // "Start a new one"). Matched whole, after normalizing, so a story sentence that merely
    // contains these words ("We bought a new one in 1965.") is never treated as a choice.
    // Only explicit multi-word choices are listed. Bare short replies ("Yes.", "No.", "New.",
    // "Continue.") can be real mid-story answers and stay in the saved story.
    static readonly HashSet<string> SessionChoicePhrases = new(StringComparer.Ordinal)
    {
        "start a new one", "start a new session", "start new", "start new session",
        "new one", "new session", "start over", "from scratch", "another session",
        "continue last session", "continue my last session", "continue the last session",
        "resume last session", "resume my last session",
        "last session", "last one", "pick up where we left off", "pick up where we left",
        "keep going"
    };

    static readonly string[] SessionChoicePrefixes =
    [
        "let's", "lets", "let us", "please", "i want to", "i'd like to", "id like to", "i would like to"
    ];

    /// <summary>
    /// True when <paramref name="text"/> is only a resume-vs-new gate choice (For #174),
    /// optionally with punctuation or a polite lead-in ("Let's start a new one.").
    /// </summary>
    public static bool IsSessionChoicePhrase(string? text)
    {
        var t = NormalizeChoice(text);
        if (t.Length == 0) return false;
        if (SessionChoicePhrases.Contains(t)) return true;

        foreach (var prefix in SessionChoicePrefixes)
        {
            if (t.StartsWith(prefix + " ", StringComparison.Ordinal))
            {
                var rest = t[(prefix.Length + 1)..].Trim();
                if (SessionChoicePhrases.Contains(rest)) return true;
            }
        }
        return false;
    }

    static string NormalizeChoice(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var lowered = text.Trim().ToLowerInvariant()
            .Replace('\u2019', '\'')
            .Replace('\u2018', '\'');
        var chars = lowered
            .Select(c => char.IsLetterOrDigit(c) || c == ' ' || c == '\'' ? c : ' ')
            .ToArray();
        return string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public static IReadOnlyList<string> StoryLines(IEnumerable<(string Role, string Content)> turns)
    {
        var lines = new List<string>();
        foreach (var (role, content) in turns)
        {
            if (!string.Equals(role, "user", StringComparison.OrdinalIgnoreCase))
                continue;
            if (string.IsNullOrWhiteSpace(content)) continue;
            if (PhotoInterviewLanguage.IsSkipPhrase(content)) continue;
            if (IsDonePhrase(content)) continue;
            if (IsSessionChoicePhrase(content)) continue;
            lines.Add(content.Trim());
        }
        return lines;
    }

    public static IReadOnlyList<string> StoryLines(Conversation conversation) =>
        StoryLines(conversation.Turns.Select(t => (t.Role, t.Content)));

    public static string StoryContent(IEnumerable<(string Role, string Content)> turns) =>
        string.Join("\n\n", StoryLines(turns));

    public static string StoryContent(Conversation conversation) =>
        StoryContent(conversation.Turns.Select(t => (t.Role, t.Content)));

    public static bool IsWorthSaving(IEnumerable<(string Role, string Content)> turns) =>
        StoryLines(turns).Any(l => l.Length >= 12);

    public static bool IsWorthSaving(Conversation conversation) =>
        IsWorthSaving(conversation.Turns.Select(t => (t.Role, t.Content)));

    public static string SuggestTitle(IEnumerable<(string Role, string Content)> turns, string? conversationTitle = null)
    {
        if (!string.IsNullOrWhiteSpace(conversationTitle))
        {
            var title = conversationTitle.Trim();
            if (title.StartsWith("Photo:", StringComparison.OrdinalIgnoreCase))
            {
                var photo = title["Photo:".Length..].Trim();
                if (photo.Length > 0)
                    return TruncateTitle(photo);
            }
        }

        var first = StoryLines(turns).FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(first))
            return TruncateTitle(FirstSentence(first));

        return "A story from Aria";
    }

    public static string SuggestTitle(Conversation conversation) =>
        SuggestTitle(conversation.Turns.Select(t => (t.Role, t.Content)), conversation.Title);

    public static int? DetectYear(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var m = YearRx.Match(text);
        return m.Success && int.TryParse(m.Groups[1].Value, out var year) ? year : null;
    }

    public static IReadOnlyList<string> DetectPersonNames(string text, IEnumerable<string>? knownNames = null)
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text))
            return found;

        if (knownNames is not null)
        {
            foreach (var name in knownNames)
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                var trimmed = name.Trim();
                if (trimmed.Length < 2) continue;
                // Word boundary so short names (Al, Ed) do not match inside other words.
                if (HasNameToken(text, trimmed) && seen.Add(trimmed))
                    found.Add(trimmed);
            }
        }

        foreach (Match match in NamedRx.Matches(text))
        {
            var n = match.Groups[1].Value.Trim();
            if (n.Length >= 2 && seen.Add(n))
                found.Add(n);
        }

        foreach (Match match in RelationNameRx.Matches(text))
        {
            var n = match.Groups[1].Value.Trim();
            if (n.Length >= 2 && seen.Add(n))
                found.Add(char.ToUpperInvariant(n[0]) + n[1..]);
        }

        return found;
    }

    public static IReadOnlyList<string> TopicTags(IEnumerable<(string FactType, string Statement)> facts)
    {
        var tags = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (type, statement) in facts)
        {
            if (string.IsNullOrWhiteSpace(statement)) continue;
            string? tag = type.Trim().ToLowerInvariant() switch
            {
                "place" => TruncateTitle(GuessLabel(statement), 32),
                "event" => TruncateTitle(FirstSentence(statement), 32),
                _ => null
            };
            if (!string.IsNullOrWhiteSpace(tag) && seen.Add(tag))
                tags.Add(tag);
            if (tags.Count >= 4) break;
        }
        return tags;
    }

    public static string StubContent { get; } = "A short note from this session with Aria.";


    static bool HasNameToken(string text, string name) =>
        Regex.IsMatch(text, $@"\b{Regex.Escape(name)}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static string FirstSentence(string text)
    {
        var t = text.Trim();
        var idx = t.IndexOfAny(['.', '!', '?']);
        if (idx > 12 && idx < 90)
            return t[..(idx + 1)].Trim();
        return t;
    }

    static string GuessLabel(string statement)
    {
        var m = Regex.Match(statement, @"\b([A-Z][a-z]+(?:\s+[A-Z][a-z]+)*)\b");
        return m.Success ? m.Groups[1].Value : FirstSentence(statement);
    }

    static string TruncateTitle(string text, int max = 80)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= max) return line;
        return line[..(max - 1)].TrimEnd() + "…";
    }
}

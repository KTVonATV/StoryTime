namespace StoryTime.Web.Services;

public enum AriaSessionChoice
{
    Unknown,
    Continue,
    Fresh
}

public enum AriaStoryMode
{
    Unknown,
    Story,
    Interview,
    Photo
}

/// <summary>
/// Spoken opening of an Aria session: continue vs new, then story vs interview vs photo.
/// Kept off the page so tests can cover phrasing without driving the mic.
/// </summary>
public static class AriaSessionIntent
{
    public const string SessionPrompt =
        "Would you like to continue your last session, or start a new one?";

    public const string ModePrompt =
        "Would you like to tell a story, be interviewed, or look at a photograph?";

    public const string ModePromptNoPhoto =
        "Would you like to tell a story, or have me interview you?";

    public const string RepeatPrompt =
        "I didn’t catch that. Please say it again.";

    public const string NoPhotoPrompt =
        "I don’t have a new photograph ready. Would you like to tell a story, or have me interview you?";

    public const string StoryOpening =
        "I’m listening. Tell me the story in your own words — I’ll follow along.";

    public static AriaSessionChoice ParseSession(string? text)
    {
        var t = Normalize(text);
        if (t.Length == 0) return AriaSessionChoice.Unknown;

        if (ContainsAny(t, "new one", "new session", "start new", "start a new", "start over",
                "fresh", "from scratch", "another session"))
            return AriaSessionChoice.Fresh;
        if (t is "new" or "no" or "nope")
            return AriaSessionChoice.Fresh;

        if (ContainsAny(t, "continue", "resume", "last session", "last one", "pick up",
                "keep going", "where we left", "unfinished"))
            return AriaSessionChoice.Continue;
        if (t is "yes" or "yeah" or "yep" or "sure" or "ok" or "okay")
            return AriaSessionChoice.Continue;

        return AriaSessionChoice.Unknown;
    }

    /// <summary>
    /// Free-text that is clearly a story answer, not a continue/new choice.
    /// Used so typed narrative is not trapped in the resume-vs-new gate loop.
    /// </summary>
    public static bool LooksLikeStoryStart(string? text)
    {
        var t = Normalize(text);
        if (t.Length == 0) return false;
        if (ParseSession(t) != AriaSessionChoice.Unknown) return false;
        var words = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return t.Length >= 24 || words.Length >= 5;
    }

    public static AriaStoryMode ParseMode(string? text)
    {
        var t = Normalize(text);
        if (t.Length == 0) return AriaStoryMode.Unknown;

        if (ContainsAny(t, "photo", "photograph", "picture", "pic", "image"))
            return AriaStoryMode.Photo;

        if (ContainsAny(t, "interview", "ask me", "question", "you ask", "quiz"))
            return AriaStoryMode.Interview;

        if (ContainsAny(t, "story", "tell", "my own words", "just talk", "i'll talk",
                "ill talk", "free", "narrate"))
            return AriaStoryMode.Story;

        return AriaStoryMode.Unknown;
    }

    static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var chars = text.Trim().ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) || c == ' ' || c == '\'' ? c : ' ')
            .ToArray();
        return string.Join(' ', new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    static bool ContainsAny(string text, params string[] needles) =>
        needles.Any(n => text.Contains(n, StringComparison.Ordinal));
}

using System.Text.RegularExpressions;
using StoryTime.Domain.Entities;

namespace StoryTime.Domain.Services;

/// <summary>
/// Photo-led interview language: skip vs story, and event/scene questions about THIS picture.
/// </summary>
public static class PhotoInterviewLanguage
{
    private static readonly Regex Noise = new(@"[^\w\s']+", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    private static readonly string[] ExactSkipPhrases =
    [
        "skip", "skip it", "skip this", "skip this one", "skip this photo", "skip this picture",
        "another picture", "another photo", "not this one", "not that one",
        "pick a new one", "pick another", "pick another one", "pick a new picture", "pick a new photo",
        "different photo", "different picture", "next photo", "next picture",
        "not this picture", "not this photo",
        "lets pick another picture", "lets look at another picture",
        "lets pick another photo", "lets look at another photo"
    ];

    private static readonly Regex SkipCommand = new(
        @"^(please\s+)?((can|could)\s+we\s+|lets\s+|let us\s+)?(look at |pick |see |show |skip )?(another picture|another photo|a different picture|a different photo|a new picture|a new photo|the next picture|the next photo|this one|this picture|this photo)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsSkipPhrase(string? text)
    {
        var t = Normalize(text);
        if (t.Length == 0) return false;

        foreach (var phrase in ExactSkipPhrases)
        {
            if (t == phrase)
                return true;
        }

        // Command-shaped skip only — do not treat a story that mentions
        // "another picture" in passing as a skip.
        var words = t.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length <= 8 && SkipCommand.IsMatch(t))
            return true;

        return false;
    }

    public static string OpeningQuestion(MediaAsset? media, bool cognitiveSupport)
    {
        if (cognitiveSupport)
            return "What was happening the day this picture was taken?";
        if (!string.IsNullOrWhiteSpace(media?.LocationLabel))
            return $"Who is in this picture, and what was happening that day at {media.LocationLabel}?";
        return "Who is in this picture, where was it taken, and what was happening that day?";
    }

    public static IReadOnlyList<string> FollowUps(MediaAsset? media, bool cognitiveSupport)
    {
        var list = new List<string>
        {
            "What happened just before this was taken?",
            "Who else was there with you in this scene?"
        };
        if (!cognitiveSupport)
            list.Add("What happened after this moment?");
        if (!string.IsNullOrWhiteSpace(media?.LocationLabel))
            list.Add($"What made {media.LocationLabel} special that day?");
        return list;
    }

    public static IReadOnlyList<string> QuestionsFor(MediaAsset? media, bool cognitiveSupport)
    {
        var questions = new List<string> { OpeningQuestion(media, cognitiveSupport) };
        questions.AddRange(FollowUps(media, cognitiveSupport));
        return questions;
    }

    public const string ExhaustedMessage =
        "That's all the unused pictures I have for now. You can add more from your libraries, or we can wrap up.";

    public const string SkipAck = "Okay — let's look at another picture.";

    public static string StoryTranscript(Conversation conversation)
    {
        var parts = conversation.Turns
            .Where(t => string.Equals(t.Role, "user", StringComparison.OrdinalIgnoreCase)
                        && !IsSkipPhrase(t.Content)
                        && !string.IsNullOrWhiteSpace(t.Content))
            .Select(t => t.Content.Trim());
        return string.Join("\n", parts);
    }

    public static bool HasStoryTurns(Conversation conversation) =>
        conversation.Turns.Any(t =>
            string.Equals(t.Role, "user", StringComparison.OrdinalIgnoreCase)
            && !IsSkipPhrase(t.Content)
            && !string.IsNullOrWhiteSpace(t.Content));

    private static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var t = text.Trim().ToLowerInvariant();
        t = t.Replace("'", "'").Replace("'", "'").Replace("'", "");
        t = Noise.Replace(t, " ");
        t = Spaces.Replace(t, " ").Trim();
        return t;
    }
}

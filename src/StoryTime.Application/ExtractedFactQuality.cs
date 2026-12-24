using System.Text.RegularExpressions;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Services;

namespace StoryTime.Application;

public static class ExtractedFactQuality
{
    static readonly Regex RoleLine = new(
        @"^(?i)\s*(assistant|user)\s*:\s*(.*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    static readonly Regex RolePrefixAnywhere = new(
        @"(?im)(?:^|\n)\s*(assistant|user)\s*:",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsUseful(ExtractedFact fact) =>
        IsUseful(fact.Statement, fact.Confidence);

    public static bool IsUseful(string? statement, double confidence)
    {
        if (confidence <= 0) return false;
        if (string.IsNullOrWhiteSpace(statement)) return false;
        var text = statement.Trim();
        if (text.Length < 3) return false;
        if (IsPlaceholder(text)) return false;
        if (LooksLikeTranscriptDump(text)) return false;
        // Photo skip / "another picture" commands are not Life Graph claims.
        if (PhotoInterviewLanguage.IsSkipPhrase(text)) return false;
        if (SessionStory.IsDonePhrase(text)) return false;
        return true;
    }

    public static string DedupeKey(string factType, string statement) =>
        $"{factType.Trim().ToLowerInvariant()}|{Normalize(statement)}";

    /// <summary>
    /// True when the statement is a role-prefixed interview turn log (or extraction fence dump),
    /// not a structured Life Graph claim.
    /// </summary>
    public static bool LooksLikeTranscriptDump(string? statement)
    {
        if (string.IsNullOrWhiteSpace(statement)) return false;
        var text = statement.Trim();
        if (text.Contains("USER_TRANSCRIPT", StringComparison.OrdinalIgnoreCase))
            return true;
        if (text.Contains("END_USER_TRANSCRIPT", StringComparison.OrdinalIgnoreCase))
            return true;

        var roles = RolePrefixAnywhere.Matches(text);
        if (roles.Count == 0) return false;

        var sawAssistant = false;
        var sawUser = false;
        foreach (Match m in roles)
        {
            var role = m.Groups[1].Value;
            if (role.Equals("assistant", StringComparison.OrdinalIgnoreCase)) sawAssistant = true;
            if (role.Equals("user", StringComparison.OrdinalIgnoreCase)) sawUser = true;
        }

        // Interleaved assistant:/user: turn logs — the History bug shape.
        if (sawAssistant && sawUser) return true;
        // A claim that opens with a role label is still a transcript line, not a fact.
        return RoleLine.IsMatch(text);
    }

    /// <summary>
    /// Prefer narrator/user lines when a Complete() transcript still carries role prefixes.
    /// </summary>
    public static string? ClaimTextFromTranscript(string? transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript)) return null;
        var text = transcript.Trim();
        if (!LooksLikeTranscriptDump(text) && !RoleLine.IsMatch(text) && !RolePrefixAnywhere.IsMatch(text))
        {
            var plain = CollapseWhitespace(text);
            if (PhotoInterviewLanguage.IsSkipPhrase(plain) || SessionStory.IsDonePhrase(plain))
                return null;
            return plain;
        }

        var lines = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var m = RoleLine.Match(line);
            if (m.Success)
            {
                if (m.Groups[1].Value.Equals("user", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(m.Groups[2].Value))
                {
                    var userLine = m.Groups[2].Value.Trim();
                    if (PhotoInterviewLanguage.IsSkipPhrase(userLine) || SessionStory.IsDonePhrase(userLine))
                        continue;
                    lines.Add(userLine);
                }
                continue;
            }
            if (line.Contains("USER_TRANSCRIPT", StringComparison.OrdinalIgnoreCase)
                || line.Contains("END_USER_TRANSCRIPT", StringComparison.OrdinalIgnoreCase)
                || line is "```" or "~~~")
                continue;
            lines.Add(line);
        }

        if (lines.Count == 0) return null;
        return CollapseWhitespace(string.Join(" ", lines));
    }

    /// <summary>Truncate on a word boundary so History never shows a mid-word cutoff.</summary>
    public static string? ClipForClaim(string? text, int max = 280)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = CollapseWhitespace(text);
        if (t.Length <= max) return t;

        var slice = t[..max];
        var lastSpace = slice.LastIndexOf(' ');
        if (lastSpace >= Math.Max(12, max / 2))
            slice = slice[..lastSpace];
        else
        {
            // No safe space — back up to last letter/digit boundary if present.
            var i = slice.Length - 1;
            while (i > 0 && char.IsLetterOrDigit(slice[i])) i--;
            if (i >= Math.Max(12, max / 2))
                slice = slice[..(i + 1)];
        }

        return slice.TrimEnd(' ', ',', ';', ':', '-', '—', '–') + "…";
    }

    static bool IsPlaceholder(string text)
    {
        if (text.Contains("none stated", StringComparison.OrdinalIgnoreCase))
            return true;
        return text.Equals("none", StringComparison.OrdinalIgnoreCase)
            || text.Equals("n/a", StringComparison.OrdinalIgnoreCase)
            || text.Equals("na", StringComparison.OrdinalIgnoreCase)
            || text.Equals("unknown", StringComparison.OrdinalIgnoreCase)
            || text.Equals("null", StringComparison.OrdinalIgnoreCase)
            || text.Equals("not specified", StringComparison.OrdinalIgnoreCase);
    }

    static string Normalize(string statement) =>
        Regex.Replace(statement.Trim().ToLowerInvariant(), @"\s+", " ");

    static string CollapseWhitespace(string text) =>
        Regex.Replace(text.Trim(), @"\s+", " ");
}

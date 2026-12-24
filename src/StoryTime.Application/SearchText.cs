using System.Text.RegularExpressions;

namespace StoryTime.Application;

/// <summary>
/// Shared query tokenization and snippet cleanup for archive search.
/// Keep SQL prefilter (Infrastructure.TextSearch) and lexical Score in sync via these helpers.
/// </summary>
public static partial class SearchText
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "and", "or", "of", "to", "in", "on", "for", "is", "are", "was", "were",
        "be", "been", "me", "my", "i", "we", "you", "your", "tell", "every", "about", "what",
        "with", "from", "that", "this", "involving", "story", "stories", "all", "any", "how",
        "when", "where", "who", "why", "did", "does", "do", "into", "over", "under",
        "show", "find", "please", "give"
    };

    /// <summary>
    /// Charter-style related terms so “Show every fishing trip” can still reach lake/swim stories
    /// when bag-of-words embeddings share no tokens (Deterministic AI cosine ≈ 0).
    /// Keep this narrow — only themes the charter and demo archive already use.
    /// </summary>
    private static readonly Dictionary<string, string[]> RelatedTerms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["fishing"] = ["fish", "lake", "swim", "swimming", "swam", "boat", "angler", "rod", "catch", "loon"],
        ["fish"] = ["fishing", "lake", "swim", "swimming", "swam", "boat", "catch"],
        ["angler"] = ["fishing", "fish", "lake", "boat"],
    };

    private const int MaxSearchTokens = 12;

    /// <summary>Strip LIKE wildcards so user input cannot widen the pattern.</summary>
    public static string Sanitize(string query) =>
        query.Replace("%", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal).Trim();

    /// <summary>
    /// Significant tokens for SQL prefilter and lexical scoring (stop words / short tokens dropped),
    /// plus a small related-term expansion for charter themes.
    /// </summary>
    public static IReadOnlyList<string> Tokens(string query)
    {
        var baseTokens = Sanitize(query)
            .Split([' ', '\t', '\r', '\n', ',', '.', '?', '!', ';', ':'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Sanitize)
            .Where(t => t.Length >= 3 && !StopWords.Contains(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (baseTokens.Count == 0)
        {
            var fallback = Sanitize(query);
            return fallback.Length >= 2 ? [fallback] : [];
        }

        var expanded = new List<string>(MaxSearchTokens);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string token)
        {
            if (expanded.Count >= MaxSearchTokens) return;
            if (token.Length < 3 || StopWords.Contains(token)) return;
            if (!seen.Add(token)) return;
            expanded.Add(token);
        }

        foreach (var t in baseTokens)
            Add(t);

        foreach (var t in baseTokens)
        {
            if (!RelatedTerms.TryGetValue(t, out var related)) continue;
            foreach (var r in related)
                Add(r);
        }

        return expanded;
    }

    /// <summary>Human-readable excerpt: strip role labels and light markdown, then truncate.</summary>
    public static string PlainSnippet(string? text, int max = 160)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var plain = StripMarkdown(StripRolePrefixes(text)).Trim();
        if (plain.Length == 0) return "";
        return plain.Length <= max ? plain : plain[..(max - 3)] + "...";
    }

    /// <summary>
    /// Remove interview turn labels (assistant:/user:/…) while keeping the spoken text.
    /// Handles both newline-separated transcripts and single-line collapsed dumps.
    /// </summary>
    public static string StripRolePrefixes(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var s = RolePrefixRegex().Replace(text, " ");
        return WhitespaceRegex().Replace(s, " ").Trim();
    }

    public static string StripMarkdown(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var s = text;
        // Fenced / inline code
        s = FenceRegex().Replace(s, " ");
        s = InlineCodeRegex().Replace(s, "$1");
        // Headings, blockquotes
        s = HeadingRegex().Replace(s, "");
        s = BlockQuoteRegex().Replace(s, "");
        // Bold / italic / strike
        s = BoldItalicRegex().Replace(s, "$2");
        s = StrikeRegex().Replace(s, "$1");
        // Links / images: keep label
        s = ImageRegex().Replace(s, "$1");
        s = LinkRegex().Replace(s, "$1");
        // Residual emphasis markers and collapse whitespace
        s = ResidualMarkersRegex().Replace(s, "");
        s = WhitespaceRegex().Replace(s, " ");
        return s.Trim();
    }

    /// <summary>assistant:/user:/system:/aria:/narrator: at line start or after whitespace.</summary>
    [GeneratedRegex(@"(?im)(?:^|(?<=\s))(?:assistant|user|system|aria|narrator)\s*:")]
    private static partial Regex RolePrefixRegex();

    [GeneratedRegex(@"```[\s\S]*?```", RegexOptions.Multiline)]
    private static partial Regex FenceRegex();

    [GeneratedRegex(@"`([^`]+)`")]
    private static partial Regex InlineCodeRegex();

    [GeneratedRegex(@"^#{1,6}\s*", RegexOptions.Multiline)]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"^>\s?", RegexOptions.Multiline)]
    private static partial Regex BlockQuoteRegex();

    [GeneratedRegex(@"(\*\*\*|___|\*\*|__|\*|_|\~\~)(.+?)\1")]
    private static partial Regex BoldItalicRegex();

    [GeneratedRegex(@"~~(.+?)~~")]
    private static partial Regex StrikeRegex();

    [GeneratedRegex(@"!\[([^\]]*)\]\([^)]+\)")]
    private static partial Regex ImageRegex();

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]+\)")]
    private static partial Regex LinkRegex();

    [GeneratedRegex(@"[*_#`~]")]
    private static partial Regex ResidualMarkersRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}

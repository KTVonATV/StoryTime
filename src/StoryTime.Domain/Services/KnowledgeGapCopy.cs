namespace StoryTime.Domain.Services;

/// <summary>
/// Plain-language copy for coverage / knowledge-gap topics shown in the UI.
/// </summary>
public static class KnowledgeGapCopy
{
    const string LegacySparsePrefix = "Sparse domain:";

    /// <summary>Human topic for a thin Life Graph domain key (people, relationships, …).</summary>
    public static string SparseDomainTopic(string domain)
    {
        var key = (domain ?? string.Empty).Trim().ToLowerInvariant();
        return key switch
        {
            "people" => "People in your life",
            "events" => "Life events worth capturing",
            "memories" => "Everyday memories",
            "beliefs" => "Beliefs and convictions",
            "conversations" => "Stories still untold",
            "relationships" => "Your closest relationships",
            _ => string.IsNullOrWhiteSpace(domain) ? "A thin spot in your archive" : $"More about {domain.Trim()}"
        };
    }

    /// <summary>Mid-sentence phrase for descriptions (lowercase where natural).</summary>
    public static string DomainPhrase(string domain)
    {
        var key = (domain ?? string.Empty).Trim().ToLowerInvariant();
        return key switch
        {
            "people" => "the people in your life",
            "events" => "life events",
            "memories" => "everyday memories",
            "beliefs" => "your beliefs",
            "conversations" => "family stories",
            "relationships" => "your closest relationships",
            _ => string.IsNullOrWhiteSpace(domain) ? "this part of your life" : domain.Trim()
        };
    }

    /// <summary>
    /// Rewrites legacy "Sparse domain: …" topics (and leaves other topics unchanged).
    /// </summary>
    public static string HumanizeTopic(string? topic)
    {
        if (string.IsNullOrWhiteSpace(topic))
            return string.Empty;
        var trimmed = topic.Trim();
        if (trimmed.StartsWith(LegacySparsePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var domain = trimmed[LegacySparsePrefix.Length..].Trim();
            return SparseDomainTopic(domain);
        }
        return trimmed;
    }
}

public static class CoverageResolutionCopy
{
    /// <summary>
    /// Human label for a stored resolver id (AutoCoverage, AutoMemory, Manual, …).
    /// The ids stay in the database; only the UI text changes (#64).
    /// </summary>
    public static string Label(string? resolutionKind) => (resolutionKind ?? string.Empty).Trim() switch
    {
        "" => "Resolved",
        "Manual" => "Marked resolved",
        "AutoCoverage" => "Resolved automatically",
        "AutoInterview" => "Resolved from an Aria interview",
        "AutoMemory" => "Resolved from a saved memory",
        "AutoEvent" => "Resolved from a life event",
        "AutoClaim" => "Resolved from a reviewed fact",
        var other when other.StartsWith("Auto", StringComparison.OrdinalIgnoreCase) => "Resolved automatically",
        var other => LooksLikeIdentifier(other) ? "Resolved" : other
    };

    static bool LooksLikeIdentifier(string s) =>
        !s.Contains(' ') && s.Any(char.IsUpper) && s.Skip(1).Any(char.IsUpper);
}

using Microsoft.EntityFrameworkCore;
using StoryTime.Application;
using StoryTime.Infrastructure.Persistence;

namespace StoryTime.Infrastructure.Repositories;

internal static class TextSearch
{
    public static bool IsNpgsql(StoryTimeDbContext db) =>
        db.Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Strip LIKE wildcards so user input cannot widen the pattern.</summary>
    public static string Sanitize(string query) => SearchText.Sanitize(query);

    public static string LikePattern(string sanitized) => $"%{sanitized}%";

    /// <summary>Significant tokens for SQL prefilter (stop words / short tokens dropped).</summary>
    public static IReadOnlyList<string> Tokens(string query) => SearchText.Tokens(query);
}

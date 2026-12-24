namespace StoryTime.Infrastructure.Persistence;

/// <summary>
/// Names and predicate for the "one Active membership per person per family" index.
/// Shared by the model and the migration so the two cannot drift apart.
/// </summary>
public static class FamilyMembershipIndexes
{
    /// <summary>The original non-unique lookup index (kept).</summary>
    public const string Lookup = "IX_FamilyMemberships_FamilyArchiveId_UserId";

    public const string ActiveUnique = "IX_FamilyMemberships_FamilyArchiveId_UserId_Active";

    /// <summary>
    /// Invited rows may carry an empty UserId (and may sit beside an Active row until cleaned up),
    /// so only Active rows with a real user id are constrained.
    /// </summary>
    public const string ActiveUniqueFilter = "\"Status\" = 'Active' AND \"UserId\" <> ''";

    /// <summary>
    /// Deletes redundant Active rows, one survivor per (family, user). The survivor is the strongest
    /// role (Owner, then Contributor, then Viewer), then the earliest AcceptedAt (falling back to CreatedAt),
    /// then the earliest CreatedAt, then the lowest Id. Nothing references FamilyMemberships.Id by foreign key,
    /// and Invited rows (whose ids are in emailed invite links) are never touched.
    /// </summary>
    public const string DedupeActiveSql = """
        DELETE FROM "FamilyMemberships" AS m
        USING (
            SELECT "Id",
                   ROW_NUMBER() OVER (
                       PARTITION BY "FamilyArchiveId", "UserId"
                       ORDER BY CASE "Role" WHEN 'Owner' THEN 0 WHEN 'Contributor' THEN 1 ELSE 2 END,
                                COALESCE("AcceptedAt", "CreatedAt"),
                                "CreatedAt",
                                "Id") AS rn
            FROM "FamilyMemberships"
            WHERE "Status" = 'Active' AND "UserId" <> ''
        ) AS d
        WHERE m."Id" = d."Id" AND d.rn > 1;
        """;
}

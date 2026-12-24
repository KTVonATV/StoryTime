using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;

namespace StoryTime.Application.Services;

/// <summary>
/// One visible row per person. Duplicate Active rows and leftover Invited rows
/// (same user id or email as an existing member) collapse to the strongest membership.
/// </summary>
public static class FamilyMembershipList
{
    public static IReadOnlyList<FamilyMembership> Collapse(IReadOnlyList<FamilyMembership> members)
    {
        if (members.Count <= 1)
            return members;

        var emailToUserId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in members)
        {
            if (string.IsNullOrWhiteSpace(m.UserId) || string.IsNullOrWhiteSpace(m.InvitedEmail))
                continue;
            emailToUserId.TryAdd(m.InvitedEmail, m.UserId);
        }

        return members
            .GroupBy(m => Key(m, emailToUserId), StringComparer.Ordinal)
            .Select(g => g
                .OrderBy(m => m.Status == FamilyMemberStatus.Active ? 0 : 1)
                .ThenBy(m => (int)m.Role)
                .ThenBy(m => m.Id)
                .First())
            .OrderBy(m => (int)m.Role)
            .ThenBy(m => m.InvitedEmail)
            .ThenBy(m => m.Id)
            .ToList();
    }

    private static string Key(FamilyMembership m, IReadOnlyDictionary<string, string> emailToUserId)
    {
        var userId = m.UserId;
        if (string.IsNullOrWhiteSpace(userId)
            && !string.IsNullOrWhiteSpace(m.InvitedEmail)
            && emailToUserId.TryGetValue(m.InvitedEmail, out var mapped))
            userId = mapped;

        if (!string.IsNullOrWhiteSpace(userId))
            return "u:" + userId;
        if (!string.IsNullOrWhiteSpace(m.InvitedEmail))
            return "e:" + m.InvitedEmail.Trim().ToLowerInvariant();
        return "id:" + m.Id.ToString("D");
    }
}

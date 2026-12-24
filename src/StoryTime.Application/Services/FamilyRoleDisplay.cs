using StoryTime.Domain.Enums;

namespace StoryTime.Application.Services;

/// <summary>
/// Product language: Owner is shown as Steward (viewer / contributor / steward).
/// API and persistence keep Owner for compatibility.
/// </summary>
public static class FamilyRoleDisplay
{
    public static string Label(string? role) =>
        string.Equals(role, nameof(FamilyMemberRole.Owner), StringComparison.OrdinalIgnoreCase)
            ? "Steward"
            : string.IsNullOrWhiteSpace(role) ? "Member" : role.Trim();

    public static string Label(FamilyMemberRole role) => Label(role.ToString());
}

using StoryTime.Domain.Common;
using StoryTime.Domain.Enums;

namespace StoryTime.Domain.Entities;

public class FamilyMembership : Entity
{
    public Guid FamilyArchiveId { get; private set; }
    public string UserId { get; private set; } = string.Empty;
    public FamilyMemberRole Role { get; private set; }
    public FamilyMemberStatus Status { get; private set; }
    public string? InvitedByUserId { get; private set; }
    public string? InvitedEmail { get; private set; }
    public DateTimeOffset? AcceptedAt { get; private set; }

    private FamilyMembership() { }

    public static FamilyMembership CreateOwner(Guid familyArchiveId, string userId) =>
        new()
        {
            FamilyArchiveId = familyArchiveId,
            UserId = userId,
            Role = FamilyMemberRole.Owner,
            Status = FamilyMemberStatus.Active,
            AcceptedAt = DateTimeOffset.UtcNow
        };

    public static FamilyMembership Invite(
        Guid familyArchiveId,
        string invitedEmail,
        string invitedByUserId,
        FamilyMemberRole role = FamilyMemberRole.Contributor,
        string? existingUserId = null)
    {
        if (string.IsNullOrWhiteSpace(invitedEmail))
            throw new ArgumentException("Invite email is required.", nameof(invitedEmail));
        if (role == FamilyMemberRole.Owner)
            throw new ArgumentException("Cannot invite as Owner; transfer ownership separately.");

        return new FamilyMembership
        {
            FamilyArchiveId = familyArchiveId,
            UserId = existingUserId ?? string.Empty,
            InvitedEmail = invitedEmail.Trim().ToLowerInvariant(),
            InvitedByUserId = invitedByUserId,
            Role = role,
            Status = FamilyMemberStatus.Invited
        };
    }

    public void Accept(string userId)
    {
        if (Status != FamilyMemberStatus.Invited)
            throw new InvalidOperationException("Only invited memberships can be accepted.");
        if (string.IsNullOrWhiteSpace(userId))
            throw new ArgumentException("User id is required.", nameof(userId));

        UserId = userId;
        Status = FamilyMemberStatus.Active;
        AcceptedAt = DateTimeOffset.UtcNow;
        Touch();
    }

    /// <summary>Hands the family to this member when its owner leaves.</summary>
    public void BecomeOwner()
    {
        if (Status != FamilyMemberStatus.Active)
            throw new InvalidOperationException("Only an active member can become the owner.");
        Role = FamilyMemberRole.Owner;
        Touch();
    }

    public void ChangeRole(FamilyMemberRole role)
    {
        if (role == FamilyMemberRole.Owner && Role != FamilyMemberRole.Owner)
            throw new InvalidOperationException("Use ownership transfer to assign Owner.");
        Role = role;
        Touch();
    }
}

using System.Security.Claims;
using StoryTime.Application.Services;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;

namespace StoryTime.Application.Security;

/// <summary>
/// Enforces archive tenant isolation for personal ownership and family memberships.
/// The public demo archive is never reachable through authenticated archive routes.
/// </summary>
public class ArchiveAccessService
{
    private readonly IArchiveRepository _archives;
    private readonly IFamilyMembershipRepository _memberships;
    private readonly ISystemSettingRepository _settings;

    public ArchiveAccessService(
        IArchiveRepository archives,
        IFamilyMembershipRepository memberships,
        ISystemSettingRepository settings)
    {
        _archives = archives;
        _memberships = memberships;
        _settings = settings;
    }

    public static string? GetUserId(ClaimsPrincipal user) =>
        user.FindFirst(ClaimTypes.NameIdentifier)?.Value
        ?? user.FindFirst("sub")?.Value;

    public async Task<bool> IsPublicDemoArchiveAsync(Guid archiveId, CancellationToken ct = default)
    {
        if (archiveId == Guid.Empty) return false;
        var setting = await _settings.GetByKeyAsync(PublicDemoService.ArchiveIdSettingKey, ct);
        if (setting is null) return false;
        var raw = setting.ValueJson.Trim().Trim('"');
        return Guid.TryParse(raw, out var id) && id == archiveId;
    }

    public async Task<bool> UserCanAccessArchiveAsync(
        ClaimsPrincipal user,
        Guid archiveId,
        FamilyMemberRole minimumFamilyRole = FamilyMemberRole.Viewer,
        CancellationToken ct = default)
    {
        var userId = GetUserId(user);
        if (string.IsNullOrWhiteSpace(userId) || archiveId == Guid.Empty)
            return false;

        // Public sample archive is read-only via /api/demo — never through tenant routes.
        if (await IsPublicDemoArchiveAsync(archiveId, ct))
            return false;

        var archive = await _archives.GetByIdAsync(archiveId, ct);
        if (archive is null) return false;

        // Personal: only the owning user. Family: active membership at or above minimum role.
        if (archive.Kind == ArchiveKind.Personal)
            return string.Equals(archive.OwnerUserId, userId, StringComparison.Ordinal);

        if (archive.Kind != ArchiveKind.Family)
            return false;

        // Family archive OwnerUserId is the creating user; treat as Owner.
        if (string.Equals(archive.OwnerUserId, userId, StringComparison.Ordinal)
            && RoleRank(FamilyMemberRole.Owner) >= RoleRank(minimumFamilyRole))
            return true;

        var membership = await _memberships.GetActiveAsync(archiveId, userId, ct);
        return membership is not null && RoleRank(membership.Role) >= RoleRank(minimumFamilyRole);
    }

    /// <summary>Legacy name — now means can access (own personal or active family membership).</summary>
    public Task<bool> UserOwnsArchiveAsync(ClaimsPrincipal user, Guid archiveId, CancellationToken ct = default) =>
        UserCanAccessArchiveAsync(user, archiveId, FamilyMemberRole.Viewer, ct);

    public async Task EnsureOwnsAsync(ClaimsPrincipal user, Guid archiveId, CancellationToken ct = default)
    {
        if (!await UserCanAccessArchiveAsync(user, archiveId, FamilyMemberRole.Viewer, ct))
            throw new UnauthorizedAccessException("Archive not found or access denied.");
    }

    public async Task EnsureCanContributeAsync(ClaimsPrincipal user, Guid archiveId, CancellationToken ct = default)
    {
        if (!await UserCanAccessArchiveAsync(user, archiveId, FamilyMemberRole.Contributor, ct))
            throw new UnauthorizedAccessException("Archive not found or contribute access denied.");
    }

    /// <summary>
    /// Personal: OwnerUserId must match. Family: Owner membership (not merely Contributor).
    /// </summary>
    public async Task EnsureOwnerAsync(ClaimsPrincipal user, Guid archiveId, CancellationToken ct = default)
    {
        if (!await UserCanAccessArchiveAsync(user, archiveId, FamilyMemberRole.Owner, ct))
            throw new UnauthorizedAccessException("Archive not found or owner access denied.");
    }

    private static int RoleRank(FamilyMemberRole role) => role switch
    {
        FamilyMemberRole.Owner => 3,
        FamilyMemberRole.Contributor => 2,
        FamilyMemberRole.Viewer => 1,
        _ => 0
    };
}

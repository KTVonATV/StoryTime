using Microsoft.EntityFrameworkCore;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Infrastructure.Persistence;

namespace StoryTime.Infrastructure.Repositories;

public class ArchiveRepository(StoryTimeDbContext db) : IArchiveRepository
{
    public Task<Archive?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        db.Archives.FirstOrDefaultAsync(a => a.Id == id, ct);

    public async Task<IReadOnlyList<Archive>> ListForOwnerAsync(string ownerUserId, CancellationToken ct = default) =>
        await db.Archives.AsNoTracking().Where(a => a.OwnerUserId == ownerUserId).OrderByDescending(a => a.CreatedAt).ToListAsync(ct);

    public async Task<IReadOnlyList<Archive>> ListAccessibleAsync(string userId, CancellationToken ct = default)
    {
        var personalAndOwned = await db.Archives.AsNoTracking()
            .Where(a => a.OwnerUserId == userId)
            .ToListAsync(ct);

        var familyIds = await db.FamilyMemberships.AsNoTracking()
            .Where(m => m.UserId == userId && m.Status == FamilyMemberStatus.Active)
            .Select(m => m.FamilyArchiveId)
            .ToListAsync(ct);

        var families = familyIds.Count == 0
            ? []
            : await db.Archives.AsNoTracking().Where(a => familyIds.Contains(a.Id)).ToListAsync(ct);

        return personalAndOwned
            .Concat(families)
            .GroupBy(a => a.Id)
            .Select(g => g.First())
            .OrderByDescending(a => a.CreatedAt)
            .ToList();
    }

    public Task<Archive?> GetPersonalForOwnerAsync(string ownerUserId, CancellationToken ct = default) =>
        db.Archives.FirstOrDefaultAsync(a => a.OwnerUserId == ownerUserId && a.Kind == ArchiveKind.Personal, ct);

    public async Task AddAsync(Archive archive, CancellationToken ct = default) => await db.Archives.AddAsync(archive, ct);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class FamilyMembershipRepository(StoryTimeDbContext db) : IFamilyMembershipRepository
{
    public Task<FamilyMembership?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        db.FamilyMemberships.FirstOrDefaultAsync(m => m.Id == id, ct);

    public Task<FamilyMembership?> GetActiveAsync(Guid familyArchiveId, string userId, CancellationToken ct = default) =>
        db.FamilyMemberships
            .OrderBy(m => m.Role)
            .FirstOrDefaultAsync(
                m => m.FamilyArchiveId == familyArchiveId && m.UserId == userId && m.Status == FamilyMemberStatus.Active, ct);

    public async Task<IReadOnlyList<FamilyMembership>> ListForUserAsync(string userId, CancellationToken ct = default) =>
        await db.FamilyMemberships.AsNoTracking()
            .Where(m => m.UserId == userId)
            .OrderByDescending(m => m.CreatedAt)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<FamilyMembership>> ListForFamilyAsync(Guid familyArchiveId, CancellationToken ct = default) =>
        await db.FamilyMemberships.AsNoTracking()
            .Where(m => m.FamilyArchiveId == familyArchiveId)
            // Someone waiting out their account deletion is hidden, and comes back if they restore it.
            .Where(m => !db.Users.Any(u => u.Id == m.UserId && u.DeletionRequestedAt != null))
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<FamilyMembership>> ListPendingInvitesForEmailAsync(string email, CancellationToken ct = default)
    {
        var normalized = email.Trim().ToLowerInvariant();
        return await db.FamilyMemberships.AsNoTracking()
            .Where(m => m.Status == FamilyMemberStatus.Invited && m.InvitedEmail == normalized)
            .ToListAsync(ct);
    }

    public async Task AddAsync(FamilyMembership membership, CancellationToken ct = default) =>
        await db.FamilyMemberships.AddAsync(membership, ct);

    public void Remove(FamilyMembership membership) => db.FamilyMemberships.Remove(membership);

    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class StoryShareRepository(StoryTimeDbContext db) : IStoryShareRepository
{
    public Task<StoryShare?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        db.StoryShares.FirstOrDefaultAsync(s => s.Id == id, ct);

    public async Task<IReadOnlyList<StoryShare>> ListForFamilyAsync(Guid familyArchiveId, CancellationToken ct = default) =>
        await db.StoryShares.AsNoTracking()
            .Where(s => s.TargetFamilyArchiveId == familyArchiveId)
            .Where(s => !db.Users.Any(u => u.Id == s.SharedByUserId && u.DeletionRequestedAt != null))
            .OrderByDescending(s => s.SharedAt)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<StoryShare>> ListForSourceAsync(Guid sourceArchiveId, CancellationToken ct = default) =>
        await db.StoryShares.AsNoTracking()
            .Where(s => s.SourceArchiveId == sourceArchiveId)
            .OrderByDescending(s => s.SharedAt)
            .ToListAsync(ct);

    public Task<bool> ExistsAsync(
        Guid sourceArchiveId,
        string sourceEntityType,
        Guid sourceEntityId,
        Guid targetFamilyArchiveId,
        CancellationToken ct = default) =>
        db.StoryShares.AnyAsync(s =>
            s.SourceArchiveId == sourceArchiveId
            && s.SourceEntityType == sourceEntityType
            && s.SourceEntityId == sourceEntityId
            && s.TargetFamilyArchiveId == targetFamilyArchiveId, ct);

    public async Task AddAsync(StoryShare share, CancellationToken ct = default) => await db.StoryShares.AddAsync(share, ct);
    public void Remove(StoryShare share) => db.StoryShares.Remove(share);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class UserSettingsRepository(StoryTimeDbContext db) : IUserSettingsRepository
{
    public Task<UserSettings?> GetByUserIdAsync(string userId, CancellationToken ct = default) =>
        db.UserSettings.FirstOrDefaultAsync(s => s.UserId == userId, ct);

    public async Task AddAsync(UserSettings settings, CancellationToken ct = default) => await db.UserSettings.AddAsync(settings, ct);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class SystemSettingRepository(StoryTimeDbContext db) : ISystemSettingRepository
{
    public Task<SystemSetting?> GetByKeyAsync(string key, CancellationToken ct = default) =>
        db.SystemSettings.FirstOrDefaultAsync(s => s.Key == key, ct);

    public async Task<IReadOnlyList<SystemSetting>> ListAsync(CancellationToken ct = default) =>
        await db.SystemSettings.AsNoTracking().OrderBy(s => s.Key).ToListAsync(ct);

    public async Task AddAsync(SystemSetting setting, CancellationToken ct = default) => await db.SystemSettings.AddAsync(setting, ct);
    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

public class PhotoLibraryConnectionRepository(StoryTimeDbContext db) : IPhotoLibraryConnectionRepository
{
    public Task<PhotoLibraryConnection?> GetByIdAsync(Guid archiveId, Guid id, CancellationToken ct = default) =>
        db.PhotoLibraryConnections.FirstOrDefaultAsync(c => c.ArchiveId == archiveId && c.Id == id, ct);

    public Task<PhotoLibraryConnection?> GetByProviderAsync(Guid archiveId, MediaProviderKind provider, CancellationToken ct = default) =>
        db.PhotoLibraryConnections.FirstOrDefaultAsync(c => c.ArchiveId == archiveId && c.Provider == provider, ct);

    public async Task<IReadOnlyList<PhotoLibraryConnection>> ListAsync(Guid archiveId, CancellationToken ct = default) =>
        await db.PhotoLibraryConnections.Where(c => c.ArchiveId == archiveId).OrderBy(c => c.Provider).ToListAsync(ct);

    public async Task AddAsync(PhotoLibraryConnection connection, CancellationToken ct = default) =>
        await db.PhotoLibraryConnections.AddAsync(connection, ct);

    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

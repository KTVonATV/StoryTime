using System.Reflection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StoryTime.Application;
using StoryTime.Application.DTOs;
using StoryTime.Application.Email;
using StoryTime.Domain.Common;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Infrastructure.Media;
using StoryTime.Infrastructure.Persistence;

namespace StoryTime.Infrastructure.Auth;

/// <summary>
/// Lets people delete their own account. The account closes at once, its data is held for
/// <see cref="HoldPeriod"/> so the person can change their mind, and then it is removed for good.
/// </summary>
public class AccountDeletionService(
    StoryTimeDbContext db,
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    PhotoLibraryService media,
    IEmailSender email,
    IEmailSettingsProvider emailSettings,
    IOptions<SiteOptions> site,
    IServiceScopeFactory scopes,
    ILogger<AccountDeletionService> logger)
{
    public static readonly TimeSpan HoldPeriod = TimeSpan.FromDays(30);

    private static readonly MethodInfo RemoveArchiveRowsMethod =
        typeof(AccountDeletionService).GetMethod(nameof(RemoveArchiveRowsAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;

    public static DateTimeOffset? ScheduledFor(ApplicationUser user) => user.DeletionRequestedAt + HoldPeriod;

    /// <summary>The hold has passed, so the account can no longer be used or restored.</summary>
    public static bool IsDue(ApplicationUser user) => ScheduledFor(user) <= DateTimeOffset.UtcNow;

    public async Task<AccountDeletionStatusDto?> GetStatusAsync(string userId, CancellationToken ct = default)
    {
        var user = await users.FindByIdAsync(userId);
        return user is null ? null : new AccountDeletionStatusDto(ScheduledFor(user), await users.HasPasswordAsync(user));
    }

    public async Task<(AccountDeletionStatusDto? Status, string? Error)> RequestAsync(
        string userId,
        DeleteAccountRequest request,
        CancellationToken ct = default)
    {
        var user = await users.FindByIdAsync(userId);
        if (user is null) return (null, "User not found.");

        var hasPassword = await users.HasPasswordAsync(user);
        if (user.DeletionRequestedAt is not null)
            return (new AccountDeletionStatusDto(ScheduledFor(user), hasPassword), null);

        if (hasPassword)
        {
            // Counts wrong guesses toward lockout, so an unattended session cannot be used to find the password.
            var check = await signIn.CheckPasswordSignInAsync(user, request.Password ?? "", lockoutOnFailure: true);
            if (!check.Succeeded)
                return (null, check.IsLockedOut ? "Too many wrong passwords. Try again later." : "That password is not right.");
        }
        else if (!string.Equals(request.Email?.Trim(), user.Email, StringComparison.OrdinalIgnoreCase))
        {
            return (null, "Type the email address of this account to confirm.");
        }

        if (await users.IsInRoleAsync(user, AuthRoles.Admin))
        {
            var admins = await users.GetUsersInRoleAsync(AuthRoles.Admin);
            if (!admins.Any(a => a.Id != user.Id && a.DeletionRequestedAt is null))
                return (null, "You are the only administrator. Make someone else an administrator first.");
        }

        user.DeletionRequestedAt = DateTimeOffset.UtcNow;
        var updated = await users.UpdateAsync(user);
        if (!updated.Succeeded)
            return (null, string.Join("; ", updated.Errors.Select(e => e.Description)));

        logger.LogInformation("Account {UserId} is scheduled for deletion on {ScheduledFor}.", user.Id, ScheduledFor(user));
        await SendScheduledEmailAsync(user, ct);
        return (new AccountDeletionStatusDto(ScheduledFor(user), hasPassword), null);
    }

    /// <summary>Returns an error, or null when the account works again.</summary>
    public async Task<string?> RestoreAsync(string userId)
    {
        var user = await users.FindByIdAsync(userId);
        if (user is null) return "User not found.";
        if (user.DeletionRequestedAt is null) return null;
        if (IsDue(user)) return "The 30 days have passed, so this account can no longer be restored.";

        user.DeletionRequestedAt = null;
        var updated = await users.UpdateAsync(user);
        if (!updated.Succeeded)
            return string.Join("; ", updated.Errors.Select(e => e.Description));

        logger.LogInformation("Account {UserId} was restored.", user.Id);
        return null;
    }

    /// <summary>Permanently removes every account whose hold has passed. Returns how many were removed.</summary>
    public async Task<int> PurgeDueAsync(CancellationToken ct = default)
    {
        var cutoff = DateTimeOffset.UtcNow - HoldPeriod;
        var due = await db.Users.AsNoTracking()
            .Where(u => u.DeletionRequestedAt != null && u.DeletionRequestedAt <= cutoff)
            .Select(u => u.Id)
            .ToListAsync(ct);

        var removed = 0;
        foreach (var userId in due)
        {
            try
            {
                // A scope each, so one account that fails leaves nothing half-done in the next one's context.
                await using var scope = scopes.CreateAsyncScope();
                if (await scope.ServiceProvider.GetRequiredService<AccountDeletionService>().PurgeAsync(userId, ct))
                    removed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Could not delete account {UserId}. It will be tried again.", userId);
            }
        }

        return removed;
    }

    private async Task<bool> PurgeAsync(string userId, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(userId);
        if (user is null || !IsDue(user)) return false;

        var archiveIds = new List<Guid>();
        foreach (var archive in await db.Archives.Where(a => a.OwnerUserId == userId).ToListAsync(ct))
        {
            if (archive.Kind == ArchiveKind.Family && await HandOverFamilyAsync(archive, userId, ct))
                continue;
            archiveIds.Add(archive.Id);
            db.Archives.Remove(archive);
        }

        // Read from the model, so a table added later is covered without a change here.
        foreach (var type in db.Model.GetEntityTypes().Select(t => t.ClrType).Where(t => typeof(IArchiveScoped).IsAssignableFrom(t)))
            await (Task)RemoveArchiveRowsMethod.MakeGenericMethod(type).Invoke(this, [archiveIds, ct])!;

        db.StoryShares.RemoveRange(await db.StoryShares.IgnoreQueryFilters()
            .Where(s => s.SharedByUserId == userId
                || archiveIds.Contains(s.SourceArchiveId)
                || archiveIds.Contains(s.TargetFamilyArchiveId))
            .ToListAsync(ct));

        var address = user.Email?.ToLowerInvariant();
        db.FamilyMemberships.RemoveRange(await db.FamilyMemberships
            .Where(m => m.UserId == userId
                || archiveIds.Contains(m.FamilyArchiveId)
                || (address != null && m.InvitedEmail == address))
            .ToListAsync(ct));

        foreach (var person in await db.People.Where(p => p.LinkedUserId == userId && !archiveIds.Contains(p.ArchiveId)).ToListAsync(ct))
            person.LinkUser(null);

        db.UserSettings.RemoveRange(await db.UserSettings.Where(s => s.UserId == userId).ToListAsync(ct));

        // Files first: if this or the save below fails, the account is still due and the next run repeats both.
        foreach (var archiveId in archiveIds)
            media.DeleteStoredFiles(archiveId);

        // Saves everything above in the same transaction as the account itself.
        var deleted = await users.DeleteAsync(user);
        if (!deleted.Succeeded)
            throw new InvalidOperationException(string.Join("; ", deleted.Errors.Select(e => e.Description)));

        logger.LogInformation("Account {UserId} was permanently deleted.", userId);
        return true;
    }

    /// <summary>Passes a family to its longest-standing member, contributors before viewers. False when nobody is left.</summary>
    private async Task<bool> HandOverFamilyAsync(Archive family, string leavingUserId, CancellationToken ct)
    {
        var members = await db.FamilyMemberships
            .Where(m => m.FamilyArchiveId == family.Id
                && m.Status == FamilyMemberStatus.Active
                && m.UserId != leavingUserId)
            .ToListAsync(ct);
        var memberIds = members.Select(m => m.UserId).ToList();
        var accounts = await db.Users.AsNoTracking()
            .Where(u => memberIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DeletionRequestedAt, ct);

        var next = members
            .Where(m => accounts.ContainsKey(m.UserId))
            .OrderBy(m => accounts[m.UserId] is null ? 0 : 1)
            .ThenBy(m => m.Role)
            .ThenBy(m => m.AcceptedAt)
            .FirstOrDefault();
        if (next is null) return false;

        next.BecomeOwner();
        family.TransferOwnership(next.UserId);
        return true;
    }

    private async Task RemoveArchiveRowsAsync<T>(List<Guid> archiveIds, CancellationToken ct) where T : class, IArchiveScoped =>
        db.Set<T>().RemoveRange(await db.Set<T>().IgnoreQueryFilters().Where(x => archiveIds.Contains(x.ArchiveId)).ToListAsync(ct));

    private async Task SendScheduledEmailAsync(ApplicationUser user, CancellationToken ct)
    {
        try
        {
            var options = await emailSettings.GetEffectiveAsync(ct);
            var siteName = options.ResolveFromName(site.Value.Name, site.Value.Domain);
            var signInUrl = options.ResolvePublicWebUrl(site.Value.Domain).Trim().TrimEnd('/') + "/login";
            if (!await email.SendAsync(
                    EmailComposer.AccountDeletionScheduled(user.Email!, siteName, ScheduledFor(user)!.Value, signInUrl), ct))
                logger.LogWarning("The deletion notice for account {UserId} was not delivered.", user.Id);
        }
        catch (Exception ex)
        {
            // The account is already closed; a mail problem must not make the request look failed.
            logger.LogWarning(ex, "The deletion notice for account {UserId} was not delivered.", user.Id);
        }
    }
}

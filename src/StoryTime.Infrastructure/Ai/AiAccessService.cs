using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Infrastructure.Auth;
using StoryTime.Infrastructure.Persistence;

namespace StoryTime.Infrastructure.Ai;

/// <summary>Raised instead of calling an AI provider for an account without AI access.</summary>
public sealed class AiSubscriptionRequiredException() : Exception(AiAccessService.RequiredMessage);

/// <summary>
/// Decides whether an account may use AI. When <c>Ai.RequireSubscription</c> is off (the default,
/// for people who host with their own AI) everyone may. When it is on, an account needs a
/// subscription once its trial is over. Admins are never limited.
/// </summary>
public sealed class AiAccessService(
    IHttpContextAccessor http,
    AiSettingsService settings,
    StoryTimeDbContext db,
    IServiceScopeFactory scopes,
    TimeProvider clock)
{
    public const string RequiredMessage =
        "Your free trial of the AI features has ended. Subscribe to use them again. Everything you saved is still here.";

    public static readonly TimeSpan TrialLength = TimeSpan.FromDays(7);

    /// <summary>
    /// The screens lock when the trial ends, but the server allows this much longer so an interview
    /// already under way can finish. Matches the lifetime of a LiveKit interview token.
    /// </summary>
    public static readonly TimeSpan InterviewGrace = TimeSpan.FromHours(2);

    private string? _actingUserId;
    private bool? _currentAllowed;

    /// <summary>Names the account that background work runs for, where there is no HTTP request.</summary>
    public void ActAs(string userId)
    {
        _actingUserId = userId;
        _currentAllowed = null;
    }

    /// <summary>Whether the account behind the current request may use AI. No account means no.</summary>
    public async Task<bool> IsAllowedAsync(CancellationToken ct = default)
    {
        if (_currentAllowed is bool known)
            return known;

        var userId = _actingUserId ?? http.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var access = await GetAsync(userId, ct);
        var allowed = access.Allowed
            || (access.TrialEndsAt is DateTimeOffset end && clock.GetUtcNow() < end + InterviewGrace);
        _currentAllowed = allowed;
        return allowed;
    }

    public async Task EnsureAllowedAsync(CancellationToken ct = default)
    {
        if (!await IsAllowedAsync(ct))
            throw new AiSubscriptionRequiredException();
    }

    public async Task<AiAccessDto> GetAsync(string? userId, CancellationToken ct = default)
    {
        if (!(await settings.GetEffectiveAsync(ct)).RequireSubscription)
            return new AiAccessDto(true, AiAccessStatus.Unlimited);

        var user = string.IsNullOrWhiteSpace(userId)
            ? null
            : await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
            return new AiAccessDto(false, AiAccessStatus.Ended);

        var isAdmin = await (
            from userRole in db.UserRoles
            join role in db.Roles on userRole.RoleId equals role.Id
            where userRole.UserId == user.Id && role.Name == AuthRoles.Admin
            select role.Id).AnyAsync(ct);
        if (isAdmin)
            return new AiAccessDto(true, AiAccessStatus.Unlimited);
        if (user.AiSubscribed)
            return new AiAccessDto(true, AiAccessStatus.Subscribed);

        var endsAt = (user.AiTrialStartedAt ?? await StartTrialAsync(user.Id, ct)) + TrialLength;
        return clock.GetUtcNow() < endsAt
            ? new AiAccessDto(true, AiAccessStatus.Trial, endsAt)
            : new AiAccessDto(false, AiAccessStatus.Ended, endsAt);
    }

    /// <summary>
    /// The trial starts the first time a signed-in account is checked, not at registration, so waiting for
    /// a confirmation email costs no days and accounts older than the limit get a full trial too.
    /// Uses its own scope so it never saves, or fails on, changes the request is still making.
    /// </summary>
    private async Task<DateTimeOffset> StartTrialAsync(string userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var scope = scopes.CreateAsyncScope();
        var own = scope.ServiceProvider.GetRequiredService<StoryTimeDbContext>();
        var user = await own.Users.FirstAsync(u => u.Id == userId, ct);
        if (user.AiTrialStartedAt is DateTimeOffset started)
            return started;

        user.AiTrialStartedAt = now;
        try
        {
            await own.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // The account was updated at the same moment; the next check starts the trial.
        }
        return now;
    }
}

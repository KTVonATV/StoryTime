using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StoryTime.Application.DTOs;
using StoryTime.Infrastructure.Auth;
using StoryTime.Infrastructure.Persistence;

namespace StoryTime.Api;

/// <summary>
/// Sign-in tokens outlive a deleted account, so every signed-in request checks the account itself.
/// While it waits to be deleted only restoring it is allowed; once it is gone the token is refused.
/// </summary>
public class AccountDeletionGateMiddleware(RequestDelegate next)
{
    private static readonly PathString[] AllowedPrefixes = [new("/api/me/account"), new("/api/auth")];

    public async Task InvokeAsync(HttpContext context, StoryTimeDbContext db)
    {
        // Limited tokens are already confined to two-factor endpoints by TwoFactorGateMiddleware.
        if (context.User.Identity?.IsAuthenticated != true
            || context.User.HasClaim("auth_limited", "true")
            || !context.Request.Path.StartsWithSegments("/api")
            || AllowedPrefixes.Any(p => context.Request.Path.StartsWithSegments(p)))
        {
            await next(context);
            return;
        }

        var userId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var account = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.DeletionRequestedAt })
            .FirstOrDefaultAsync(context.RequestAborted);

        if (account is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        if (account.DeletionRequestedAt is DateTimeOffset requestedAt)
        {
            var scheduledFor = requestedAt + AccountDeletionService.HoldPeriod;
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            context.Response.Headers[AccountDeletionHeader.Name] = scheduledFor.ToString("O", CultureInfo.InvariantCulture);
            await context.Response.WriteAsJsonAsync(new { error = "This account is scheduled to be deleted." });
            return;
        }

        await next(context);
    }
}

using System.Security.Claims;

namespace StoryTime.Api;

/// <summary>
/// When JWT has auth_limited=true (pending 2FA enroll/verify), only security/settings endpoints are allowed.
/// </summary>
public class TwoFactorGateMiddleware(RequestDelegate next)
{
    private static readonly PathString[] AllowedPrefixes =
    [
        new("/api/me/settings"),
        new("/api/me/2fa"),
        new("/api/me/logins"),
        new("/api/auth/2fa"),
        new("/health"),
        new("/openapi")
    ];

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated == true
            && context.User.HasClaim("auth_limited", "true")
            && context.Request.Path.StartsWithSegments("/api")
            && !IsAllowed(context.Request.Path))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new
            {
                error = "Two-factor authentication setup or verification is required.",
                requiresTwoFactorSetup = !context.User.HasClaim("amr", "mfa")
            });
            return;
        }

        await next(context);
    }

    private static bool IsAllowed(PathString path) =>
        AllowedPrefixes.Any(p => path.StartsWithSegments(p));
}

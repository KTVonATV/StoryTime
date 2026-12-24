using StoryTime.Application.Security;
using StoryTime.Domain.Enums;

namespace StoryTime.Api;

/// <summary>
/// Endpoint filters that enforce archive membership role on <c>/archives/{archiveId}</c> routes.
/// </summary>
public static class ArchiveAccessFilters
{
    public static Func<EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> RequireArchiveAccess(
        FamilyMemberRole minimum) =>
        async (context, next) =>
        {
            if (!context.HttpContext.Request.RouteValues.TryGetValue("archiveId", out var raw)
                || !Guid.TryParse(raw?.ToString(), out var archiveId))
                return Results.BadRequest(new { error = "Invalid archive id." });

            var access = context.HttpContext.RequestServices.GetRequiredService<ArchiveAccessService>();
            var allowed = await access.UserCanAccessArchiveAsync(context.HttpContext.User, archiveId, minimum);
            return allowed ? await next(context) : Results.NotFound();
        };

    public static Func<EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> ViewerAccessFilter { get; } =
        RequireArchiveAccess(FamilyMemberRole.Viewer);

    public static Func<EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> ContributeAccessFilter { get; } =
        RequireArchiveAccess(FamilyMemberRole.Contributor);

    public static Func<EndpointFilterInvocationContext, EndpointFilterDelegate, ValueTask<object?>> OwnerAccessFilter { get; } =
        RequireArchiveAccess(FamilyMemberRole.Owner);
}

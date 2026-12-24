using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StoryTime.Application.DTOs;
using StoryTime.Application.Security;
using StoryTime.Application.Services;
using StoryTime.Domain.Enums;
using StoryTime.Infrastructure.Auth;
using StoryTime.Infrastructure.Persistence;

namespace StoryTime.Api.Endpoints;

public static class FamilyEndpoints
{
    public static IEndpointRouteBuilder MapFamilyEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization().RequireRateLimiting("api");

        api.MapGet("/families", async (ClaimsPrincipal user, FamilyService service) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var email = user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue("email") ?? "";
            return Results.Ok(await service.ListMineAsync(userId, email));
        });
        api.MapPost("/families", async (ClaimsPrincipal user, CreateFamilyRequest request, IValidator<CreateFamilyRequest> validator, FamilyService service) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            return Results.Ok(await service.CreateAsync(userId, request));
        });
        api.MapPost("/families/{id:guid}/invites", async (
            ClaimsPrincipal user,
            Guid id,
            FamilyInviteRequest request,
            IValidator<FamilyInviteRequest> validator,
            FamilyService service,
            UserManager<ApplicationUser> users) =>
        {
            var validation = await validator.ValidateAsync(request);
            if (!validation.IsValid)
                return Results.BadRequest(new { error = string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)) });
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var invitee = await users.FindByEmailAsync(request.Email.Trim());
            return Results.Ok(await service.InviteAsync(userId, id, request, invitee?.Id));
        });
        api.MapGet("/families/invites/{membershipId:guid}", async (ClaimsPrincipal user, Guid membershipId, FamilyService service) =>
        {
            var invite = await service.GetInviteAsync(membershipId, user);
            return invite is null ? Results.NotFound() : Results.Ok(invite);
        });
        api.MapPost("/families/invites/accept", async (ClaimsPrincipal user, AcceptInviteRequest request, FamilyService service) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var email = user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue("email") ?? "";
            var membership = await service.AcceptInviteAsync(userId, email, request);
            return membership is null ? Results.NotFound() : Results.Ok(membership);
        });
        api.MapGet("/families/{id:guid}/members", async (
            Guid id,
            ClaimsPrincipal user,
            FamilyService service,
            ArchiveAccessService access,
            UserManager<ApplicationUser> users) =>
        {
            if (!await access.UserCanAccessArchiveAsync(user, id))
                return Results.NotFound();

            var canManageInvites = await access.UserCanAccessArchiveAsync(user, id, FamilyMemberRole.Owner);
            var members = await service.ListMembersAsync(id);
            var userIds = members
                .Select(m => m.UserId)
                .Where(uid => !string.IsNullOrWhiteSpace(uid))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var userMap = userIds.Count == 0
                ? new Dictionary<string, ApplicationUser>(StringComparer.Ordinal)
                : await users.Users
                    .Where(u => userIds.Contains(u.Id))
                    .ToDictionaryAsync(u => u.Id, StringComparer.Ordinal);

            var enriched = new List<FamilyMembershipDto>();
            foreach (var m in members)
            {
                string? display = null;
                string? email = canManageInvites ? m.Email : null;
                if (!string.IsNullOrWhiteSpace(m.UserId) && userMap.TryGetValue(m.UserId, out var u))
                {
                    display = u.DisplayName;
                    if (canManageInvites)
                        email ??= u.Email;
                }
                if (string.IsNullOrWhiteSpace(display))
                {
                    display = !string.IsNullOrWhiteSpace(email)
                        ? email
                        : m.Status == "Invited" ? "Pending invite" : null;
                }
                enriched.Add(m with
                {
                    DisplayName = display,
                    Email = email,
                    // Invite tokens and emails are owner-only — contributors must not mint or forward seats.
                    InvitePath = canManageInvites ? m.InvitePath : null
                });
            }
            return Results.Ok(enriched);
        });
        api.MapDelete("/families/{id:guid}/members/{membershipId:guid}", async (
            Guid id,
            Guid membershipId,
            ClaimsPrincipal user,
            FamilyService service) =>
        {
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var removed = await service.RemoveMemberAsync(userId, id, membershipId);
            return removed ? Results.NoContent() : Results.NotFound();
        });
        api.MapGet("/families/{id:guid}/feed", async (
            Guid id,
            ClaimsPrincipal user,
            StoryShareService shares,
            ArchiveAccessService access,
            UserManager<ApplicationUser> users) =>
        {
            if (!await access.UserCanAccessArchiveAsync(user, id))
                return Results.NotFound();
            var feed = await shares.GetFeedAsync(id);
            var sharerIds = feed
                .Select(i => i.SharedByUserId)
                .Where(uid => !string.IsNullOrWhiteSpace(uid))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var userMap = sharerIds.Count == 0
                ? new Dictionary<string, ApplicationUser>(StringComparer.Ordinal)
                : await users.Users
                    .Where(u => sharerIds.Contains(u.Id))
                    .ToDictionaryAsync(u => u.Id, StringComparer.Ordinal);

            var enriched = feed.Select(item =>
            {
                string? display = null;
                if (!string.IsNullOrWhiteSpace(item.SharedByUserId) && userMap.TryGetValue(item.SharedByUserId, out var u))
                    display = u.DisplayName ?? u.Email;
                return item with { SharedByDisplayName = display };
            }).ToList();
            return Results.Ok(enriched);
        });
        api.MapDelete("/families/{familyId:guid}/shares/{shareId:guid}", async (
            Guid familyId,
            Guid shareId,
            ClaimsPrincipal user,
            StoryShareService shares,
            ArchiveAccessService access) =>
        {
            if (!await access.UserCanAccessArchiveAsync(user, familyId))
                return Results.NotFound();
            var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var removed = await shares.UnshareAsync(userId, shareId, expectedTargetFamilyArchiveId: familyId);
            return removed ? Results.NoContent() : Results.NotFound();
        });

        return app;
    }
}

using System.IO.Compression;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using StoryTime.Application.Security;
using StoryTime.Application.Services;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Infrastructure.Persistence;

namespace StoryTime.Infrastructure.Auth;

/// <summary>
/// Everything held for one account in a single ZIP: the account itself and every archive it owns.
/// Free for every account; it uses no AI.
/// </summary>
public class AccountExportService(
    UserManager<ApplicationUser> users,
    IUserSettingsRepository settings,
    IFamilyMembershipRepository memberships,
    IArchiveRepository archives,
    ArchiveAccessService access,
    ExportService export)
{
    private const string ReadMe =
        """
        This is a copy of everything this site holds for your account.

        account.json
          Your name, sign-in details and settings, and the families you belong to.
          Your password and two-factor secrets are not included.

        archives
          One folder for each archive you own, including families you own.

          lifegraph.json  Your stories, interviews with their transcripts, people, places,
                          events and every other record.
          photos          The photo files stored on this site.
          photos.json     Which file belongs to which photo, and any photo that has no file here.
          recordings      The audio files you imported.
          recordings.json Which file belongs to which story, and any recording that has no file here.

        Not included
          Interview audio. It is turned into text and not kept.
          Photos that stay in your own Immich library.
          Files behind links you added to documents. The links are in lifegraph.json.
          Families that belong to someone else. Their owner can export them.

        The .json files open in any text editor.
        """;

    public sealed record Prepared(string AccountJson, IReadOnlyList<Archive> Archives);

    /// <summary>Reads the account before any output is written, so a failure here is still a normal error response.</summary>
    public async Task<Prepared?> PrepareAsync(ClaimsPrincipal principal, CancellationToken ct = default)
    {
        var userId = ArchiveAccessService.GetUserId(principal);
        var user = userId is null ? null : await users.FindByIdAsync(userId);
        if (user is null) return null;

        var owned = new List<Archive>();
        foreach (var archive in await archives.ListAccessibleAsync(user.Id, ct))
        {
            if (await access.UserCanAccessArchiveAsync(principal, archive.Id, FamilyMemberRole.Owner, ct))
                owned.Add(archive);
        }

        var families = new List<object>();
        foreach (var membership in await memberships.ListForUserAsync(user.Id, ct))
        {
            var family = await archives.GetByIdAsync(membership.FamilyArchiveId, ct);
            families.Add(new
            {
                membership.FamilyArchiveId,
                FamilyName = family?.Name,
                membership.Role,
                membership.Status,
                membership.InvitedEmail,
                membership.CreatedAt,
                membership.AcceptedAt
            });
        }

        var account = new
        {
            exportedAt = DateTimeOffset.UtcNow,
            format = "storytime.account.v1",
            account = new
            {
                user.Id,
                user.UserName,
                user.Email,
                user.EmailConfirmed,
                user.PhoneNumber,
                user.PhoneNumberConfirmed,
                user.TwoFactorEnabled,
                Roles = await users.GetRolesAsync(user),
                SignInProviders = (await users.GetLoginsAsync(user)).Select(l => new { l.LoginProvider, l.ProviderKey })
            },
            // This app's own columns, read from the class so that a new one is exported too.
            // The password hash and security stamps are on the Identity base class and never get here.
            profile = typeof(ApplicationUser)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .ToDictionary(p => p.Name, p => p.GetValue(user)),
            settings = await settings.GetByUserIdAsync(user.Id, ct),
            families
        };

        return new Prepared(JsonSerializer.Serialize(account, ExportService.JsonOptions), owned);
    }

    public async Task WriteAsync(Prepared prepared, Stream output, CancellationToken ct = default)
    {
        await using var zip = await ZipArchive.CreateAsync(output, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, ct);
        await ExportService.WriteTextAsync(zip, "README.txt", ReadMe, ct);
        await ExportService.WriteTextAsync(zip, "account.json", prepared.AccountJson, ct);
        // Send the first bytes now, so the browser and any proxy see the download start before the archives are read.
        await output.FlushAsync(ct);

        foreach (var archive in prepared.Archives)
        {
            var folder = $"archives/{ExportService.SafeName(archive.Name, "archive")}-{archive.Id.ToString("N")[..8]}/";
            await export.WriteArchiveAsync(zip, folder, archive.Id, ct);
        }
    }
}

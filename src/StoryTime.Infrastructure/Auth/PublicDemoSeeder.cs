using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StoryTime.Application.Services;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.ValueObjects;
using StoryTime.Infrastructure.Persistence;

namespace StoryTime.Infrastructure.Auth;

/// <summary>
/// Idempotent seed for the public read-only sample archive (Ada Whitfield).
/// Always applied (including Testing) so guests and API tests can browse fictionalsample data.
/// </summary>
public static class PublicDemoSeeder
{
    public const string SeedMarkerKey = "Seed.PublicDemoApplied";
    public const string DemoUserEmail = "ada.demo@storytime.local";

    public static async Task EnsurePublicDemoAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(PublicDemoSeeder));
        var settings = services.GetRequiredService<ISystemSettingRepository>();

        var users = services.GetRequiredService<UserManager<ApplicationUser>>();

        var archiveIdSetting = await settings.GetByKeyAsync(PublicDemoService.ArchiveIdSettingKey, ct);
        if (archiveIdSetting is not null
            && Guid.TryParse(archiveIdSetting.ValueJson.Trim().Trim('"'), out var existingId)
            && existingId != Guid.Empty)
        {
            var archives = services.GetRequiredService<IArchiveRepository>();
            if (await archives.GetByIdAsync(existingId, ct) is not null)
            {
                // Early return still re-asserts lockout so ada.demo cannot sign in.
                await EnsureDemoUserLockedOutAsync(users);
                logger.LogInformation("Public demo archive already present ({ArchiveId}).", existingId);
                return;
            }
        }

        var archivesRepo = services.GetRequiredService<IArchiveRepository>();
        var people = services.GetRequiredService<IPersonRepository>();
        var memories = services.GetRequiredService<IMemoryRepository>();
        var narratives = services.GetRequiredService<INarrativeRepository>();
        var places = services.GetRequiredService<IPlaceRepository>();
        var userSettings = services.GetRequiredService<IUserSettingsRepository>();

        var password = "Demo!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var user = await users.FindByEmailAsync(DemoUserEmail);
        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = DemoUserEmail,
                Email = DemoUserEmail,
                DisplayName = PublicDemoService.SubjectName,
                EmailConfirmed = true,
                LockoutEnabled = true,
                LockoutEnd = DateTimeOffset.MaxValue
            };
            var created = await users.CreateAsync(user, password);
            if (!created.Succeeded)
                throw new InvalidOperationException(
                    "Public demo user: " + string.Join("; ", created.Errors.Select(e => e.Description)));
        }
        else
        {
            await EnsureDemoUserLockedOutAsync(users, user);
        }

        var archive = await archivesRepo.GetPersonalForOwnerAsync(user.Id, ct);
        if (archive is null)
        {
            archive = Archive.Create(
                PublicDemoService.ArchiveDisplayName,
                user.Id,
                PublicDemoService.SubjectName);
            await archivesRepo.AddAsync(archive, ct);
            await archivesRepo.SaveChangesAsync(ct);
        }
        else if (!string.Equals(archive.Name, PublicDemoService.ArchiveDisplayName, StringComparison.Ordinal))
        {
            archive.Rename(PublicDemoService.ArchiveDisplayName);
            archive.SetSubject(PublicDemoService.SubjectName);
            await archivesRepo.SaveChangesAsync(ct);
        }

        user.DefaultArchiveId = archive.Id;
        await users.UpdateAsync(user);

        if (await userSettings.GetByUserIdAsync(user.Id, ct) is null)
        {
            await userSettings.AddAsync(UserSettings.CreateDefault(user.Id), ct);
            await userSettings.SaveChangesAsync(ct);
        }

        var existingPeople = await people.ListAsync(archive.Id, ct);
        if (existingPeople.Count == 0)
        {
            var ada = Person.Create(archive.Id, PublicDemoService.SubjectName,
                givenName: "Ada", familyName: "Whitfield", isSubject: true);
            ada.UpdateProfile(
                PublicDemoService.SubjectName,
                "Ada",
                "Whitfield",
                "Addie",
                "Fictional sample subject for the public demo. Not a real person.",
                null);
            await people.AddAsync(ada, ct);

            var sam = Person.Create(archive.Id, "Sam Whitfield", givenName: "Sam", familyName: "Whitfield", nickname: "Dad");
            sam.UpdateProfile("Sam Whitfield", "Sam", "Whitfield", "Dad",
                "Ada's father in this sample story — fictional.", null);
            await people.AddAsync(sam, ct);

            var june = Person.Create(archive.Id, "June Ortega", givenName: "June", familyName: "Ortega", nickname: "Neighbor");
            june.UpdateProfile("June Ortega", "June", "Ortega", "June",
                "Neighbor who kept the porch light on — fictional.", null);
            await people.AddAsync(june, ct);

            var porch = Place.Create(archive.Id, "Cedar Street porch", "Millbrook", "Iowa", "USA");
            await places.AddAsync(porch, ct);

            var m1 = Memory.Create(archive.Id, "The summer we painted the porch",
                "Dad mixed the paint too thin and we laughed until the roller stuck. June brought lemonade and said the house finally looked awake. I can still smell the cedar and wet paint when I think about home.",
                LifeDate.Year(1987));
            m1.Update(m1.Title, m1.Content, LifeDate.Year(1987), "warm");
            m1.AddPerson(sam.Id);
            m1.AddPerson(june.Id);
            await memories.AddAsync(m1, ct);

            var m2 = Memory.Create(archive.Id, "First bus ride alone",
                "I counted every stop to the library. The librarian stamped my card like it was a passport. That afternoon I decided stories could take you farther than any highway.",
                LifeDate.Year(1983));
            m2.Update(m2.Title, m2.Content, LifeDate.Year(1983), "curious");
            await memories.AddAsync(m2, ct);

            var m3 = Memory.Create(archive.Id, "Recipe box confession",
                "Mom's handwriting tilted left on the chili card. In the margin she wrote: 'add cinnamon when homesick.' I did, years later, in a kitchen that was not hers — and it worked.",
                LifeDate.Year(1999));
            m3.Update(m3.Title, m3.Content, LifeDate.Year(1999), "tender");
            await memories.AddAsync(m3, ct);

            await narratives.AddAsync(Narrative.Create(
                archive.Id,
                NarrativeKind.Memoir,
                "Porch light memoir (sample)",
                "This short memoir is a fictional sample of what a finished story can feel like.\n\n"
                + "Every summer on Cedar Street, we painted something — a railing, a swing, once an entire porch that never quite dried before the rain. Dad whistled off-key. June from next door kept the light on until we finished, as if the dark might steal our work.\n\n"
                + "Years later I still measure home by that light: not the house, not the paint, but the people who waited for the story to set.\n\n"
                + "(Sample content only — created for the public demo archive.)",
                "Public demo seed",
                "prospects"));

            await people.SaveChangesAsync(ct);
            await memories.SaveChangesAsync(ct);
            await narratives.SaveChangesAsync(ct);
            await places.SaveChangesAsync(ct);
        }

        var idJson = archive.Id.ToString("D");
        if (archiveIdSetting is null)
            await settings.AddAsync(SystemSetting.Create(PublicDemoService.ArchiveIdSettingKey, idJson), ct);
        else if (!string.Equals(archiveIdSetting.ValueJson.Trim().Trim('"'), idJson, StringComparison.OrdinalIgnoreCase))
            archiveIdSetting.SetValue(idJson, null);

        if (await settings.GetByKeyAsync(SeedMarkerKey, ct) is null)
            await settings.AddAsync(SystemSetting.Create(SeedMarkerKey, "true"), ct);

        await settings.SaveChangesAsync(ct);
        logger.LogInformation(
            "Public demo archive ready for Ada Whitfield ({ArchiveId}). Account is locked; browse via /demo only.",
            archive.Id);
    }

    private static async Task EnsureDemoUserLockedOutAsync(UserManager<ApplicationUser> users)
    {
        var user = await users.FindByEmailAsync(DemoUserEmail);
        if (user is null)
            return;
        await EnsureDemoUserLockedOutAsync(users, user);
    }

    private static async Task EnsureDemoUserLockedOutAsync(
        UserManager<ApplicationUser> users,
        ApplicationUser user)
    {
        user.LockoutEnabled = true;
        user.LockoutEnd = DateTimeOffset.MaxValue;
        await users.UpdateAsync(user);
    }
}

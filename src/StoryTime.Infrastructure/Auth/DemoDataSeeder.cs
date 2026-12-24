using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;
using StoryTime.Domain.ValueObjects;
using StoryTime.Domain.Services;
using StoryTime.Infrastructure.Media;
using StoryTime.Infrastructure.Persistence;

namespace StoryTime.Infrastructure.Auth;

/// <summary>
/// Idempotent Development/demo seed: admin (already bootstrapped), subject + family members,
/// a shared family archive, and a filled personal Life Graph for UX/E2E evaluation.
/// </summary>
public static class DemoDataSeeder
{
    public const string SeedMarkerKey = "Seed.DemoApplied";
    public const string DevelopmentDemoPassword = "StoryTime!Demo1";

    /// <summary>
    /// The documented demo password is only used in Development and Testing. Anywhere else the demo
    /// accounts get Seed:DemoPassword, or a random password nobody knows when that is not set.
    /// </summary>
    public static string ResolveDemoPassword(IConfiguration config, IHostEnvironment env, ILogger logger)
    {
        var configured = config["Seed:DemoPassword"];
        if (!string.IsNullOrWhiteSpace(configured))
            return configured;

        if (env.IsDevelopment() || env.IsEnvironment("Testing"))
            return DevelopmentDemoPassword;

        logger.LogWarning("Seed:DemoPassword is not set; the demo accounts get a random password.");
        return "Demo!a1" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    }

    public static async Task EnsureDemoDataAsync(IServiceProvider services, CancellationToken ct = default)
    {
        var config = services.GetRequiredService<IConfiguration>();
        var env = services.GetRequiredService<IHostEnvironment>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DemoDataSeeder));

        var enabled = config.GetValue("Seed:Demo", env.IsDevelopment() && !env.IsEnvironment("Testing"));
        if (!enabled)
        {
            logger.LogInformation("Demo seed skipped (Seed:Demo=false or Testing).");
            return;
        }

        var settings = services.GetRequiredService<ISystemSettingRepository>();
        var alreadyApplied = await settings.GetByKeyAsync(SeedMarkerKey, ct) is not null;
        if (alreadyApplied)
        {
            logger.LogInformation("Demo seed already applied; ensuring library assets.");
            await EnsureLibraryAssetsAsync(services, logger, ct);
            return;
        }

        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var archives = services.GetRequiredService<IArchiveRepository>();
        var people = services.GetRequiredService<IPersonRepository>();
        var relationships = services.GetRequiredService<IRelationshipRepository>();
        var places = services.GetRequiredService<IPlaceRepository>();
        var orgs = services.GetRequiredService<IOrganizationRepository>();
        var events = services.GetRequiredService<ILifeEventRepository>();
        var memories = services.GetRequiredService<IMemoryRepository>();
        var beliefs = services.GetRequiredService<IBeliefRepository>();
        var goals = services.GetRequiredService<IGoalRepository>();
        var narratives = services.GetRequiredService<INarrativeRepository>();
        var memberships = services.GetRequiredService<IFamilyMembershipRepository>();
        var shares = services.GetRequiredService<IStoryShareRepository>();
        var userSettings = services.GetRequiredService<IUserSettingsRepository>();

        var demoPassword = ResolveDemoPassword(config, env, logger);

        var jordan = await EnsureUserAsync(users, userSettings, archives, people,
            "jordan@storytime.local", "Jordan Lee", demoPassword, ct);
        var elena = await EnsureUserAsync(users, userSettings, archives, people,
            "elena@storytime.local", "Elena Lee", demoPassword, ct);
        var viewer = await EnsureUserAsync(users, userSettings, archives, people,
            "viewer@storytime.local", "Casey Viewer", demoPassword, ct);

        var personal = await archives.GetPersonalForOwnerAsync(jordan.Id, ct)
            ?? throw new InvalidOperationException("Jordan personal archive missing.");

        // Enrich Life Graph only if still sparse
        var existingPeople = await people.ListAsync(personal.Id, ct);
        if (existingPeople.Count <= 1)
        {
            var subject = existingPeople.FirstOrDefault(p => p.IsSubject)
                ?? existingPeople.FirstOrDefault()
                ?? Person.Create(personal.Id, "Jordan Lee", isSubject: true);
            if (!existingPeople.Contains(subject))
                await people.AddAsync(subject, ct);

            subject.UpdateProfile("Jordan Lee", "Jordan", "Lee", "Jo", "Subject of this Life Archive.", null);

            var mom = Person.Create(personal.Id, "Elena Lee", givenName: "Elena", familyName: "Lee", nickname: "Mom");
            mom.LinkUser(elena.Id);
            await people.AddAsync(mom, ct);

            var dad = Person.Create(personal.Id, "David Lee", givenName: "David", familyName: "Lee", nickname: "Dad");
            await people.AddAsync(dad, ct);

            await relationships.AddAsync(Relationship.Create(personal.Id, subject.Id, mom.Id, RelationshipType.Child, "child of"), ct);
            await relationships.AddAsync(Relationship.Create(personal.Id, subject.Id, dad.Id, RelationshipType.Child, "child of"), ct);
            await relationships.AddAsync(Relationship.Create(personal.Id, mom.Id, dad.Id, RelationshipType.Spouse, "married"), ct);

            var lake = Place.Create(personal.Id, "Clear Lake", "Northern County", "Minnesota", "USA");
            await places.AddAsync(lake, ct);
            var hometown = Place.Create(personal.Id, "Maple Grove", "Maple Grove", "Minnesota", "USA");
            await places.AddAsync(hometown, ct);

            var school = Organization.Create(personal.Id, "Northwind High", "School");
            await orgs.AddAsync(school, ct);

            var graduation = LifeEvent.Create(personal.Id, "Graduation", LifeDate.Exact(new DateOnly(2001, 6, 12)),
                "Walked across the stage with Mom and Dad in the front row.", "Milestone");
            graduation.LinkPlace(hometown.Id);
            graduation.LinkOrganization(school.Id);
            graduation.AddParticipant(subject.Id);
            await events.AddAsync(graduation, ct);

            var lakeTrip = LifeEvent.Create(personal.Id, "Clear Lake summers", LifeDate.Year(1995),
                "Elena and Jordan spent summers swimming until dusk.", "Travel");
            lakeTrip.LinkPlace(lake.Id);
            lakeTrip.AddParticipant(subject.Id);
            lakeTrip.AddParticipant(mom.Id);
            await events.AddAsync(lakeTrip, ct);

            var memory = Memory.Create(personal.Id, "Lake day with Mom",
                "We swam until dusk at Clear Lake. Mom packed sandwiches and we listened to the loons.",
                LifeDate.Year(1995));
            memory.Update(memory.Title, memory.Content, LifeDate.Year(1995), "joyful");
            memory.AddPerson(mom.Id);
            memory.LinkEvent(lakeTrip.Id);
            await memories.AddAsync(memory, ct);

            var memory2 = Memory.Create(personal.Id, "First day of school",
                "Dad walked me to the bus stop. I was terrified and thrilled at once.",
                LifeDate.Year(1992));
            memory2.Update(memory2.Title, memory2.Content, LifeDate.Year(1992), "nervous");
            await memories.AddAsync(memory2, ct);

            await beliefs.AddAsync(Belief.Create(personal.Id, "Family", "Stories keep us close", LifeDate.Year(2015), 0.9), ct);
            await beliefs.AddAsync(Belief.Create(personal.Id, "Kindness", "Kindness comes first", LifeDate.Year(2001), 0.85), ct);

            await goals.AddAsync(Goal.Create(personal.Id, "Write a memoir", "Capture the family stories for the next generation"), ct);
            await goals.AddAsync(Goal.Create(personal.Id, "Record Mom's recipes", "Especially the holiday dishes"), ct);

            await narratives.AddAsync(Narrative.Create(personal.Id, NarrativeKind.Memoir, "Summers at Clear Lake",
                "Every summer, Elena packed the blue cooler and we drove north. Clear Lake taught me that home is a feeling as much as a place.",
                "Seed narrative", "Family"), ct);

            // Family archive + memberships
            var family = Archive.Create("Lee Family", jordan.Id, kind: ArchiveKind.Family);
            await archives.AddAsync(family, ct);
            await memberships.AddAsync(FamilyMembership.CreateOwner(family.Id, jordan.Id), ct);

            var elenaMembership = FamilyMembership.Invite(family.Id, elena.Email!, jordan.Id, FamilyMemberRole.Contributor, elena.Id);
            elenaMembership.Accept(elena.Id);
            await memberships.AddAsync(elenaMembership, ct);

            var viewerMembership = FamilyMembership.Invite(family.Id, viewer.Email!, jordan.Id, FamilyMemberRole.Viewer, viewer.Id);
            viewerMembership.Accept(viewer.Id);
            await memberships.AddAsync(viewerMembership, ct);

            await shares.AddAsync(StoryShare.Create(
                personal.Id, "Memory", memory.Id, family.Id, jordan.Id,
                memory.Title, memory.Content[..Math.Min(180, memory.Content.Length)]), ct);

            await archives.SaveChangesAsync(ct);
            logger.LogInformation("Demo Life Graph and Lee Family seed created for Jordan Lee.");
        }

        await EnsureLibraryAssetsAsync(services, logger, ct);

        await settings.AddAsync(SystemSetting.Create(SeedMarkerKey, "true"), ct);
        await settings.SaveChangesAsync(ct);
        logger.LogWarning(
            "Demo accounts ready — admin@storytime.local (Admin), jordan@storytime.local (subject), elena@storytime.local (contributor), viewer@storytime.local (viewer). Their password comes from Seed:DemoPassword; see docs/ARCHITECTURE.md.");
    }

    private static async Task EnsureLibraryAssetsAsync(IServiceProvider services, ILogger logger, CancellationToken ct)
    {
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var archives = services.GetRequiredService<IArchiveRepository>();
        var media = services.GetRequiredService<IMediaAssetRepository>();
        var documents = services.GetRequiredService<IDocumentAssetRepository>();
        var people = services.GetRequiredService<IPersonRepository>();
        var events = services.GetRequiredService<ILifeEventRepository>();

        var jordan = await users.FindByEmailAsync("jordan@storytime.local");
        if (jordan is null) return;

        var personal = await archives.GetPersonalForOwnerAsync(jordan.Id, ct);
        if (personal is null) return;

        var existingMedia = await media.ListAsync(personal.Id, ct);
        if (existingMedia.Count == 0)
        {
            var lakePhoto = MediaAsset.Create(
                personal.Id,
                MediaProviderKind.Local,
                "demo-clear-lake-1995",
                "Clear Lake dusk",
                "image/jpeg",
                new DateTimeOffset(1995, 7, 18, 19, 30, 0, TimeSpan.Zero));
            lakePhoto.UpdateMetadata("Clear Lake dusk", "Mom and Jordan after a long swim.", "Clear Lake, MN", lakePhoto.CapturedAt);
            await media.AddAsync(lakePhoto, ct);

            var graduationPhoto = MediaAsset.Create(
                personal.Id,
                MediaProviderKind.Local,
                "demo-graduation-2001",
                "Graduation day",
                "image/jpeg",
                new DateTimeOffset(2001, 6, 12, 14, 0, 0, TimeSpan.Zero));
            graduationPhoto.UpdateMetadata("Graduation day", "Front-row family photo after the ceremony.", "Maple Grove, MN", graduationPhoto.CapturedAt);
            await media.AddAsync(graduationPhoto, ct);

            await media.SaveChangesAsync(ct);
            logger.LogInformation("Demo media assets seeded for Jordan.");
        }

        // Materialize photographic JPEG bytes for seeded demo ids (and repair rows that
        // still point at /img/demo/*.svg). MediaDisplayUrl only allows content/data URLs,
        // so SVG static paths produced broken <img> thumbnails on /media (#62).
        var libraries = services.GetRequiredService<PhotoLibraryService>();
        foreach (var externalId in new[] { "demo-clear-lake-1995", "demo-graduation-2001" })
        {
            var asset = await media.GetByExternalIdAsync(personal.Id, externalId, ct);
            if (asset is null) continue;
            if (!DemoPhotoPixels.IsDemoExternalId(asset.ExternalId))
                continue;
            var content = await libraries.GetContentAsync(personal.Id, asset.Id, ct);
            if (content is null)
                logger.LogWarning("Demo media {ExternalId} could not be materialized for thumbnails.", externalId);
        }

        var existingDocs = await documents.ListAsync(personal.Id, ct);
        if (existingDocs.Count == 0)
        {
            var persons = await people.ListAsync(personal.Id, ct);
            var mom = persons.FirstOrDefault(p => p.DisplayName.Contains("Elena", StringComparison.OrdinalIgnoreCase));
            var lifeEvents = await events.ListAsync(personal.Id, ct);
            var graduation = lifeEvents.FirstOrDefault(e => e.Title.Contains("Graduation", StringComparison.OrdinalIgnoreCase));

            var diploma = DocumentAsset.Create(
                personal.Id,
                "Northwind High diploma",
                "Certificate",
                "Scanned diploma from June 2001.",
                "demo://documents/northwind-diploma.pdf",
                "application/pdf");
            diploma.Link(graduation?.Id, null);
            await documents.AddAsync(diploma, ct);

            var letter = DocumentAsset.Create(
                personal.Id,
                "Letter from Mom",
                "Letter",
                "Handwritten note tucked into the recipe box.",
                "demo://documents/letter-from-mom.txt",
                "text/plain");
            letter.Link(null, mom?.Id);
            await documents.AddAsync(letter, ct);

            await documents.SaveChangesAsync(ct);
            logger.LogInformation("Demo documents seeded for Jordan.");
        }
    }

    private static async Task<ApplicationUser> EnsureUserAsync(
        UserManager<ApplicationUser> users,
        IUserSettingsRepository userSettings,
        IArchiveRepository archives,
        IPersonRepository people,
        string email,
        string displayName,
        string password,
        CancellationToken ct)
    {
        var existing = await users.FindByEmailAsync(email);
        if (existing is not null)
        {
            if (existing.DefaultArchiveId is null)
            {
                var personal = await archives.GetPersonalForOwnerAsync(existing.Id, ct);
                if (personal is null)
                {
                    personal = Archive.Create($"{displayName}'s Life", existing.Id, displayName);
                    await archives.AddAsync(personal, ct);
                    await people.AddAsync(Person.Create(personal.Id, displayName, isSubject: true), ct);
                    await archives.SaveChangesAsync(ct);
                }
                existing.DefaultArchiveId = personal.Id;
                await users.UpdateAsync(existing);
            }
            return existing;
        }

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            DisplayName = displayName,
            EmailConfirmed = true
        };
        var created = await users.CreateAsync(user, password);
        if (!created.Succeeded)
            throw new InvalidOperationException($"Demo user {email}: " + string.Join("; ", created.Errors.Select(e => e.Description)));

        var archive = Archive.Create($"{displayName}'s Life", user.Id, displayName);
        await archives.AddAsync(archive, ct);
        await people.AddAsync(Person.Create(archive.Id, displayName, isSubject: true), ct);
        await archives.SaveChangesAsync(ct);
        user.DefaultArchiveId = archive.Id;
        await users.UpdateAsync(user);

        if (await userSettings.GetByUserIdAsync(user.Id, ct) is null)
        {
            await userSettings.AddAsync(UserSettings.CreateDefault(user.Id), ct);
            await userSettings.SaveChangesAsync(ct);
        }

        return user;
    }
}

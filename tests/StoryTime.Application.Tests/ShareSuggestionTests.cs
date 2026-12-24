using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Application.Services;
using StoryTime.Domain.Entities;
using StoryTime.Domain.Enums;
using StoryTime.Domain.Repositories;

namespace StoryTime.Application.Tests;

public class ShareSuggestionTests
{
    [Fact]
    public async Task SuggestShares_Returns_Family_When_Linked_CoMember()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<IArchiveRepository>();
        var people = sp.GetRequiredService<IPersonRepository>();
        var memberships = sp.GetRequiredService<IFamilyMembershipRepository>();
        var userSettings = sp.GetRequiredService<IUserSettingsRepository>();
        var shares = sp.GetRequiredService<StoryShareService>();

        const string ownerId = "owner-share-1";
        const string memberId = "member-share-1";
        await userSettings.AddAsync(UserSettings.CreateDefault(ownerId));
        await userSettings.SaveChangesAsync();

        var personal = Archive.Create("Owner Life", ownerId, kind: ArchiveKind.Personal);
        await archives.AddAsync(personal);
        var family = Archive.Create("Lee Family", ownerId, kind: ArchiveKind.Family);
        await archives.AddAsync(family);
        await archives.SaveChangesAsync();

        await memberships.AddAsync(FamilyMembership.CreateOwner(family.Id, ownerId));
        var invite = FamilyMembership.Invite(family.Id, "member@example.com", ownerId, FamilyMemberRole.Contributor, memberId);
        invite.Accept(memberId);
        await memberships.AddAsync(invite);
        await memberships.SaveChangesAsync();

        var mom = Person.Create(personal.Id, "Elena Lee", givenName: "Elena", familyName: "Lee", nickname: "Mom");
        mom.LinkUser(memberId);
        await people.AddAsync(mom);
        await people.SaveChangesAsync();

        var suggestions = await shares.SuggestSharesAsync(ownerId, personal.Id, null);
        suggestions.Should().ContainSingle(s => s.FamilyArchiveId == family.Id && s.FamilyName == "Lee Family");
        suggestions[0].MatchedPeople.Should().Contain("Elena Lee");
    }

    [Fact]
    public async Task SuggestShares_Respects_User_AiShareSuggestions_Off()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<IArchiveRepository>();
        var people = sp.GetRequiredService<IPersonRepository>();
        var memberships = sp.GetRequiredService<IFamilyMembershipRepository>();
        var userSettings = sp.GetRequiredService<IUserSettingsRepository>();
        var shares = sp.GetRequiredService<StoryShareService>();

        const string ownerId = "owner-share-off";
        const string memberId = "member-share-off";
        var settings = UserSettings.CreateDefault(ownerId);
        settings.Update("Seed", "nova", false, true, aiShareSuggestionsEnabled: false, false, true, true);
        await userSettings.AddAsync(settings);
        await userSettings.SaveChangesAsync();

        var personal = Archive.Create("Owner Life", ownerId, kind: ArchiveKind.Personal);
        await archives.AddAsync(personal);
        var family = Archive.Create("Lee Family", ownerId, kind: ArchiveKind.Family);
        await archives.AddAsync(family);
        await archives.SaveChangesAsync();

        await memberships.AddAsync(FamilyMembership.CreateOwner(family.Id, ownerId));
        var invite = FamilyMembership.Invite(family.Id, "member@example.com", ownerId, FamilyMemberRole.Contributor, memberId);
        invite.Accept(memberId);
        await memberships.AddAsync(invite);
        await memberships.SaveChangesAsync();

        var mom = Person.Create(personal.Id, "Elena Lee");
        mom.LinkUser(memberId);
        await people.AddAsync(mom);
        await people.SaveChangesAsync();

        var suggestions = await shares.SuggestSharesAsync(ownerId, personal.Id, null);
        suggestions.Should().BeEmpty();
    }

    [Fact]
    public async Task SuggestShares_Respects_Admin_Sharing_AiSuggest_Off()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<IArchiveRepository>();
        var people = sp.GetRequiredService<IPersonRepository>();
        var memberships = sp.GetRequiredService<IFamilyMembershipRepository>();
        var userSettings = sp.GetRequiredService<IUserSettingsRepository>();
        var systemSettings = sp.GetRequiredService<ISystemSettingRepository>();
        var shares = sp.GetRequiredService<StoryShareService>();

        const string ownerId = "owner-share-admin-off";
        const string memberId = "member-share-admin-off";
        await userSettings.AddAsync(UserSettings.CreateDefault(ownerId));
        await userSettings.SaveChangesAsync();
        await systemSettings.AddAsync(SystemSetting.Create("Sharing.AiSuggestEnabled", "false"));
        await systemSettings.SaveChangesAsync();

        var personal = Archive.Create("Owner Life", ownerId, kind: ArchiveKind.Personal);
        await archives.AddAsync(personal);
        var family = Archive.Create("Lee Family", ownerId, kind: ArchiveKind.Family);
        await archives.AddAsync(family);
        await archives.SaveChangesAsync();

        await memberships.AddAsync(FamilyMembership.CreateOwner(family.Id, ownerId));
        var invite = FamilyMembership.Invite(family.Id, "member@example.com", ownerId, FamilyMemberRole.Contributor, memberId);
        invite.Accept(memberId);
        await memberships.AddAsync(invite);
        await memberships.SaveChangesAsync();

        var mom = Person.Create(personal.Id, "Elena Lee");
        mom.LinkUser(memberId);
        await people.AddAsync(mom);
        await people.SaveChangesAsync();

        var suggestions = await shares.SuggestSharesAsync(ownerId, personal.Id, null);
        suggestions.Should().BeEmpty();
    }

    [Fact]
    public async Task SuggestShares_Falls_Back_When_Mentioned_People_Are_Unlinked()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<IArchiveRepository>();
        var people = sp.GetRequiredService<IPersonRepository>();
        var memberships = sp.GetRequiredService<IFamilyMembershipRepository>();
        var userSettings = sp.GetRequiredService<IUserSettingsRepository>();
        var shares = sp.GetRequiredService<StoryShareService>();

        const string ownerId = "owner-share-fallback";
        const string memberId = "member-share-fallback";
        await userSettings.AddAsync(UserSettings.CreateDefault(ownerId));
        await userSettings.SaveChangesAsync();

        var personal = Archive.Create("Owner Life", ownerId, kind: ArchiveKind.Personal);
        await archives.AddAsync(personal);
        var family = Archive.Create("Lee Family", ownerId, kind: ArchiveKind.Family);
        await archives.AddAsync(family);
        await archives.SaveChangesAsync();

        await memberships.AddAsync(FamilyMembership.CreateOwner(family.Id, ownerId));
        var invite = FamilyMembership.Invite(family.Id, "member@example.com", ownerId, FamilyMemberRole.Contributor, memberId);
        invite.Accept(memberId);
        await memberships.AddAsync(invite);
        await memberships.SaveChangesAsync();

        var mom = Person.Create(personal.Id, "Elena Lee", givenName: "Elena", familyName: "Lee", nickname: "Mom");
        mom.LinkUser(memberId);
        await people.AddAsync(mom);
        var dad = Person.Create(personal.Id, "David Lee", givenName: "David", familyName: "Lee", nickname: "Dad");
        await people.AddAsync(dad);
        await people.SaveChangesAsync();

        // Story only tagged unlinked Dad — still suggest Lee Family via Elena.
        var suggestions = await shares.SuggestSharesAsync(ownerId, personal.Id, [dad.Id]);
        suggestions.Should().ContainSingle(s => s.FamilyArchiveId == family.Id && s.FamilyName == "Lee Family");
        suggestions[0].MatchedPeople.Should().Contain("Elena Lee");
    }

    [Fact]
    public async Task SuggestShares_Prefers_Mentioned_Linked_People()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<IArchiveRepository>();
        var people = sp.GetRequiredService<IPersonRepository>();
        var memberships = sp.GetRequiredService<IFamilyMembershipRepository>();
        var userSettings = sp.GetRequiredService<IUserSettingsRepository>();
        var shares = sp.GetRequiredService<StoryShareService>();

        const string ownerId = "owner-share-prefer";
        const string momId = "member-mom-prefer";
        const string auntId = "member-aunt-prefer";
        await userSettings.AddAsync(UserSettings.CreateDefault(ownerId));
        await userSettings.SaveChangesAsync();

        var personal = Archive.Create("Owner Life", ownerId, kind: ArchiveKind.Personal);
        await archives.AddAsync(personal);
        var lee = Archive.Create("Lee Family", ownerId, kind: ArchiveKind.Family);
        var other = Archive.Create("Cousins", ownerId, kind: ArchiveKind.Family);
        await archives.AddAsync(lee);
        await archives.AddAsync(other);
        await archives.SaveChangesAsync();

        await memberships.AddAsync(FamilyMembership.CreateOwner(lee.Id, ownerId));
        await memberships.AddAsync(FamilyMembership.CreateOwner(other.Id, ownerId));
        var momInvite = FamilyMembership.Invite(lee.Id, "mom@example.com", ownerId, FamilyMemberRole.Contributor, momId);
        momInvite.Accept(momId);
        await memberships.AddAsync(momInvite);
        var auntInvite = FamilyMembership.Invite(other.Id, "aunt@example.com", ownerId, FamilyMemberRole.Contributor, auntId);
        auntInvite.Accept(auntId);
        await memberships.AddAsync(auntInvite);
        await memberships.SaveChangesAsync();

        var mom = Person.Create(personal.Id, "Elena Lee");
        mom.LinkUser(momId);
        await people.AddAsync(mom);
        var aunt = Person.Create(personal.Id, "Aunt Pat");
        aunt.LinkUser(auntId);
        await people.AddAsync(aunt);
        await people.SaveChangesAsync();

        var suggestions = await shares.SuggestSharesAsync(ownerId, personal.Id, [mom.Id]);
        suggestions.Should().ContainSingle(s => s.FamilyArchiveId == lee.Id);
        suggestions.Should().NotContain(s => s.FamilyArchiveId == other.Id);
    }
    [Fact]
    public async Task SuggestShares_Lists_A_Family_Once_When_Owner_Has_Duplicate_Active_Membership_Rows()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<IArchiveRepository>();
        var people = sp.GetRequiredService<IPersonRepository>();
        var memberships = sp.GetRequiredService<IFamilyMembershipRepository>();
        var userSettings = sp.GetRequiredService<IUserSettingsRepository>();
        var shares = sp.GetRequiredService<StoryShareService>();

        const string ownerId = "owner-share-dup";
        const string elenaId = "elena-share-dup";
        await userSettings.AddAsync(UserSettings.CreateDefault(ownerId));
        await userSettings.SaveChangesAsync();

        var personal = Archive.Create("Owner Life", ownerId, kind: ArchiveKind.Personal);
        await archives.AddAsync(personal);
        var family = Archive.Create("Lee Family", ownerId, kind: ArchiveKind.Family);
        await archives.AddAsync(family);
        await archives.SaveChangesAsync();

        // No unique index on (FamilyArchiveId, UserId): the owner's membership can exist twice.
        await memberships.AddAsync(FamilyMembership.CreateOwner(family.Id, ownerId));
        await memberships.AddAsync(FamilyMembership.CreateOwner(family.Id, ownerId));
        var invite = FamilyMembership.Invite(family.Id, "elena@example.com", ownerId, FamilyMemberRole.Contributor, elenaId);
        invite.Accept(elenaId);
        await memberships.AddAsync(invite);
        await memberships.SaveChangesAsync();

        var elena = Person.Create(personal.Id, "Elena Lee", givenName: "Elena", familyName: "Lee");
        elena.LinkUser(elenaId);
        await people.AddAsync(elena);
        await people.SaveChangesAsync();

        var suggestions = await shares.SuggestSharesAsync(ownerId, personal.Id, null);
        suggestions.Should().ContainSingle(s => s.FamilyArchiveId == family.Id);
        suggestions.Single().FamilyName.Should().Be("Lee Family");
        suggestions.Single().MatchedPeople.Should().Equal("Elena Lee");
    }

    [Fact]
    public async Task SuggestShares_Still_Lists_Each_Distinct_Family()
    {
        await using var sp = CuriosityEngineTests.BuildProvider();
        var archives = sp.GetRequiredService<IArchiveRepository>();
        var people = sp.GetRequiredService<IPersonRepository>();
        var memberships = sp.GetRequiredService<IFamilyMembershipRepository>();
        var userSettings = sp.GetRequiredService<IUserSettingsRepository>();
        var shares = sp.GetRequiredService<StoryShareService>();

        const string ownerId = "owner-share-two";
        const string elenaId = "elena-share-two";
        await userSettings.AddAsync(UserSettings.CreateDefault(ownerId));
        await userSettings.SaveChangesAsync();

        var personal = Archive.Create("Owner Life", ownerId, kind: ArchiveKind.Personal);
        await archives.AddAsync(personal);
        var lee = Archive.Create("Lee Family", ownerId, kind: ArchiveKind.Family);
        var other = Archive.Create("Other Family", ownerId, kind: ArchiveKind.Family);
        await archives.AddAsync(lee);
        await archives.AddAsync(other);
        await archives.SaveChangesAsync();

        foreach (var fam in new[] { lee, other })
        {
            await memberships.AddAsync(FamilyMembership.CreateOwner(fam.Id, ownerId));
            await memberships.AddAsync(FamilyMembership.CreateOwner(fam.Id, ownerId));
            var invite = FamilyMembership.Invite(fam.Id, "elena@example.com", ownerId, FamilyMemberRole.Contributor, elenaId);
            invite.Accept(elenaId);
            await memberships.AddAsync(invite);
        }
        await memberships.SaveChangesAsync();

        var elena = Person.Create(personal.Id, "Elena Lee");
        elena.LinkUser(elenaId);
        await people.AddAsync(elena);
        await people.SaveChangesAsync();

        var suggestions = await shares.SuggestSharesAsync(ownerId, personal.Id, null);
        suggestions.Select(s => s.FamilyArchiveId).Should().BeEquivalentTo(new[] { lee.Id, other.Id });
    }
}

using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using StoryTime.Application.DTOs;
using StoryTime.Infrastructure.Auth;

namespace StoryTime.Api.Tests;

public class AdminFamilyAuthTests : IClassFixture<StoryTimeApiFactory>
{
    private readonly StoryTimeApiFactory _factory;
    public AdminFamilyAuthTests(StoryTimeApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Admin_Can_List_Users_And_Promote()
    {
        var admin = _factory.CreateClient();
        var login = await admin.PostAsJsonAsync("/api/auth/login",
            new AuthLoginRequest("admin@storytime.local", "Admin!Passw0rd"));
        login.EnsureSuccessStatusCode();
        var adminAuth = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
        adminAuth.Roles.Should().Contain("Admin");
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.Token);

        var userClient = _factory.CreateClient();
        var email = $"promote_{Guid.NewGuid():N}@example.com";
        var userAuth = await AuthApiTests.RegisterConfirmedAsync(userClient, email, "Regular");
        userAuth.Email.Should().Be(email);

        var users = await admin.GetFromJsonAsync<List<AdminUserDto>>("/api/admin/users");
        users!.Should().Contain(u => u.Email == email);
        var target = users.First(u => u.Email == email);

        var promote = await admin.PostAsJsonAsync($"/api/admin/users/{target.Id}/roles",
            new UpdateUserRolesRequest(["Admin"]));
        promote.EnsureSuccessStatusCode();
        var updated = (await promote.Content.ReadFromJsonAsync<AdminUserDto>())!;
        updated.Roles.Should().Contain("Admin");
    }

    [Fact]
    public async Task Admin_Can_Confirm_Unverified_Email()
    {
        var admin = _factory.CreateClient();
        var login = await admin.PostAsJsonAsync("/api/auth/login",
            new AuthLoginRequest("admin@storytime.local", "Admin!Passw0rd"));
        login.EnsureSuccessStatusCode();
        var adminAuth = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.Token);

        var email = $"unconfirmed_{Guid.NewGuid():N}@example.com";
        var pendingClient = _factory.CreateClient();
        var register = await pendingClient.PostAsJsonAsync("/api/auth/register",
            AuthApiTests.CreateRegisterRequest(email, "Pending User"));
        register.EnsureSuccessStatusCode();

        var blocked = await pendingClient.PostAsJsonAsync("/api/auth/login",
            new AuthLoginRequest(email, "Str0ng!Pass99"));
        blocked.StatusCode.Should().Be(System.Net.HttpStatusCode.BadRequest);

        var users = await admin.GetFromJsonAsync<List<AdminUserDto>>("/api/admin/users");
        var target = users!.Single(u => u.Email == email);
        target.EmailConfirmed.Should().BeFalse();

        var confirm = await admin.PostAsJsonAsync($"/api/admin/users/{target.Id}/confirm-email", new { });
        confirm.EnsureSuccessStatusCode();
        var updated = (await confirm.Content.ReadFromJsonAsync<AdminUserDto>())!;
        updated.EmailConfirmed.Should().BeTrue();

        var allowed = await pendingClient.PostAsJsonAsync("/api/auth/login",
            new AuthLoginRequest(email, "Str0ng!Pass99"));
        allowed.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Admin_Can_Resend_Confirmation()
    {
        var admin = _factory.CreateClient();
        var login = await admin.PostAsJsonAsync("/api/auth/login",
            new AuthLoginRequest("admin@storytime.local", "Admin!Passw0rd"));
        login.EnsureSuccessStatusCode();
        var adminAuth = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.Token);

        var email = $"admin_resend_{Guid.NewGuid():N}@example.com";
        var pendingClient = _factory.CreateClient();
        var register = await pendingClient.PostAsJsonAsync("/api/auth/register",
            AuthApiTests.CreateRegisterRequest(email, "Admin Resend"));
        register.EnsureSuccessStatusCode();

        var users = await admin.GetFromJsonAsync<List<AdminUserDto>>("/api/admin/users");
        var target = users!.Single(u => u.Email == email);
        target.EmailConfirmed.Should().BeFalse();

        var resend = await admin.PostAsJsonAsync($"/api/admin/users/{target.Id}/resend-confirmation", new { });
        resend.EnsureSuccessStatusCode();

        var stillBlocked = await pendingClient.PostAsJsonAsync("/api/auth/login",
            new AuthLoginRequest(email, "Str0ng!Pass99"));
        stillBlocked.StatusCode.Should().Be(System.Net.HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task User_Settings_RoundTrip()
    {
        var client = await AuthedAsync();
        var settings = await client.GetFromJsonAsync<UserSettingsDto>("/api/me/settings");
        settings.Should().NotBeNull();

        var updated = await client.PutAsJsonAsync("/api/me/settings",
            new UpdateUserSettingsRequest("Pat Updated", "Deep", "calm", true, false, true));
        updated.EnsureSuccessStatusCode();
        var body = (await updated.Content.ReadFromJsonAsync<UserSettingsDto>())!;
        body.DisplayName.Should().Be("Pat Updated");
        body.DefaultInterviewPass.Should().Be("Deep");
        body.CognitiveSupportDefault.Should().BeTrue();
    }

    [Fact]
    public async Task Family_Invite_Share_And_Feed()
    {
        var owner = await AuthedAsync("Owner One");
        var member = await AuthedAsync("Member Two");
        var memberEmail = (await member.GetFromJsonAsync<UserSettingsDto>("/api/me/settings"))!.Email;

        var familyResponse = await owner.PostAsJsonAsync("/api/families", new CreateFamilyRequest("Parents & siblings"));
        familyResponse.EnsureSuccessStatusCode();
        var family = (await familyResponse.Content.ReadFromJsonAsync<FamilyDto>())!;

        var invite = await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites",
            new FamilyInviteRequest(memberEmail));
        invite.EnsureSuccessStatusCode();
        var membership = (await invite.Content.ReadFromJsonAsync<FamilyMembershipDto>())!;

        var accept = await member.PostAsJsonAsync("/api/families/invites/accept",
            new AcceptInviteRequest(membership.Id));
        accept.EnsureSuccessStatusCode();

        var archives = await owner.GetFromJsonAsync<List<ArchiveDto>>("/api/archives");
        var personal = archives!.First(a => a.Kind == "Personal");
        var memory = await owner.PostAsJsonAsync($"/api/archives/{personal.Id}/memories",
            new CreateMemoryRequest("Lake day", "We swam until dusk", "joyful", 1990));
        memory.EnsureSuccessStatusCode();
        var memoryDto = (await memory.Content.ReadFromJsonAsync<MemoryDto>())!;
        memoryDto.CreatedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));

        var share = await owner.PostAsJsonAsync($"/api/archives/{personal.Id}/shares",
            new CreateStoryShareRequest("Memory", memoryDto.Id, [family.Id]));
        share.EnsureSuccessStatusCode();

        var feed = await member.GetFromJsonAsync<List<StoryShareDto>>($"/api/families/{family.Id}/feed");
        feed!.Should().Contain(s => s.SourceEntityId == memoryDto.Id);
    }

    [Fact]
    public async Task Share_Suggestions_When_CoMembers_Linked()
    {
        var owner = await AuthedAsync("Suggestion Owner");
        var member = await AuthedAsync("Linked Member");
        var memberSettings = await member.GetFromJsonAsync<UserSettingsDto>("/api/me/settings");
        var emailLocal = memberSettings!.Email.Split('@')[0].Replace('.', ' ').Replace('_', ' ');

        var family = (await (await owner.PostAsJsonAsync("/api/families", new CreateFamilyRequest("In-laws")))
            .Content.ReadFromJsonAsync<FamilyDto>())!;

        var personal = (await owner.GetFromJsonAsync<List<ArchiveDto>>("/api/archives"))!.First(a => a.Kind == "Personal");
        (await owner.PostAsJsonAsync($"/api/archives/{personal.Id}/people",
            new CreatePersonRequest(emailLocal, emailLocal, "Lee", "Mom"))).EnsureSuccessStatusCode();

        await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites", new FamilyInviteRequest(memberSettings.Email));
        var invites = await member.GetFromJsonAsync<List<FamilyDto>>("/api/families");
        var pending = invites!.First(f => f.Id == family.Id && f.Status == "Invited");
        await member.PostAsJsonAsync("/api/families/invites/accept", new AcceptInviteRequest(pending.MembershipId));

        var suggestions = await owner.PostAsJsonAsync($"/api/archives/{personal.Id}/curiosity/share-suggestions",
            new ShareSuggestionsRequest(null));
        suggestions.EnsureSuccessStatusCode();
        var list = await suggestions.Content.ReadFromJsonAsync<List<ShareSuggestionDto>>();
        list.Should().ContainSingle(s => s.FamilyArchiveId == family.Id && s.FamilyName == "In-laws");

        (await owner.PutAsJsonAsync("/api/me/settings",
            new UpdateUserSettingsRequest(AiShareSuggestionsEnabled: false))).EnsureSuccessStatusCode();
        var disabled = await owner.PostAsJsonAsync($"/api/archives/{personal.Id}/curiosity/share-suggestions",
            new ShareSuggestionsRequest(null));
        disabled.EnsureSuccessStatusCode();
        (await disabled.Content.ReadFromJsonAsync<List<ShareSuggestionDto>>()).Should().BeEmpty();
    }

    [Fact]
    public async Task Google_Stub_Creates_Personal_Archive()
    {
        var client = _factory.CreateClient();
        var email = $"google_{Guid.NewGuid():N}@example.com";
        var response = await client.PostAsJsonAsync("/api/auth/external/google/stub",
            new GoogleStubLoginRequest(email, $"google-key-{Guid.NewGuid():N}", "Google User"));
        response.EnsureSuccessStatusCode();
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        auth.DefaultArchiveId.Should().NotBeNull();
        auth.Email.Should().Be(email);
    }

    [Fact]
    public async Task TwoFactor_Enroll_And_Gate()
    {
        var client = await AuthedAsync();
        var setup = await client.GetFromJsonAsync<TwoFactorSetupResponse>("/api/me/2fa/setup");
        setup!.SharedKey.Should().NotBeNullOrWhiteSpace();

        // Without a real TOTP code, confirm should fail — verifies endpoint wiring.
        var bad = await client.PostAsJsonAsync("/api/me/2fa/setup", new TwoFactorConfirmRequest("000000"));
        bad.StatusCode.Should().Be(System.Net.HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Home_Feed_Returns_Personal_Memories_And_Role_Hints()
    {
        var owner = await AuthedAsync("Home Owner");
        var personal = (await owner.GetFromJsonAsync<List<ArchiveDto>>("/api/archives"))!
            .First(a => a.Kind == "Personal");
        (await owner.PostAsJsonAsync($"/api/archives/{personal.Id}/memories",
            new CreateMemoryRequest("Lake day", "We swam until dusk."))).EnsureSuccessStatusCode();

        var feed = await owner.GetFromJsonAsync<HomeFeedDto>("/api/me/home-feed");
        feed.Should().NotBeNull();
        feed!.PersonalMemoryCount.Should().BeGreaterThan(0);
        feed.Items.Should().Contain(i => i.Kind == "Memory" && i.Title == "Lake day");
        feed.PreferSharedFirst.Should().BeFalse();
        feed.CanShareToFamily.Should().BeFalse();
    }

    [Fact]
    public async Task Home_Feed_PreferShared_For_Viewer_With_Few_Memories()
    {
        var owner = await AuthedAsync("Share Owner");
        var viewer = await AuthedAsync("Share Viewer");
        var viewerEmail = (await viewer.GetFromJsonAsync<UserSettingsDto>("/api/me/settings"))!.Email;

        var family = (await (await owner.PostAsJsonAsync("/api/families", new CreateFamilyRequest("Home Feed Fam")))
            .Content.ReadFromJsonAsync<FamilyDto>())!;
        var invite = await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites",
            new FamilyInviteRequest(viewerEmail, "Viewer"));
        invite.EnsureSuccessStatusCode();
        var membership = (await invite.Content.ReadFromJsonAsync<FamilyMembershipDto>())!;
        (await viewer.PostAsJsonAsync("/api/families/invites/accept", new AcceptInviteRequest(membership.Id)))
            .EnsureSuccessStatusCode();

        var personal = (await owner.GetFromJsonAsync<List<ArchiveDto>>("/api/archives"))!
            .First(a => a.Kind == "Personal");
        var memory = (await (await owner.PostAsJsonAsync($"/api/archives/{personal.Id}/memories",
            new CreateMemoryRequest("Shared story", "For the family."))).Content.ReadFromJsonAsync<MemoryDto>())!;
        (await owner.PostAsJsonAsync($"/api/archives/{personal.Id}/shares",
            new CreateStoryShareRequest("Memory", memory.Id, [family.Id]))).EnsureSuccessStatusCode();

        var feed = await viewer.GetFromJsonAsync<HomeFeedDto>("/api/me/home-feed");
        feed.Should().NotBeNull();
        feed!.HasActiveFamilies.Should().BeTrue();
        feed.HighestFamilyRole.Should().Be("Viewer");
        feed.PreferSharedFirst.Should().BeTrue();
        feed.CanShareToFamily.Should().BeFalse();
        feed.CanInviteViewers.Should().BeFalse();
        feed.Items.Should().Contain(i => i.Kind == "Share" && i.Title == "Shared story");
    }

    [Fact]
    public async Task Family_Reinvite_Of_Active_Member_Is_Rejected()
    {
        var owner = await AuthedAsync("Reinvite Owner");
        var member = await AuthedAsync("Reinvite Member");
        var memberEmail = (await member.GetFromJsonAsync<UserSettingsDto>("/api/me/settings"))!.Email;

        var family = (await (await owner.PostAsJsonAsync("/api/families", new CreateFamilyRequest("No Dupes Fam")))
            .Content.ReadFromJsonAsync<FamilyDto>())!;
        var invite = await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites",
            new FamilyInviteRequest(memberEmail, "Contributor"));
        invite.EnsureSuccessStatusCode();
        var membership = (await invite.Content.ReadFromJsonAsync<FamilyMembershipDto>())!;
        (await member.PostAsJsonAsync("/api/families/invites/accept", new AcceptInviteRequest(membership.Id)))
            .EnsureSuccessStatusCode();

        var again = await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites",
            new FamilyInviteRequest(memberEmail, "Viewer"));
        again.StatusCode.Should().Be(System.Net.HttpStatusCode.BadRequest);

        var members = await owner.GetFromJsonAsync<List<FamilyMembershipDto>>($"/api/families/{family.Id}/members");
        members!.Count(m => m.Status == "Active" && string.Equals(m.Email, memberEmail, StringComparison.OrdinalIgnoreCase))
            .Should().Be(1);

        var mine = await member.GetFromJsonAsync<List<FamilyDto>>("/api/families");
        mine!.Count(f => f.Id == family.Id).Should().Be(1);
    }

    [Fact]
    public async Task Family_Accept_When_Already_Active_Does_Not_Duplicate()
    {
        var owner = await AuthedAsync("Accept Dup Owner");
        var member = await AuthedAsync("Accept Dup Member");
        var memberEmail = (await member.GetFromJsonAsync<UserSettingsDto>("/api/me/settings"))!.Email;

        var family = (await (await owner.PostAsJsonAsync("/api/families", new CreateFamilyRequest("Accept Guard Fam")))
            .Content.ReadFromJsonAsync<FamilyDto>())!;
        var firstInvite = (await (await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites",
            new FamilyInviteRequest(memberEmail))).Content.ReadFromJsonAsync<FamilyMembershipDto>())!;
        (await member.PostAsJsonAsync("/api/families/invites/accept", new AcceptInviteRequest(firstInvite.Id)))
            .EnsureSuccessStatusCode();

        // Force a second invite row the way the old bug did: pending duplicate for same email
        // is blocked by InviteAsync now — simulate leftover Invited by accepting the same id again.
        var secondAccept = await member.PostAsJsonAsync("/api/families/invites/accept",
            new AcceptInviteRequest(firstInvite.Id));
        // First invite already Active → accept returns NotFound (invite no longer Invited)
        secondAccept.StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound);

        var mine = await member.GetFromJsonAsync<List<FamilyDto>>("/api/families");
        mine!.Count(f => f.Id == family.Id).Should().Be(1);
    }

    [Fact]
    public async Task Contributor_Cannot_Invite_Or_See_Pending_Invite_Secrets()
    {
        var owner = await AuthedAsync("Invite Owner");
        var contributor = await AuthedAsync("Invite Contributor");
        var contributorEmail = (await contributor.GetFromJsonAsync<UserSettingsDto>("/api/me/settings"))!.Email;

        var family = (await (await owner.PostAsJsonAsync("/api/families", new CreateFamilyRequest("Owner Invite Fam")))
            .Content.ReadFromJsonAsync<FamilyDto>())!;
        var contribInvite = (await (await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites",
            new FamilyInviteRequest(contributorEmail, "Contributor"))).Content.ReadFromJsonAsync<FamilyMembershipDto>())!;
        (await contributor.PostAsJsonAsync("/api/families/invites/accept", new AcceptInviteRequest(contribInvite.Id)))
            .EnsureSuccessStatusCode();

        var pending = (await (await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites",
            new FamilyInviteRequest($"pending_{Guid.NewGuid():N}@example.com", "Viewer")))
            .Content.ReadFromJsonAsync<FamilyMembershipDto>())!;
        pending.InvitePath.Should().NotBeNullOrWhiteSpace();

        var contribMembers = await contributor.GetFromJsonAsync<List<FamilyMembershipDto>>($"/api/families/{family.Id}/members");
        contribMembers.Should().NotBeNull();
        contribMembers!.Should().OnlyContain(m => string.IsNullOrWhiteSpace(m.InvitePath));
        var pendingRow = contribMembers.First(m => m.Id == pending.Id);
        pendingRow.Email.Should().BeNull();
        pendingRow.InvitePath.Should().BeNull();
        pendingRow.DisplayName.Should().Be("Pending invite");

        var mint = await contributor.PostAsJsonAsync($"/api/families/{family.Id}/invites",
            new FamilyInviteRequest($"sneak_{Guid.NewGuid():N}@example.com", "Viewer"));
        mint.StatusCode.Should().Be(System.Net.HttpStatusCode.Forbidden);

        var ownerMembers = await owner.GetFromJsonAsync<List<FamilyMembershipDto>>($"/api/families/{family.Id}/members");
        var ownerPending = ownerMembers!.First(m => m.Id == pending.Id);
        ownerPending.InvitePath.Should().NotBeNullOrWhiteSpace();
        ownerPending.Email.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Interview_Llm_Default_Is_Local_And_Keys_Stay_Server_Side()
    {
        var admin = _factory.CreateClient();
        var login = await admin.PostAsJsonAsync("/api/auth/login",
            new AuthLoginRequest("admin@storytime.local", "Admin!Passw0rd"));
        login.EnsureSuccessStatusCode();
        var adminAuth = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminAuth.Token);

        var user = await AuthedAsync("Interview User");
        var publicDto = await user.GetFromJsonAsync<InterviewLlmPublicDto>("/api/me/interview-llm");
        publicDto.Should().NotBeNull();
        publicDto!.IsCloud.Should().BeFalse();
        publicDto.Provider.Should().Be("Local");
        publicDto.ConsentCopy.Should().BeNull();
        var publicJson = await (await user.GetAsync("/api/me/interview-llm")).Content.ReadAsStringAsync();
        publicJson.Should().NotContain("ApiKey");
        publicJson.Should().NotContain("sk-");

        const string secret = "sk-secret-SHOULD-NOT-LEAK-interview23";
        try
        {
            var upsert = await admin.PutAsJsonAsync("/api/admin/settings", new UpsertSystemSettingsRequest(new Dictionary<string, string>
            {
                [SystemSettingKeys.AiInterviewProvider] = "\"Grok\"",
                [SystemSettingKeys.AiInterviewApiKey] = System.Text.Json.JsonSerializer.Serialize(secret),
                [SystemSettingKeys.AiApiKey] = System.Text.Json.JsonSerializer.Serialize("sk-global-SHOULD-NOT-LEAK")
            }));
            upsert.EnsureSuccessStatusCode();
            var listed = await upsert.Content.ReadFromJsonAsync<List<SystemSettingDto>>();
            listed!.Should().Contain(s => s.Key == SystemSettingKeys.AiInterviewApiKey);
            listed.Single(s => s.Key == SystemSettingKeys.AiInterviewApiKey).ValueJson.Should().NotContain("SHOULD-NOT-LEAK");
            listed.Single(s => s.Key == SystemSettingKeys.AiApiKey).ValueJson.Should().NotContain("SHOULD-NOT-LEAK");

            var listedAgain = await admin.GetFromJsonAsync<List<SystemSettingDto>>("/api/admin/settings");
            listedAgain!.Single(s => s.Key == SystemSettingKeys.AiInterviewApiKey).ValueJson.Should().NotContain(secret);

            var cloud = await user.GetFromJsonAsync<InterviewLlmPublicDto>("/api/me/interview-llm");
            cloud!.IsCloud.Should().BeTrue();
            cloud.DisplayName.Should().Contain("Grok");
            cloud.ConsentCopy.Should().Contain("does not train");
            var cloudJson = await (await user.GetAsync("/api/me/interview-llm")).Content.ReadAsStringAsync();
            cloudJson.Should().NotContain(secret);
            cloudJson.Should().NotContain("SHOULD-NOT-LEAK");

            var health = await admin.GetFromJsonAsync<AdminHealthDto>("/api/admin/health");
            health!.InterviewProvider.Should().Contain("Grok");
            var healthJson = await (await admin.GetAsync("/api/admin/health")).Content.ReadAsStringAsync();
            healthJson.Should().NotContain(secret);
            healthJson.Should().NotContain("SHOULD-NOT-LEAK");

            var anon = _factory.CreateClient();
            var worker = await anon.GetAsync("/api/internal/interview-llm");
            worker.StatusCode.Should().Be(System.Net.HttpStatusCode.Unauthorized);
            var workerBody = await worker.Content.ReadAsStringAsync();
            workerBody.Should().NotContain(secret);
        }
        finally
        {
            await admin.PutAsJsonAsync("/api/admin/settings", new UpsertSystemSettingsRequest(new Dictionary<string, string>
            {
                [SystemSettingKeys.AiInterviewProvider] = "\"Local\""
            }));
        }
    }

    private async Task<HttpClient> AuthedAsync(string displayName = "Api User")
    {
        var client = _factory.CreateClient();
        var email = $"{Guid.NewGuid():N}@example.com";
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, email, displayName);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return client;
    }

    [Fact]
    public async Task Family_Steward_Can_Remove_Member_And_Cancel_Invite()
    {
        var owner = await AuthedAsync("Steward Remover");
        var member = await AuthedAsync("Removable Member");
        var pending = await AuthedAsync("Pending Invitee");
        var memberEmail = (await member.GetFromJsonAsync<UserSettingsDto>("/api/me/settings"))!.Email;
        var pendingEmail = (await pending.GetFromJsonAsync<UserSettingsDto>("/api/me/settings"))!.Email;

        var family = (await (await owner.PostAsJsonAsync("/api/families", new CreateFamilyRequest("Remove Fam")))
            .Content.ReadFromJsonAsync<FamilyDto>())!;

        var invite = await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites",
            new FamilyInviteRequest(memberEmail, "Contributor"));
        invite.EnsureSuccessStatusCode();
        var membership = (await invite.Content.ReadFromJsonAsync<FamilyMembershipDto>())!;
        (await member.PostAsJsonAsync("/api/families/invites/accept", new AcceptInviteRequest(membership.Id)))
            .EnsureSuccessStatusCode();

        var pendingInvite = (await (await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites",
            new FamilyInviteRequest(pendingEmail, "Viewer"))).Content.ReadFromJsonAsync<FamilyMembershipDto>())!;
        pendingInvite.InvitePath.Should().Be($"/invite/{pendingInvite.Id:D}");

        var membersBefore = await owner.GetFromJsonAsync<List<FamilyMembershipDto>>($"/api/families/{family.Id}/members");
        membersBefore!.Should().Contain(m => m.Id == membership.Id && m.Status == "Active");
        membersBefore.Should().Contain(m => m.Id == pendingInvite.Id && m.Status == "Invited");

        (await owner.DeleteAsync($"/api/families/{family.Id}/members/{membership.Id}"))
            .StatusCode.Should().Be(System.Net.HttpStatusCode.NoContent);
        (await owner.DeleteAsync($"/api/families/{family.Id}/members/{pendingInvite.Id}"))
            .StatusCode.Should().Be(System.Net.HttpStatusCode.NoContent);

        var membersAfter = await owner.GetFromJsonAsync<List<FamilyMembershipDto>>($"/api/families/{family.Id}/members");
        membersAfter!.Should().NotContain(m => m.Id == membership.Id);
        membersAfter.Should().NotContain(m => m.Id == pendingInvite.Id);

        // Contributor cannot remove
        var other = await AuthedAsync("Other Contrib");
        var otherEmail = (await other.GetFromJsonAsync<UserSettingsDto>("/api/me/settings"))!.Email;
        var otherInvite = (await (await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites",
            new FamilyInviteRequest(otherEmail))).Content.ReadFromJsonAsync<FamilyMembershipDto>())!;
        (await other.PostAsJsonAsync("/api/families/invites/accept", new AcceptInviteRequest(otherInvite.Id)))
            .EnsureSuccessStatusCode();
        var stranger = await AuthedAsync("Doomed Member");
        var strangerEmail = (await stranger.GetFromJsonAsync<UserSettingsDto>("/api/me/settings"))!.Email;
        var doomed = (await (await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites",
            new FamilyInviteRequest(strangerEmail))).Content.ReadFromJsonAsync<FamilyMembershipDto>())!;
        (await stranger.PostAsJsonAsync("/api/families/invites/accept", new AcceptInviteRequest(doomed.Id)))
            .EnsureSuccessStatusCode();

        var forbidden = await other.DeleteAsync($"/api/families/{family.Id}/members/{doomed.Id}");
        forbidden.StatusCode.Should().Be(System.Net.HttpStatusCode.Forbidden);
    }

}

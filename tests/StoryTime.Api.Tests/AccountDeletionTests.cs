using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StoryTime.Application.DTOs;
using StoryTime.Domain.Common;
using StoryTime.Domain.Enums;
using StoryTime.Infrastructure.Auth;
using StoryTime.Infrastructure.Persistence;

namespace StoryTime.Api.Tests;

public class AccountDeletionTests : IClassFixture<StoryTimeApiFactory>
{
    private const string Password = "Str0ng!Pass99";
    private readonly StoryTimeApiFactory _factory;
    public AccountDeletionTests(StoryTimeApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Deleting_Needs_The_Password_Then_Closes_The_Account_For_30_Days()
    {
        var (client, auth) = await NewUserAsync("Closing");

        var wrong = await client.PostAsJsonAsync("/api/me/account/deletion", new DeleteAccountRequest("Wrong!Pass99"));
        wrong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.GetAsync("/api/me/settings")).StatusCode.Should().Be(HttpStatusCode.OK);

        var status = await DeleteAsync(client);
        status.ScheduledFor.Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(30), TimeSpan.FromMinutes(1));

        var refused = await client.GetAsync($"/api/archives/{auth.DefaultArchiveId}/memories");
        refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        refused.Headers.Contains(AccountDeletionHeader.Name).Should().BeTrue();
    }

    [Fact]
    public async Task Signing_In_During_The_Hold_Can_Restore_Everything()
    {
        var (client, auth) = await NewUserAsync("Returning");
        await AddMemoryAsync(client, auth, "The lake house");
        await DeleteAsync(client);

        var login = await LoginAsync(auth.Email);
        login.DeletionScheduledFor.Should().NotBeNull();
        var again = ClientFor(login);
        (await again.DeleteAsync("/api/me/account/deletion")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var memories = await again.GetFromJsonAsync<List<MemoryDto>>($"/api/archives/{auth.DefaultArchiveId}/memories");
        memories!.Should().ContainSingle(m => m.Title == "The lake house");
        (await LoginAsync(auth.Email)).DeletionScheduledFor.Should().BeNull();
    }

    [Fact]
    public async Task Google_Only_Account_Confirms_With_Its_Email()
    {
        var email = $"google_{Guid.NewGuid():N}@example.com";
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/auth/external/google/stub",
            new GoogleStubLoginRequest(email, Guid.NewGuid().ToString("N"), "Google Person"));
        var client = ClientFor((await response.Content.ReadFromJsonAsync<AuthResponse>())!);

        (await client.GetFromJsonAsync<AccountDeletionStatusDto>("/api/me/account/deletion"))!.HasPassword.Should().BeFalse();
        (await client.PostAsJsonAsync("/api/me/account/deletion", new DeleteAccountRequest(Email: "other@example.com")))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync("/api/me/account/deletion", new DeleteAccountRequest(Email: email)))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_Only_Administrator_Cannot_Delete_Their_Account()
    {
        await using var factory = new StoryTimeApiFactory();
        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/login",
            new AuthLoginRequest("admin@storytime.local", "Admin!Passw0rd"));
        var admin = factory.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await response.Content.ReadFromJsonAsync<AuthResponse>())!.Token);

        var refused = await admin.PostAsJsonAsync("/api/me/account/deletion", new DeleteAccountRequest("Admin!Passw0rd"));
        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await refused.Content.ReadAsStringAsync()).Should().Contain("only administrator");
    }

    [Fact]
    public async Task Family_Stops_Seeing_The_Person_During_The_Hold_And_Sees_Them_Again_After_Restoring()
    {
        var (owner, ownerAuth) = await NewUserAsync("Owner");
        var (member, memberAuth) = await NewUserAsync("Member");
        var familyId = await NewFamilyAsync(owner, member, memberAuth.Email);
        var memoryId = await AddMemoryAsync(member, memberAuth, "Shared story");
        await ShareAsync(member, memberAuth, memoryId, familyId);
        (await FeedAsync(owner, familyId)).Should().ContainSingle();

        await DeleteAsync(member);
        (await FeedAsync(owner, familyId)).Should().BeEmpty();
        (await MembersAsync(owner, familyId)).Should().ContainSingle().Which.Role.Should().Be("Owner");

        (await member.DeleteAsync("/api/me/account/deletion")).EnsureSuccessStatusCode();
        (await FeedAsync(owner, familyId)).Should().ContainSingle();
        (await MembersAsync(owner, familyId)).Should().HaveCount(2);
    }

    [Fact]
    public async Task Purge_Waits_The_Full_30_Days()
    {
        var (client, auth) = await NewUserAsync("Waiting");
        await DeleteAsync(client);
        await BackdateAsync(auth.Email, TimeSpan.FromDays(30) - TimeSpan.FromHours(1));

        await PurgeAsync();

        (await LoginAsync(auth.Email)).DeletionScheduledFor.Should().NotBeNull();
    }

    [Fact]
    public async Task After_30_Days_The_Account_And_All_Its_Data_Are_Gone_And_Others_Keep_Theirs()
    {
        var (leaver, leaverAuth) = await NewUserAsync("Leaver");
        var (stayer, stayerAuth) = await NewUserAsync("Stayer");
        var archiveId = leaverAuth.DefaultArchiveId!.Value;
        var kept = await NewFamilyAsync(leaver, stayer, stayerAuth.Email);
        var alone = (await (await leaver.PostAsJsonAsync("/api/families", new CreateFamilyRequest("Just me")))
            .Content.ReadFromJsonAsync<FamilyDto>())!.Id;
        var memoryId = await AddMemoryAsync(leaver, leaverAuth, "Goes away");
        await AddMemoryAsync(stayer, stayerAuth, "Stays");
        await RecordingApiTests.ImportAsync(leaver, archiveId, "leaver.mp3");
        await ShareAsync(leaver, leaverAuth, memoryId, kept);

        string leaverId;
        string folder;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StoryTimeDbContext>();
            leaverId = db.Users.Single(u => u.Email == leaverAuth.Email).Id;
            var linked = db.People.First(p => p.ArchiveId == stayerAuth.DefaultArchiveId);
            linked.LinkUser(leaverId);
            await db.SaveChangesAsync();
            var root = scope.ServiceProvider.GetRequiredService<IConfiguration>()["MediaStorage:RootPath"]!;
            folder = Directory.CreateDirectory(Path.Combine(root, archiveId.ToString("D"))).FullName;
            await File.WriteAllTextAsync(Path.Combine(folder, "photo.jpg"), "photo");
            Directory.GetFiles(folder, "*.mp3", SearchOption.AllDirectories).Should().ContainSingle("the purge has a recording to remove");
        }

        await DeleteAsync(leaver);
        await BackdateAsync(leaverAuth.Email, TimeSpan.FromDays(30));

        // Due but not yet removed: too late to sign in or restore.
        (await _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new AuthLoginRequest(leaverAuth.Email, Password)))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await leaver.DeleteAsync("/api/me/account/deletion")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        await PurgeAsync();

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StoryTimeDbContext>();
            db.Users.Any(u => u.Id == leaverId).Should().BeFalse();
            db.UserSettings.Any(s => s.UserId == leaverId).Should().BeFalse();
            db.Archives.Any(a => a.Id == archiveId || a.Id == alone || a.OwnerUserId == leaverId).Should().BeFalse();
            db.Memories.Any(m => m.ArchiveId == archiveId).Should().BeFalse();
            db.People.Any(p => p.ArchiveId == archiveId || p.LinkedUserId == leaverId).Should().BeFalse();
            db.StoryShares.Any(s => s.SharedByUserId == leaverId).Should().BeFalse();
            db.FamilyMemberships.Any(m => m.UserId == leaverId || m.FamilyArchiveId == alone).Should().BeFalse();

            db.Archives.Single(a => a.Id == kept).OwnerUserId.Should().NotBe(leaverId);
            db.FamilyMemberships.Single(m => m.FamilyArchiveId == kept).Role.Should().Be(FamilyMemberRole.Owner);
            db.Memories.Count(m => m.ArchiveId == stayerAuth.DefaultArchiveId).Should().Be(1);
        }
        Directory.Exists(folder).Should().BeFalse();

        (await leaver.GetAsync("/api/me/settings")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await stayer.GetAsync("/api/me/settings")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_Purge_Also_Removes_Stories_Deleted_Shortly_Before()
    {
        var (client, auth) = await NewUserAsync("Twice");
        var memoryId = await AddMemoryAsync(client, auth, "Already deleted");
        (await client.DeleteAsync($"/api/archives/{auth.DefaultArchiveId}/memories/{memoryId}")).EnsureSuccessStatusCode();
        await DeleteAsync(client);
        await BackdateAsync(auth.Email, TimeSpan.FromDays(31));

        await PurgeAsync();

        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<StoryTimeDbContext>().Memories.IgnoreQueryFilters()
            .Any(m => m.Id == memoryId).Should().BeFalse();
    }

    [Fact]
    public void Every_Table_With_An_ArchiveId_Is_Covered_By_The_Purge()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StoryTimeDbContext>();
        db.Model.GetEntityTypes()
            .Where(t => t.FindProperty("ArchiveId") is not null && !typeof(IArchiveScoped).IsAssignableFrom(t.ClrType))
            .Should().BeEmpty("the purge finds an archive's rows through IArchiveScoped");
    }

    private async Task<(HttpClient Client, AuthResponse Auth)> NewUserAsync(string name)
    {
        var client = _factory.CreateClient();
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, $"{name.ToLowerInvariant()}_{Guid.NewGuid():N}@example.com", name);
        return (ClientFor(auth), auth);
    }

    private HttpClient ClientFor(AuthResponse auth)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return client;
    }

    private async Task<AuthResponse> LoginAsync(string email)
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new AuthLoginRequest(email, Password));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    private static async Task<AccountDeletionStatusDto> DeleteAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/api/me/account/deletion", new DeleteAccountRequest(Password));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AccountDeletionStatusDto>())!;
    }

    private static async Task<Guid> AddMemoryAsync(HttpClient client, AuthResponse auth, string title)
    {
        var response = await client.PostAsJsonAsync($"/api/archives/{auth.DefaultArchiveId}/memories",
            new CreateMemoryRequest(title, $"{title}, in full."));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<MemoryDto>())!.Id;
    }

    private static async Task<Guid> NewFamilyAsync(HttpClient owner, HttpClient member, string memberEmail)
    {
        var family = (await (await owner.PostAsJsonAsync("/api/families", new CreateFamilyRequest("Test family")))
            .Content.ReadFromJsonAsync<FamilyDto>())!;
        var invite = (await (await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites",
            new FamilyInviteRequest(memberEmail, "Contributor"))).Content.ReadFromJsonAsync<FamilyMembershipDto>())!;
        (await member.PostAsJsonAsync("/api/families/invites/accept", new AcceptInviteRequest(invite.Id))).EnsureSuccessStatusCode();
        return family.Id;
    }

    private static async Task ShareAsync(HttpClient client, AuthResponse auth, Guid memoryId, Guid familyId) =>
        (await client.PostAsJsonAsync($"/api/archives/{auth.DefaultArchiveId}/shares",
            new CreateStoryShareRequest("Memory", memoryId, [familyId]))).EnsureSuccessStatusCode();

    private static async Task<List<StoryShareDto>> FeedAsync(HttpClient client, Guid familyId) =>
        (await client.GetFromJsonAsync<List<StoryShareDto>>($"/api/families/{familyId}/feed"))!;

    private static async Task<List<FamilyMembershipDto>> MembersAsync(HttpClient client, Guid familyId) =>
        (await client.GetFromJsonAsync<List<FamilyMembershipDto>>($"/api/families/{familyId}/members"))!;

    private async Task BackdateAsync(string email, TimeSpan age)
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await users.FindByEmailAsync(email))!;
        user.DeletionRequestedAt = DateTimeOffset.UtcNow - age;
        (await users.UpdateAsync(user)).Succeeded.Should().BeTrue();
    }

    private async Task PurgeAsync()
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AccountDeletionService>().PurgeDueAsync();
    }
}

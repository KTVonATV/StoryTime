using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using StoryTime.Application.DTOs;

namespace StoryTime.Api.Tests;

public class SecurityHardeningTests : IClassFixture<StoryTimeApiFactory>
{
    private readonly StoryTimeApiFactory _factory;
    public SecurityHardeningTests(StoryTimeApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Viewer_Cannot_Post_People_Or_Export()
    {
        var owner = await AuthedAsync("Family Owner");
        var viewer = await AuthedAsync("Family Viewer");
        var viewerEmail = (await viewer.GetFromJsonAsync<UserSettingsDto>("/api/me/settings"))!.Email;

        var family = (await (await owner.PostAsJsonAsync("/api/families", new CreateFamilyRequest("Viewer Gate")))
            .Content.ReadFromJsonAsync<FamilyDto>())!;
        var invite = await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites",
            new FamilyInviteRequest(viewerEmail, "Viewer"));
        invite.EnsureSuccessStatusCode();
        var membership = (await invite.Content.ReadFromJsonAsync<FamilyMembershipDto>())!;
        (await viewer.PostAsJsonAsync("/api/families/invites/accept", new AcceptInviteRequest(membership.Id)))
            .EnsureSuccessStatusCode();

        var people = await viewer.PostAsJsonAsync($"/api/archives/{family.Id}/people",
            new CreatePersonRequest("Should Fail"));
        people.StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound);

        var export = await viewer.GetAsync($"/api/archives/{family.Id}/export");
        export.StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Invite_Get_Idor_Denied_For_Unrelated_User()
    {
        var owner = await AuthedAsync("Invite Owner");
        var invitee = await AuthedAsync("Invite Target");
        var stranger = await AuthedAsync("Invite Stranger");
        var inviteeEmail = (await invitee.GetFromJsonAsync<UserSettingsDto>("/api/me/settings"))!.Email;

        var family = (await (await owner.PostAsJsonAsync("/api/families", new CreateFamilyRequest("IDOR Family")))
            .Content.ReadFromJsonAsync<FamilyDto>())!;
        var invite = await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites",
            new FamilyInviteRequest(inviteeEmail, "Viewer"));
        invite.EnsureSuccessStatusCode();
        var membership = (await invite.Content.ReadFromJsonAsync<FamilyMembershipDto>())!;

        var denied = await stranger.GetAsync($"/api/families/invites/{membership.Id}");
        denied.StatusCode.Should().Be(System.Net.HttpStatusCode.Forbidden);

        var allowed = await invitee.GetAsync($"/api/families/invites/{membership.Id}");
        allowed.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Promote_From_Proposed_Without_Review_Via_Domain_Fails_Api_AutoReviews()
    {
        var (client, archiveId) = await AuthenticatedOwnerArchiveAsync();

        var created = await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations",
            new CreateConversationRequest("Promote gate"));
        created.EnsureSuccessStatusCode();
        var conversation = (await created.Content.ReadFromJsonAsync<ConversationDto>())!;

        await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/turns",
            new AddTurnRequest("user", "I believe honesty matters most."));
        await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/complete",
            new CompleteConversationRequest("Values"));
        (await client.PostAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/process", null))
            .EnsureSuccessStatusCode();

        var facts = await client.GetFromJsonAsync<List<ExtractedFactDto>>($"/api/archives/{archiveId}/facts?status=Proposed");
        facts.Should().NotBeEmpty();
        var fact = facts!.First();

        // API promote action auto MarkReviewed then Promote — succeeds.
        var review = await client.PostAsJsonAsync($"/api/archives/{archiveId}/facts/{fact.Id}/review",
            new ReviewFactRequest("promote", "ok"));
        review.EnsureSuccessStatusCode();
        var promoted = (await review.Content.ReadFromJsonAsync<ExtractedFactDto>())!;
        promoted.ReviewStatus.Should().Be("Promoted");

        // Domain rule: Proposed without Reviewed cannot Promote.
        var another = ExtractedFactCreateProposed();
        Assert.Throws<InvalidOperationException>(() => another.Promote());
    }

    private static StoryTime.Domain.Entities.ExtractedFact ExtractedFactCreateProposed()
    {
        var fact = StoryTime.Domain.Entities.ExtractedFact.Create(
            Guid.NewGuid(), Guid.NewGuid(), "Memory", "Proposed only", 0.5);
        fact.Propose();
        return fact;
    }

    private async Task<HttpClient> AuthedAsync(string displayName)
    {
        var client = _factory.CreateClient();
        var email = $"{Guid.NewGuid():N}@example.com";
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, email, displayName);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return client;
    }

    private async Task<(HttpClient Client, Guid ArchiveId)> AuthenticatedOwnerArchiveAsync()
    {
        var client = await AuthedAsync("Archive Owner");
        var archives = await client.GetFromJsonAsync<List<ArchiveDto>>("/api/archives");
        var personal = archives!.First(a => a.Kind == "Personal");
        return (client, personal.Id);
    }
}

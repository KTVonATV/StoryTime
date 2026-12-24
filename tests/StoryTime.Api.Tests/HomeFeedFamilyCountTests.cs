using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using StoryTime.Application.DTOs;

namespace StoryTime.Api.Tests;

/// <summary>#152: the home feed's family summary must not count pending invites as members.</summary>
public class HomeFeedFamilyCountTests : IClassFixture<StoryTimeApiFactory>
{
    private readonly StoryTimeApiFactory _factory;
    public HomeFeedFamilyCountTests(StoryTimeApiFactory factory) => _factory = factory;

    async Task<HttpClient> AuthedAsync(string name)
    {
        var client = _factory.CreateClient();
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, $"{Guid.NewGuid():N}@example.com", name);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return client;
    }

    [Fact]
    public async Task Home_feed_family_summary_counts_active_members_only()
    {
        var owner = await AuthedAsync("Home Count Owner");
        var joiner = await AuthedAsync("Home Count Joiner");
        var joinerEmail = (await joiner.GetFromJsonAsync<UserSettingsDto>("/api/me/settings"))!.Email;

        var family = (await (await owner.PostAsJsonAsync("/api/families", new CreateFamilyRequest("Home Count Family")))
            .Content.ReadFromJsonAsync<FamilyDto>())!;

        var invite = await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites", new FamilyInviteRequest(joinerEmail));
        invite.EnsureSuccessStatusCode();
        var membership = (await invite.Content.ReadFromJsonAsync<FamilyMembershipDto>())!;
        (await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites",
            new FamilyInviteRequest($"ghost_{Guid.NewGuid():N}@example.com"))).EnsureSuccessStatusCode();

        async Task<int> CountAsync() =>
            (await owner.GetFromJsonAsync<HomeFeedDto>("/api/me/home-feed"))!.Families.Single(f => f.Id == family.Id).MemberCount;

        (await CountAsync()).Should().Be(1, "only the steward has joined; two invites are pending");

        (await joiner.PostAsJsonAsync("/api/families/invites/accept", new AcceptInviteRequest(membership.Id)))
            .EnsureSuccessStatusCode();

        (await CountAsync()).Should().Be(2, "the joiner accepted; one invite is still pending");
    }
}

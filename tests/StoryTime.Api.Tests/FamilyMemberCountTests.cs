using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using StoryTime.Application.DTOs;

namespace StoryTime.Api.Tests;

/// <summary>#152: the Families card count must not count pending invites as members.</summary>
public class FamilyMemberCountTests : IClassFixture<StoryTimeApiFactory>
{
    private readonly StoryTimeApiFactory _factory;
    public FamilyMemberCountTests(StoryTimeApiFactory factory) => _factory = factory;

    async Task<HttpClient> AuthedAsync(string name)
    {
        var client = _factory.CreateClient();
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, $"{Guid.NewGuid():N}@example.com", name);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return client;
    }

    [Fact]
    public async Task Family_list_counts_active_members_and_pending_invites_separately()
    {
        var owner = await AuthedAsync("Count Owner");
        var joiner = await AuthedAsync("Count Joiner");
        var joinerEmail = (await joiner.GetFromJsonAsync<UserSettingsDto>("/api/me/settings"))!.Email;

        var family = (await (await owner.PostAsJsonAsync("/api/families", new CreateFamilyRequest("Lee Family")))
            .Content.ReadFromJsonAsync<FamilyDto>())!;

        var invite = await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites", new FamilyInviteRequest(joinerEmail));
        invite.EnsureSuccessStatusCode();
        var membership = (await invite.Content.ReadFromJsonAsync<FamilyMembershipDto>())!;
        for (var i = 0; i < 2; i++)
            (await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites",
                new FamilyInviteRequest($"ghost_{Guid.NewGuid():N}@example.com"))).EnsureSuccessStatusCode();

        async Task<FamilyDto> CardAsync() =>
            (await owner.GetFromJsonAsync<List<FamilyDto>>("/api/families"))!.Single(f => f.Id == family.Id);

        var before = await CardAsync();
        before.MemberCount.Should().Be(1, "only the steward has joined");
        before.PendingInviteCount.Should().Be(3);

        (await joiner.PostAsJsonAsync("/api/families/invites/accept", new AcceptInviteRequest(membership.Id)))
            .EnsureSuccessStatusCode();

        var after = await CardAsync();
        after.MemberCount.Should().Be(2);
        after.PendingInviteCount.Should().Be(2);
    }
}

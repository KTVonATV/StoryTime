using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using StoryTime.Application.DTOs;

namespace StoryTime.Api.Tests;

public class InterviewSessionTests : IClassFixture<StoryTimeApiFactory>
{
    private readonly StoryTimeApiFactory _factory;
    public InterviewSessionTests(StoryTimeApiFactory factory) => _factory = factory;

    [Fact]
    public async Task New_session_creates_a_new_conversation_id_without_prior_replies()
    {
        var (client, archiveId) = await AuthedAsync();

        var prior = await CreateOpenAsync(client, archiveId, "QA leftover",
            ("assistant", "Tell me about Clear Lake."),
            ("user", "QA-tester weekend."));

        var freshResponse = await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations",
            new CreateConversationRequest("New sit-down"));
        freshResponse.EnsureSuccessStatusCode();
        var fresh = (await freshResponse.Content.ReadFromJsonAsync<ConversationDto>())!;
        (await client.PostAsync($"/api/archives/{archiveId}/conversations/{fresh.Id}/start", null))
            .EnsureSuccessStatusCode();
        var first = await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations/{fresh.Id}/turns",
            new AddTurnRequest("assistant", "Who are you when you introduce yourself to someone new?"));
        first.EnsureSuccessStatusCode();
        fresh = (await first.Content.ReadFromJsonAsync<ConversationDto>())!;

        fresh.Id.Should().NotBe(prior.Id);
        fresh.Turns.Should().NotContain(t => t.Content.Contains("Clear Lake") || t.Content.Contains("QA-tester"));
        fresh.Turns.Should().ContainSingle(t => t.Role == "assistant");

        var stillPrior = await client.GetFromJsonAsync<ConversationDto>(
            $"/api/archives/{archiveId}/conversations/{prior.Id}");
        stillPrior!.Turns.Should().Contain(t => t.Content.Contains("QA-tester"));
        stillPrior.Turns.Count.Should().Be(prior.Turns.Count);
    }

    [Fact]
    public async Task Resume_returns_the_same_conversation_with_prior_turns()
    {
        var (client, archiveId) = await AuthedAsync();
        var prior = await CreateOpenAsync(client, archiveId, "Unfinished",
            ("assistant", "Where did your earliest sense of home live?"),
            ("user", "Clear Lake."));

        var resumed = await client.GetFromJsonAsync<ConversationDto>(
            $"/api/archives/{archiveId}/conversations/{prior.Id}");
        resumed!.Id.Should().Be(prior.Id);
        resumed.Status.Should().Be("InProgress");
        resumed.Turns.Should().Contain(t => t.Content.Contains("Clear Lake"));

        var next = await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations/{prior.Id}/turns",
            new AddTurnRequest("assistant", "Whose voice do you still hear when you need advice?"));
        next.EnsureSuccessStatusCode();
        var continued = (await next.Content.ReadFromJsonAsync<ConversationDto>())!;
        continued.Id.Should().Be(prior.Id);
        continued.Turns.Should().HaveCount(3);
        continued.Turns.Last().Content.Should().Contain("Whose voice");
    }

    [Fact]
    public async Task Viewer_cannot_mutate_another_members_interview_but_can_use_own_archive()
    {
        var (owner, ownerArchive) = await AuthedAsync("Jordan Subject");
        var (viewer, viewerArchive) = await AuthedAsync("Family Viewer");
        var viewerEmail = (await viewer.GetFromJsonAsync<UserSettingsDto>("/api/me/settings"))!.Email;

        var family = (await (await owner.PostAsJsonAsync("/api/families", new CreateFamilyRequest("Campfire Kin")))
            .Content.ReadFromJsonAsync<FamilyDto>())!;
        var invite = await owner.PostAsJsonAsync($"/api/families/{family.Id}/invites",
            new FamilyInviteRequest(viewerEmail, "Viewer"));
        invite.EnsureSuccessStatusCode();
        var membership = (await invite.Content.ReadFromJsonAsync<FamilyMembershipDto>())!;
        (await viewer.PostAsJsonAsync("/api/families/invites/accept", new AcceptInviteRequest(membership.Id)))
            .EnsureSuccessStatusCode();

        var ownerSession = await CreateOpenAsync(owner, ownerArchive, "Jordan interview",
            ("assistant", "Who are you?"),
            ("user", "I'm Jordan."));

        var sneakList = await viewer.GetAsync($"/api/archives/{ownerArchive}/conversations");
        sneakList.StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound);

        var sneakTurn = await viewer.PostAsJsonAsync(
            $"/api/archives/{ownerArchive}/conversations/{ownerSession.Id}/turns",
            new AddTurnRequest("user", "Viewer trying to append"));
        sneakTurn.StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound);

        viewerArchive.Should().NotBe(ownerArchive);
        var own = await viewer.PostAsJsonAsync($"/api/archives/{viewerArchive}/conversations",
            new CreateConversationRequest("Viewer's personal interview"));
        own.EnsureSuccessStatusCode();
        var ownDto = (await own.Content.ReadFromJsonAsync<ConversationDto>())!;
        (await viewer.PostAsync($"/api/archives/{viewerArchive}/conversations/{ownDto.Id}/start", null))
            .EnsureSuccessStatusCode();
        var ownTurn = await viewer.PostAsJsonAsync(
            $"/api/archives/{viewerArchive}/conversations/{ownDto.Id}/turns",
            new AddTurnRequest("assistant", "Who are you when you introduce yourself to someone new?"));
        ownTurn.EnsureSuccessStatusCode();
        var ownSession = (await ownTurn.Content.ReadFromJsonAsync<ConversationDto>())!;
        ownSession.Id.Should().NotBe(ownerSession.Id);
        ownSession.Turns.Should().NotContain(t => t.Content.Contains("Jordan"));
    }

    async Task<(HttpClient Client, Guid ArchiveId)> AuthedAsync(string displayName = "Api User")
    {
        var client = _factory.CreateClient();
        var email = $"iv_{Guid.NewGuid():N}@example.com";
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, email, displayName);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        auth.DefaultArchiveId.Should().NotBeNull();
        return (client, auth.DefaultArchiveId!.Value);
    }

    static async Task<ConversationDto> CreateOpenAsync(
        HttpClient client,
        Guid archiveId,
        string title,
        params (string Role, string Content)[] turns)
    {
        var created = await client.PostAsJsonAsync($"/api/archives/{archiveId}/conversations",
            new CreateConversationRequest(title));
        created.EnsureSuccessStatusCode();
        var conversation = (await created.Content.ReadFromJsonAsync<ConversationDto>())!;
        (await client.PostAsync($"/api/archives/{archiveId}/conversations/{conversation.Id}/start", null))
            .EnsureSuccessStatusCode();
        foreach (var (role, content) in turns)
        {
            var added = await client.PostAsJsonAsync(
                $"/api/archives/{archiveId}/conversations/{conversation.Id}/turns",
                new AddTurnRequest(role, content));
            added.EnsureSuccessStatusCode();
            conversation = (await added.Content.ReadFromJsonAsync<ConversationDto>())!;
        }
        return conversation;
    }
}

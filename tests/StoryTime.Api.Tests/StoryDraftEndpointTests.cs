using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using StoryTime.Application.DTOs;

namespace StoryTime.Api.Tests;

public class StoryDraftEndpointTests : IClassFixture<StoryTimeApiFactory>
{
    private readonly StoryTimeApiFactory _factory;

    public StoryDraftEndpointTests(StoryTimeApiFactory factory) => _factory = factory;

    private async Task<(HttpClient Client, Guid ArchiveId)> AuthenticatedClientAsync()
    {
        var client = _factory.CreateClient();
        var email = $"draft_{Guid.NewGuid():N}@example.com";
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, email, "Draft User");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        auth.DefaultArchiveId.Should().NotBeNull();
        return (client, auth.DefaultArchiveId!.Value);
    }

    [Fact]
    public async Task ChapterDraft_Deterministic_IsHonestCollage_AndAcceptSavesNarrative()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();

        var m1 = await client.PostAsJsonAsync($"/api/archives/{archiveId}/memories",
            new CreateMemoryRequest("Lake morning", "Fog on the water.", Year: 1975));
        m1.EnsureSuccessStatusCode();
        var mem1 = await m1.Content.ReadFromJsonAsync<MemoryDto>();
        var m2 = await client.PostAsJsonAsync($"/api/archives/{archiveId}/memories",
            new CreateMemoryRequest("Lake evening", "We rowed home.", Year: 1975));
        m2.EnsureSuccessStatusCode();
        var mem2 = await m2.Content.ReadFromJsonAsync<MemoryDto>();

        var draftResp = await client.PostAsJsonAsync(
            $"/api/archives/{archiveId}/story-drafts/chapter",
            new DraftChapterRequest([mem1!.Id, mem2!.Id], Title: "Lake days"));
        draftResp.EnsureSuccessStatusCode();
        var draft = await draftResp.Content.ReadFromJsonAsync<StoryDraftDto>();
        draft.Should().NotBeNull();
        draft!.ProviderLimited.Should().BeTrue();
        draft.Sources.Should().HaveCount(2);
        draft.Content.Should().Contain("Lake morning");

        var accept = await client.PostAsJsonAsync(
            $"/api/archives/{archiveId}/story-drafts/accept",
            new AcceptStoryDraftRequest(draft.Kind, "Lake days", draft.Content, [mem1.Id, mem2.Id]));
        accept.EnsureSuccessStatusCode();
        var narrative = await accept.Content.ReadFromJsonAsync<NarrativeDto>();
        narrative!.Title.Should().Be("Lake days");
        narrative.Kind.Should().Be("Memoir");

        var list = await client.GetFromJsonAsync<List<NarrativeDto>>($"/api/archives/{archiveId}/narratives");
        list.Should().Contain(n => n.Id == narrative.Id);
    }

    [Fact]
    public async Task ThisWeek_EmptyArchive_ReturnsBadRequest()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();
        var resp = await client.PostAsync($"/api/archives/{archiveId}/story-drafts/this-week", null);
        resp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}

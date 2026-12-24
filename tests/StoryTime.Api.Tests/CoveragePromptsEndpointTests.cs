using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using StoryTime.Application.DTOs;

namespace StoryTime.Api.Tests;

public class CoveragePromptsEndpointTests : IClassFixture<StoryTimeApiFactory>
{
    private readonly StoryTimeApiFactory _factory;
    public CoveragePromptsEndpointTests(StoryTimeApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Refresh_AfterDatedMemories_SurfacesMissingDecadePrompt()
    {
        var client = _factory.CreateClient();
        var email = $"cov_{Guid.NewGuid():N}@example.com";
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, email, "Coverage User");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        var archiveId = auth.DefaultArchiveId!.Value;

        await client.PostAsJsonAsync($"/api/archives/{archiveId}/memories",
            new CreateMemoryRequest("Sixties day", "We danced in the kitchen.", Year: 1966));
        await client.PostAsJsonAsync($"/api/archives/{archiveId}/memories",
            new CreateMemoryRequest("Eighties day", "Walkman on the bus.", Year: 1984));

        var refresh = await client.PostAsync($"/api/archives/{archiveId}/coverage/prompts/refresh", null);
        refresh.EnsureSuccessStatusCode();
        var prompts = await refresh.Content.ReadFromJsonAsync<CoveragePromptsDto>();
        prompts.Should().NotBeNull();
        prompts!.MissingDecades.Should().Contain(p => p.Label.Contains("1970"));
        prompts.MissingDecades.First(p => p.Label.Contains("1970")).NextPrompt.Should().NotBeNullOrWhiteSpace();

        var get = await client.GetFromJsonAsync<CoveragePromptsDto>($"/api/archives/{archiveId}/coverage/prompts");
        get!.MissingDecades.Should().NotBeEmpty();
    }
}

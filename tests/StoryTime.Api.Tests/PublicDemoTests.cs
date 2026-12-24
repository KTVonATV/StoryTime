using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using StoryTime.Application.DTOs;

namespace StoryTime.Api.Tests;

public class PublicDemoTests : IClassFixture<StoryTimeApiFactory>
{
    private readonly StoryTimeApiFactory _factory;

    public PublicDemoTests(StoryTimeApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Anonymous_Can_Browse_Demo_Overview_And_Story()
    {
        var client = _factory.CreateClient();

        var overview = await client.GetFromJsonAsync<PublicDemoOverviewDto>("/api/demo");
        overview.Should().NotBeNull();
        overview!.SubjectDisplayName.Should().Contain("Ada");
        overview.Disclaimer.Should().Contain("fictional");
        overview.Memories.Should().NotBeEmpty();
        overview.People.Should().NotBeEmpty();
        overview.Narratives.Should().NotBeEmpty();

        var memoryId = overview.Memories[0].Id;
        var memory = await client.GetFromJsonAsync<MemoryDto>($"/api/demo/memories/{memoryId}");
        memory.Should().NotBeNull();
        memory!.Title.Should().NotBeNullOrWhiteSpace();

        var narrativeId = overview.Narratives[0].Id;
        var narrative = await client.GetFromJsonAsync<NarrativeDto>($"/api/demo/narratives/{narrativeId}");
        narrative.Should().NotBeNull();
        narrative!.Content.Should().Contain("sample");
    }

    [Fact]
    public async Task Demo_Write_Methods_Are_Rejected()
    {
        var client = _factory.CreateClient();
        var post = await client.PostAsJsonAsync("/api/demo/memories", new { title = "x", content = "y" });
        post.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);

        var put = await client.PutAsJsonAsync("/api/demo", new { });
        put.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
    }

    [Fact]
    public async Task Authenticated_User_Cannot_Mutate_Demo_Archive_Via_Tenant_Api()
    {
        var client = _factory.CreateClient();
        var overview = await client.GetFromJsonAsync<PublicDemoOverviewDto>("/api/demo");
        overview.Should().NotBeNull();

        var email = $"demo_guard_{Guid.NewGuid():N}@example.com";
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, email, "Demo Guard");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);

        var create = await client.PostAsJsonAsync(
            $"/api/archives/{overview!.ArchiveId}/memories",
            new CreateMemoryRequest("Should fail", "Nope"));
        ((int)create.StatusCode).Should().BeOneOf(404, 401, 403);

        var getTenant = await client.GetAsync($"/api/archives/{overview.ArchiveId}/memories");
        getTenant.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}

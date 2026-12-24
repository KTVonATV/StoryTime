using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using StoryTime.Application.DTOs;

namespace StoryTime.Api.Tests;

public class PhotoInferenceEndpointTests : IClassFixture<StoryTimeApiFactory>
{
    private readonly StoryTimeApiFactory _factory;

    public PhotoInferenceEndpointTests(StoryTimeApiFactory factory) => _factory = factory;

    private async Task<(HttpClient Client, Guid ArchiveId)> AuthenticatedClientAsync()
    {
        var client = _factory.CreateClient();
        var email = $"photo_{Guid.NewGuid():N}@example.com";
        var auth = await AuthApiTests.RegisterConfirmedAsync(client, email, "Photo User");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        auth.DefaultArchiveId.Should().NotBeNull();
        return (client, auth.DefaultArchiveId!.Value);
    }

    [Fact]
    public async Task Infer_UnknownMedia_ReturnsBadRequest()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();
        var resp = await client.PostAsync($"/api/archives/{archiveId}/media/{Guid.NewGuid()}/infer", null);
        resp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Infer_AfterUpload_ReturnsHonestFallback_WhenVisionUnavailable()
    {
        var (client, archiveId) = await AuthenticatedClientAsync();

        // Import a reference without bytes — metadata-only path.
        var import = await client.PostAsJsonAsync($"/api/archives/{archiveId}/media/import",
            new ImportMediaRequest("ref-lake-1", "Lake", CapturedAt: new DateTimeOffset(1975, 1, 1, 0, 0, 0, TimeSpan.Zero), LocationLabel: "Clear Lake"));
        import.EnsureSuccessStatusCode();
        var media = await import.Content.ReadFromJsonAsync<MediaAssetDto>();
        media.Should().NotBeNull();

        var infer = await client.PostAsync($"/api/archives/{archiveId}/media/{media!.Id}/infer", null);
        infer.EnsureSuccessStatusCode();
        var dto = await infer.Content.ReadFromJsonAsync<PhotoInferenceDto>();
        dto!.VisionAvailable.Should().BeFalse();
        dto.Date!.Year.Should().Be(1975);
        dto.Place!.SuggestedLabel.Should().Be("Clear Lake");
        dto.InterviewPrompts.Should().NotBeEmpty();
    }
}
